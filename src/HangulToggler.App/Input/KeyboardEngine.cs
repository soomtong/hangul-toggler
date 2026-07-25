using System;
using System.Runtime.InteropServices;
using System.Threading;
using HangulToggler.App.Interop;
using HangulToggler.Core;

namespace HangulToggler.App.Input;

/// <summary>
/// 저수준 키보드 후크를 걸고, 들어온 이벤트를 F# 상태기계에 넘긴 뒤
/// 상태기계가 돌려준 부수효과를 실제 Win32 호출로 수행한다.
///
/// 후크 콜백은 이 컴퓨터에서 눌리는 모든 키를 거치고, 여기서 지체하면 그만큼
/// 시스템 전체의 입력이 늦어진다(Windows 는 후크가 LowLevelHooksTimeout 을 넘기면
/// 아예 건너뛴다). 그래서 이 경로에서는 할당·마샬링·블로킹 호출을 모두 걷어냈다.
/// </summary>
internal sealed class KeyboardEngine : IEffectSink, IDisposable
{
    /// <summary>
    /// 트리거를 누르고 있는데 이 시간 넘게 아무 키다운도 안 왔으면 키업을 놓친 것으로 본다.
    /// 자동 반복이 시작되기까지의 지연은 시스템 설정으로 최대 1초, 이후 반복 간격은
    /// 가장 느린 설정에서도 400ms 안쪽이다. 넉넉히 잡아 오판을 없앤다.
    /// </summary>
    private const long StaleAfterMs = 2000;

    private static readonly SendOrPostCallback ToggleOnUiThread =
        static state => HangulSender.Toggle((HangulMethod)state!);

    private readonly object _gate = new();

    /// <summary>트리거별로 마지막 키다운을 본 시각. 워치독이 침묵을 재는 데 쓴다.</summary>
    private readonly long[] _lastTriggerDown = new long[3];
    private readonly HoldTimers _holdTimers;
    private readonly Native.LowLevelKeyboardProc _hookProc;

    private IntPtr _hookHandle = IntPtr.Zero;
    private SynchronizationContext? _uiContext;

    private EngineState _state = EngineState.Initial;

    // 설정은 통째로 바꿔 끼운다. 후크 경로에서는 참조 하나만 읽으면 되므로 락이 필요 없다.
    private Snapshot _snapshot = new(EngineConfig.Default, HangulMethod.VkHangul, paused: false);

    // ProcessLocked 한 번 동안 모이는 출력. 키 이벤트 자체는 InputSynth 가 스레드별 버퍼에 쌓는다.
    private bool _pendingHangul;

    public KeyboardEngine()
    {
        // 델리게이트를 필드로 붙들어야 GC 가 후크 콜백을 수거하지 않는다.
        _hookProc = HookCallback;
        _holdTimers = new HoldTimers(OnHoldTimerElapsed);
    }

