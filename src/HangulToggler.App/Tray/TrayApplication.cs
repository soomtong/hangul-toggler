using System;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using HangulToggler.App.Input;
using HangulToggler.App.Settings;
using Microsoft.Win32;

namespace HangulToggler.App.Tray;

internal sealed class TrayApplication : ApplicationContext
{
    private static readonly int[] ThresholdChoices = { 200, 250, 300, 350, 400, 500 };

    private readonly AppSettings _settings;
    private readonly KeyboardEngine _engine;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly System.Windows.Forms.Timer _watchdog;

    private readonly Icon _iconActive;
    private readonly Icon _iconPaused;

    private ToolStripMenuItem _engineItem = null!;
    private ToolStripMenuItem _capsItem = null!;
    private ToolStripMenuItem _leftCtrlItem = null!;
    private ToolStripMenuItem _rightCtrlItem = null!;
    private ToolStripMenuItem _shiftCapsItem = null!;
    private ToolStripMenuItem _thresholdItem = null!;
    private ToolStripMenuItem _methodItem = null!;
    private ToolStripMenuItem _startupItem = null!;

    /// <summary>후크 설치에 실패했으면 true. 이 경우 메시지 루프를 시작하지 않는다.</summary>
    public bool InitializationFailed { get; private set; }

    public TrayApplication()
    {
        _settings = AppSettings.Load();

        // 후크를 걸기 전에 읽어 둔다. 걸고 나면 이 스레드에서 하는 모든 I/O 가 키 입력을 붙잡는다.
        StartupRegistration.Refresh();

        _iconActive = Resources.LoadIcon("tray-active.ico", SystemInformation.SmallIconSize);
        _iconPaused = Resources.LoadIcon("tray-paused.ico", SystemInformation.SmallIconSize);

        _engine = new KeyboardEngine();
        _menu = BuildMenu();

        _notifyIcon = new NotifyIcon
        {
            Icon = _iconActive,
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _notifyIcon.DoubleClick += (_, _) => ToggleEngine();

        _watchdog = new System.Windows.Forms.Timer { Interval = 1000 };
        _watchdog.Tick += (_, _) => _engine.Watchdog();

        try
        {
            // 후크를 걸기 전에 설정을 먼저 반영한다.
            // 그래야 기본값으로 동작하는 순간이 생기지 않는다.
            ApplySettings(save: false);
            _engine.Start();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"{ex.Message}\n\n다른 키 매핑 프로그램과 충돌하거나 보안 소프트웨어가 막았을 수 있습니다.",
                "한/영 토글러",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);

            InitializationFailed = true;
            _notifyIcon.Visible = false;
            return;
        }

        _watchdog.Start();

        SystemEvents.SessionSwitch += OnSessionSwitch;
        Application.ApplicationExit += (_, _) => Cleanup();
    }

    // ---- 메뉴 -------------------------------------------------------------

