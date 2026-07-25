using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using HangulToggler.App.Input;
using HangulToggler.Core;

namespace HangulToggler.App.Settings;

public sealed class AppSettings
{
    public const int MinThresholdMs = 150;
    public const int MaxThresholdMs = 1000;

    /// <summary>엔진 전체 on/off. 게임 등에서 잠시 끌 때 쓴다.</summary>
    public bool EngineEnabled { get; set; } = true;

    /// <summary>CapsLock: 탭 → 한/영, 홀드 → Ctrl.</summary>
    public bool CapsEnabled { get; set; } = true;

    /// <summary>왼쪽 Ctrl: 탭 → 한/영.</summary>
    public bool LeftCtrlEnabled { get; set; } = true;

    /// <summary>오른쪽 Ctrl: 탭 → 한/영.</summary>
    public bool RightCtrlEnabled { get; set; } = true;

    /// <summary>Shift+CapsLock 으로 진짜 대소문자 잠금을 토글할 수 있게 한다.</summary>
    public bool ShiftCapsTogglesCapsLock { get; set; } = true;

    /// <summary>이 시간 안에 떼면 탭, 넘기면 홀드.</summary>
    public int ThresholdMs { get; set; } = 300;

    public HangulMethod HangulMethod { get; set; } = HangulMethod.VkHangul;

    [JsonIgnore]
    public EngineConfig EngineConfig => new(
        ThresholdMs,
        CapsEnabled,
        LeftCtrlEnabled,
        RightCtrlEnabled,
        ShiftCapsTogglesCapsLock);

    // ---- 저장 / 불러오기 ---------------------------------------------------

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Directory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "HangulToggler");

    public static string FilePath => Path.Combine(Directory, "config.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    loaded.Normalize();
                    return loaded;
                }
            }
        }
        catch (Exception)
        {
            // 설정이 깨졌으면 조용히 기본값으로 돌아간다. 입력기가 멈추는 것보다 낫다.
        }

        return new AppSettings();
    }

    private static readonly object WriteGate = new();
    private static readonly ManualResetEventSlim WritesDrained = new(initialState: true);

    private static string? _pendingJson;
    private static bool _writerRunning;

    /// <summary>
    /// 직렬화만 부른 스레드에서 하고, 디스크 쓰기는 배경으로 넘긴다.
    ///
    /// 이 메서드는 트레이 메뉴를 만질 때 UI 스레드에서 불리는데, 그 UI 스레드가 곧
    /// 키보드 후크가 걸린 스레드다. 여기서 디스크를 기다리면 그동안 시스템 전체의
    /// 키 입력이 멈춘다. AppData 가 동기화 폴더로 리디렉션돼 있으면 수백 ms 도 나온다.
    /// </summary>
    public void Save()
    {
        string json;

        try
        {
            json = JsonSerializer.Serialize(this, JsonOptions);
        }
        catch (Exception)
        {
            return;
        }

        lock (WriteGate)
        {
            // 연달아 부르면 마지막 내용만 쓰면 된다.
            _pendingJson = json;
            WritesDrained.Reset();

            if (_writerRunning) return;
            _writerRunning = true;
        }

        ThreadPool.UnsafeQueueUserWorkItem(static _ => DrainWrites(), null);
    }

    /// <summary>종료 직전에 부른다. 배경 쓰기가 끝날 때까지 잠깐 기다린다.</summary>
    public static void FlushPendingWrites(int timeoutMs = 2000) => WritesDrained.Wait(timeoutMs);

    private static void DrainWrites()
    {
        while (true)
        {
            string json;

            lock (WriteGate)
            {
                if (_pendingJson is null)
                {
                    _writerRunning = false;
                    WritesDrained.Set();
                    return;
                }

                json = _pendingJson;
                _pendingJson = null;
            }

            WriteToDisk(json);
        }
    }

    private static void WriteToDisk(string json)
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);

            // 쓰는 도중에 죽어도 기존 설정이 반쪽으로 남지 않도록 임시 파일에 쓰고 갈아 끼운다.
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception)
        {
            // 저장 실패가 실행을 막을 이유는 없다.
        }
    }

    private void Normalize()
    {
        ThresholdMs = Math.Clamp(ThresholdMs, MinThresholdMs, MaxThresholdMs);

        if (!Enum.IsDefined(HangulMethod))
        {
            HangulMethod = HangulMethod.VkHangul;
        }
    }
}