    /// <summary>메시지 루프가 있는 스레드(= UI 스레드)에서 호출해야 한다.</summary>
    public void Start()
    {
        if (_hookHandle != IntPtr.Zero) return;

        _uiContext = SynchronizationContext.Current;
        var module = Native.GetModuleHandleW(IntPtr.Zero);
        _hookHandle = Native.SetWindowsHookExW(Native.WH_KEYBOARD_LL, _hookProc, module, 0);

        if (_hookHandle == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                $"키보드 후크를 설치하지 못했습니다. (Win32 오류 {Marshal.GetLastWin32Error()})");
        }
    }

    public void Stop()
    {
        if (_hookHandle == IntPtr.Zero) return;

        Native.UnhookWindowsHookEx(_hookHandle);
        _hookHandle = IntPtr.Zero;
        Reset();
    }

    public void Configure(EngineConfig config, HangulMethod hangulMethod, bool paused)
    {
        Reset();
        Volatile.Write(ref _snapshot, new Snapshot(config, hangulMethod, paused));
    }

    /// <summary>합성해 둔 Ctrl 을 확실히 떼고 상태를 초기화한다.</summary>
    public void Reset() => Run(EngineInput.Reset);

    /// <summary>
    /// 화면 잠금 · Ctrl+Alt+Del · 권한 상승 창으로의 포커스 이동 등으로 키업을 놓쳤을 때
    /// Ctrl 이 눌린 채 남는 것을 막는다. UI 타이머에서 주기적으로 부른다.
    /// </summary>
    public void Watchdog()
    {
        bool caps, leftCtrl, rightCtrl;

        lock (_gate)
        {
            // 평소에는 눌려 있는 트리거가 없다. 그럴 땐 여기서 끝난다.
            if (!_state.AnyHeld) return;

            caps = _state.CapsHeld;
            leftCtrl = _state.LeftCtrlHeld;
            rightCtrl = _state.RightCtrlHeld;
        }

        // P/Invoke 는 락 밖에서. 후크 스레드가 락을 기다리게 만들지 않는다.
        var now = Environment.TickCount64;

        var stale =
            IsStale(caps, TriggerKey.Caps, now) ||
            IsStale(leftCtrl, TriggerKey.LeftCtrl, now) ||
            IsStale(rightCtrl, TriggerKey.RightCtrl, now);

        if (stale) Reset();
    }

    /// <summary>
    /// 엔진이 눌렸다고 믿는 트리거가 사실은 유실된 것인지 판정한다.
    ///
    /// GetAsyncKeyState 만으로는 안 된다. 우리가 후크에서 삼킨 키는 비동기 키 상태에
    /// 아예 반영되지 않기 때문이다(실측: 통과시키는 Shift·Ctrl 은 94% 구간에서 눌림으로
    /// 잡히는데, 삼키는 CapsLock 은 0%). 그래서 예전에는 CapsLock 을 1초 넘게 누르고
    /// 있으면 워치독이 유실로 오판하고 합성해 둔 Ctrl 을 떼 버렸다.
    ///
    /// 두 번째 근거로 "마지막으로 본 키다운 이후의 침묵"을 함께 본다. 키를 누르고 있으면
    /// 자동 반복 키다운이 계속 들어오므로(실측: CapsLock 도 31ms 간격으로 반복하며 그동안
    /// 키업은 하나도 없다) 침묵은 곧 유실을 뜻한다. 둘 다 성립할 때만 유실로 본다.
    /// </summary>
    private bool IsStale(bool held, TriggerKey key, long now)
    {
        if (!held) return false;

        // 통과시키는 트리거(좌·우 Ctrl)는 이 근거가 그대로 유효하다. 눌려 있으면 여기서 끝.
        if (Native.IsPhysicallyDown(key.VirtualKey)) return false;

        return now - Volatile.Read(ref _lastTriggerDown[key.Index]) > StaleAfterMs;
    }

    // ---- 후크 -------------------------------------------------------------

    private unsafe IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode != Native.HC_ACTION)
        {
            return Native.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }

        // lParam 은 KBDLLHOOKSTRUCT 를 가리킨다. blittable 이라 그대로 읽으면 된다.
        // Marshal.PtrToStructure 는 키 이벤트마다 호출과 복사를 한 번씩 더 만든다.
        var data = (Native.KBDLLHOOKSTRUCT*)lParam;

        // 우리가 만들어 넣은 입력은 락도 잡지 않고 그대로 통과시킨다.
        // (락을 잡으면 SendInput 호출 스레드와 교착할 수 있다.)
        if (data->dwExtraInfo == Native.InjectedMarker)
        {
            return Native.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }

        var message = (int)wParam;
        var isDown = message is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN;
        var isUp = message is Native.WM_KEYUP or Native.WM_SYSKEYUP;

        if (!isDown && !isUp)
        {
            return Native.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }

        var extended = (data->flags & Native.LLKHF_EXTENDED) != 0;
        var suppress = Handle((int)data->vkCode, (int)data->scanCode, extended, isDown);

        return suppress ? (IntPtr)1 : Native.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    private bool Handle(int vk, int scan, bool extended, bool isDown)
    {
        var snapshot = Volatile.Read(ref _snapshot);
        if (snapshot.Paused) return false;

        EngineInput input;

        if (TryTriggerFor(vk, out var trigger) && snapshot.Config.IsEnabled(trigger))
        {
            var now = Environment.TickCount64;

            if (isDown)
            {
                // 자동 반복 키다운도 여기로 온다. 워치독이 "누르고 있음"의 근거로 삼는다.
                Volatile.Write(ref _lastTriggerDown[trigger.Index], now);
            }

            input = isDown
                ? EngineInput.NewTriggerDown(trigger, now, Native.IsPhysicallyDown(Native.VK_SHIFT))
                : EngineInput.NewTriggerUp(trigger, now);
        }
        else if (isDown)
        {
            input = EngineInput.NewOtherKeyDown(vk, scan, extended);
        }
        else
        {
            // 관심 없는 키의 키업은 상태기계를 거칠 필요가 없다.
            return false;
        }

        return Run(snapshot, input);
    }

    private static bool TryTriggerFor(int vk, out TriggerKey trigger)
    {
        switch (vk)
        {
            case Native.VK_CAPITAL:
                trigger = TriggerKey.Caps;
                return true;

            case Native.VK_LCONTROL:
                trigger = TriggerKey.LeftCtrl;
                return true;

            case Native.VK_RCONTROL:
                trigger = TriggerKey.RightCtrl;
                return true;

            default:
                trigger = default;
                return false;
        }
    }

    private bool Run(EngineInput input) => Run(Volatile.Read(ref _snapshot), input);

    /// <summary>
    /// 상태 전이는 락 안에서, 실제 SendInput / 한영 전송은 락 밖에서 한다.
    /// SendInput 은 후크 스레드를 거치므로 락을 쥔 채 부르면 교착 위험이 있다.
    /// </summary>
    private bool Run(Snapshot snapshot, EngineInput input)
    {
        bool hangul;
        bool suppress;

        lock (_gate)
        {
            InputSynth.Begin();
            _pendingHangul = false;

            var result = Engine.Step(snapshot.Config, _state, input);
            _state = result.NextState;
            Engine.ApplyEffects(this, result.Effects);

            hangul = _pendingHangul;
            suppress = result.Suppress;
        }

        // 버퍼는 스레드마다 따로 있으므로 락 밖에서 꺼내도 다른 스레드가 덮어쓰지 않는다.
        InputSynth.Flush();

        if (hangul) DispatchHangul(snapshot.Method);

        return suppress;
    }

    private void DispatchHangul(HangulMethod method)
    {
        if (method == HangulMethod.ImeApi)
        {
            // WM_IME_CONTROL 은 다른 프로세스로 가는 동기 메시지다. 상대가 굼뜨면
            // SendMessageTimeout 이 제한 시간만큼 이 스레드를 붙잡는데, 여기가 곧 후크
            // 스레드라 그동안 시스템 전체의 키 입력이 멈춘다. 배경 스레드로 넘긴다.
            // 대상 창은 지금 이 순간의 포커스 창이어야 하므로 여기서 미리 읽는다.
            ThreadPool.UnsafeQueueUserWorkItem(
                static foreground => HangulSender.ToggleViaImeApi(foreground),
                Native.GetForegroundWindow(),
                preferLocal: false);

            return;
        }

        var context = _uiContext;

        if (context is null)
        {
            HangulSender.Toggle(method);
            return;
        }

        // 후크 콜백 안에서 바로 쏘면 방금 통과시킨 Ctrl 키업보다 앞설 수 있다.
        // UI 스레드 큐에 넣어 후크가 반환된 뒤에 실행되도록 한다.
        context.Post(ToggleOnUiThread, method);
    }

    // ---- IEffectSink ------------------------------------------------------

    public void SendCtrlDown()
        => InputSynth.Key(Native.VK_LCONTROL, Native.SCAN_LCONTROL, extended: false, keyUp: false);

    public void SendCtrlUp()
        => InputSynth.Key(Native.VK_LCONTROL, Native.SCAN_LCONTROL, extended: false, keyUp: true);

    public void SendHangulToggle() => _pendingHangul = true;

    public void SendCapsLockToggle() => InputSynth.Tap(Native.VK_CAPITAL, Native.SCAN_CAPITAL);

    public void ResendKey(int vk, int scan, bool extended)
        => InputSynth.Key(vk, (ushort)scan, extended, keyUp: false);

    public void ArmHoldTimer(TriggerKey key, int delayMs) => _holdTimers.Arm(key, delayMs);

    public void DisarmHoldTimer(TriggerKey key) => _holdTimers.Disarm(key);

    private void OnHoldTimerElapsed(TriggerKey key) => Run(EngineInput.NewHoldTimerElapsed(key));

    public void Dispose()
    {
        Stop();
        _holdTimers.Dispose();
    }

    /// <summary>
    /// 한 번에 갈아 끼우는 설정 묶음. 불변이라 후크 스레드는 참조만 읽고 지나간다.
    /// </summary>
    private sealed class Snapshot
    {
        public readonly EngineConfig Config;
        public readonly HangulMethod Method;
        public readonly bool Paused;

        public Snapshot(EngineConfig config, HangulMethod method, bool paused)
        {
            Config = config;
            Method = method;
            Paused = paused;
        }
    }
}