    private ContextMenuStrip BuildMenu()
    {
        // ShowImageMargin 을 끄면 체크 표시가 그려질 자리가 사라진다. 기본값을 유지할 것.
        var menu = new ContextMenuStrip();

        var header = new ToolStripMenuItem($"한/영 토글러 {Resources.DisplayVersion}") { Enabled = false };

        _engineItem = new ToolStripMenuItem("엔진 사용", null, (_, _) => ToggleEngine())
        {
            CheckOnClick = false,
        };

        _capsItem = Toggle("CapsLock  ―  탭: 한/영,  홀드: Ctrl", () =>
        {
            _settings.CapsEnabled = !_settings.CapsEnabled;
            ApplySettings();
        });

        _leftCtrlItem = Toggle("왼쪽 Ctrl  ―  탭: 한/영", () =>
        {
            _settings.LeftCtrlEnabled = !_settings.LeftCtrlEnabled;
            ApplySettings();
        });

        _rightCtrlItem = Toggle("오른쪽 Ctrl  ―  탭: 한/영", () =>
        {
            _settings.RightCtrlEnabled = !_settings.RightCtrlEnabled;
            ApplySettings();
        });

        _shiftCapsItem = Toggle("Shift+CapsLock 은 진짜 CapsLock", () =>
        {
            _settings.ShiftCapsTogglesCapsLock = !_settings.ShiftCapsTogglesCapsLock;
            ApplySettings();
        });

        _thresholdItem = new ToolStripMenuItem("홀드 판정 시간");
        foreach (var ms in ThresholdChoices)
        {
            var value = ms;
            _thresholdItem.DropDownItems.Add(new ToolStripMenuItem($"{value} ms", null, (_, _) =>
            {
                _settings.ThresholdMs = value;
                ApplySettings();
            })
            { Tag = value });
        }

        _methodItem = new ToolStripMenuItem("한/영 전송 방식");
        foreach (HangulMethod method in Enum.GetValues<HangulMethod>())
        {
            var value = method;
            _methodItem.DropDownItems.Add(new ToolStripMenuItem(HangulSender.DisplayName(value), null, (_, _) =>
            {
                _settings.HangulMethod = value;
                ApplySettings();
            })
            { Tag = value });
        }

        _startupItem = Toggle("Windows 시작 시 자동 실행", () =>
        {
            var target = !StartupRegistration.IsEnabled;
            if (!StartupRegistration.TrySet(target))
            {
                MessageBox.Show("자동 실행 설정을 바꾸지 못했습니다.", "한/영 토글러",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        });

        menu.Items.Add(header);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_engineItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_capsItem);
        menu.Items.Add(_leftCtrlItem);
        menu.Items.Add(_rightCtrlItem);
        menu.Items.Add(_shiftCapsItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_thresholdItem);
        menu.Items.Add(_methodItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_startupItem);
        menu.Items.Add(new ToolStripMenuItem("설정 폴더 열기", null, (_, _) => OpenSettingsFolder()));
        menu.Items.Add(new ToolStripMenuItem("정보...", null, (_, _) => ShowAbout()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("종료", null, (_, _) => ExitApplication()));

        menu.Opening += (_, _) =>
        {
            RefreshMenu();

            // 자동 실행 값은 밖에서도 바뀔 수 있다. 다음 번에 맞게 보이도록 배경에서 따라잡는다.
            // (여기는 후크 스레드라 레지스트리를 직접 읽지 않는다.)
            ThreadPool.UnsafeQueueUserWorkItem(static _ => StartupRegistration.Refresh(), null);
        };

        return menu;
    }

    private static ToolStripMenuItem Toggle(string text, Action onClick)
        => new(text, null, (_, _) => onClick()) { CheckOnClick = false };

    private void RefreshMenu()
    {
        _engineItem.Checked = _settings.EngineEnabled;
        _engineItem.Text = _settings.EngineEnabled ? "엔진 사용 중" : "엔진 일시정지됨";

        _capsItem.Checked = _settings.CapsEnabled;
        _leftCtrlItem.Checked = _settings.LeftCtrlEnabled;
        _rightCtrlItem.Checked = _settings.RightCtrlEnabled;
        _shiftCapsItem.Checked = _settings.ShiftCapsTogglesCapsLock;
        _shiftCapsItem.Enabled = _settings.CapsEnabled;

        _thresholdItem.Text = $"홀드 판정 시간  ({_settings.ThresholdMs} ms)";
        foreach (ToolStripMenuItem item in _thresholdItem.DropDownItems)
        {
            item.Checked = item.Tag is int ms && ms == _settings.ThresholdMs;
        }

        _methodItem.Text = "한/영 전송 방식";
        foreach (ToolStripMenuItem item in _methodItem.DropDownItems)
        {
            item.Checked = item.Tag is HangulMethod method && method == _settings.HangulMethod;
        }

        _startupItem.Checked = StartupRegistration.IsEnabled;
    }

    // ---- 동작 -------------------------------------------------------------

    private void ToggleEngine()
    {
        _settings.EngineEnabled = !_settings.EngineEnabled;
        ApplySettings();
    }

    private void ApplySettings(bool save = true)
    {
        _engine.Configure(_settings.EngineConfig, _settings.HangulMethod, paused: !_settings.EngineEnabled);

        _notifyIcon.Icon = _settings.EngineEnabled ? _iconActive : _iconPaused;
        _notifyIcon.Text = BuildTooltip();

        if (save) _settings.Save();
    }

    private string BuildTooltip()
    {
        if (!_settings.EngineEnabled) return "한/영 토글러 — 일시정지";

        var keys = new System.Collections.Generic.List<string>(3);
        if (_settings.CapsEnabled) keys.Add("Caps");
        if (_settings.LeftCtrlEnabled) keys.Add("LCtrl");
        if (_settings.RightCtrlEnabled) keys.Add("RCtrl");

        var active = keys.Count == 0 ? "매핑 없음" : string.Join(" / ", keys);

        // NotifyIcon.Text 는 63자 제한이 있다.
        var text = $"한/영 토글러 — {active} ({_settings.ThresholdMs}ms)";
        return text.Length <= 63 ? text : text[..63];
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        // 잠금/해제 구간에서 키업을 놓치면 Ctrl 이 눌린 채 남는다.
        _engine.Reset();
    }

    private static void OpenSettingsFolder()
    {
        // 탐색기를 띄우는 데 수백 ms 가 걸리기도 한다. 이 스레드가 후크 스레드라 배경으로 넘긴다.
        ThreadPool.UnsafeQueueUserWorkItem(static _ =>
        {
            try
            {
                System.IO.Directory.CreateDirectory(AppSettings.Directory);
                Process.Start(new ProcessStartInfo
                {
                    FileName = AppSettings.Directory,
                    UseShellExecute = true,
                });
            }
            catch (Exception)
            {
                // 무시
            }
        }, null);
    }

    private void ShowAbout()
    {
        MessageBox.Show(
            $"""
             한/영 토글러 {Resources.DisplayVersion}

             Windows 용 탭-홀드 키매핑 엔진.

               • CapsLock  짧게 → 한/영,  길게 → Ctrl
               • 왼쪽/오른쪽 Ctrl  짧게 → 한/영
               • Shift+CapsLock → 진짜 CapsLock

             한/영이 먹지 않으면 트레이 메뉴의
             '한/영 전송 방식' 을 다른 값으로 바꿔 보세요.

             설정 파일: {AppSettings.FilePath}
             """,
            "한/영 토글러",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private void ExitApplication()
    {
        _settings.Save();
        ExitThread();
    }

    private void Cleanup()
    {
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        _watchdog.Stop();
        _engine.Dispose();
        _notifyIcon.Visible = false;

        // 저장은 배경 스레드가 한다. 프로세스가 먼저 끝나 버리지 않도록 여기서 기다려 준다.
        AppSettings.FlushPendingWrites();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Cleanup();
            _watchdog.Dispose();
            _notifyIcon.Dispose();
            _menu.Dispose();
            _iconActive.Dispose();
            _iconPaused.Dispose();
        }

        base.Dispose(disposing);
    }
}

internal static class Resources
{
    public static string DisplayVersion
    {
        get
        {
            var info = Assembly.GetExecutingAssembly()
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

            if (string.IsNullOrEmpty(info)) return "v1.0.0";

            var plus = info.IndexOf('+');
            return "v" + (plus >= 0 ? info[..plus] : info);
        }
    }

    public static Icon LoadIcon(string fileName, Size size)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resourceName = $"HangulToggler.App.Assets.{fileName}";

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"아이콘 리소스를 찾을 수 없습니다: {resourceName}");

        return new Icon(stream, size);
    }
}
