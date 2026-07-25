using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using HangulToggler.App.Interop;
using HangulToggler.Core;

namespace HangulToggler.App.Input;

/// <summary>
/// 저수준 키보드 후크를 걸고, 들어온 이벤트를 F# 상태기계에 넘긴 뒤
/// 상태기계가 돌려준 부수효과를 실제 Win32 호출로 수행한다.
/// </summary>
internal sealed class KeyboardEngine : IEffectSink, IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<TriggerKey, Timer> _holdTimers = new();
    private readonly Native.LowLevelKeyboardProc _hookProc;

    private IntPtr _hookHandle = IntPtr.Zero;
    private SynchronizationContext? _uiContext;

    private EngineState _state = EngineState.Initial;
    private EngineConfig _config = EngineConfig.Default;
    private HangulMethod _hangulMethod = HangulMethod.VkHangul;
    private bool _paused;

    // ProcessLocked 한 번 동안 모이는 출력. 락 밖에서 비운다.
    private InputBatch _pendingInput = new();
    private bool _pendingHangul;

    public KeyboardEngine()
    {
        // 델리게이트를 필드로 붙들어야 GC 가 후크 콜백을 수거하지 않는다.
        _hookProc = HookCallback;
    }

    /// <summary>메시지 루프가 있는 스레드(= UI 스레드)에서 호출해야 한다.</summary>
    public void Start()
    {
        if (_hookHandle != IntPtr.Zero) return;

        _uiContext = SynchronizationContext.Current;
        var module = Native.GetModuleHandleW(null);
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

        lock (_gate)
        {
            _config = config;
            _hangulMethod = hangulMethod;
            _paused = paused;
        }
    }

    /// <summary>합성해 둔 Ctrl 을 확실히 떼고 상태를 초기화한다.</summary>
    public void Reset() => Run(EngineInput.Reset);

    /// <summary>
    /// 화면 잠금 · Ctrl+Alt+Del 등으로 키업을 놓쳤을 때 Ctrl 이 눌린 채 남는 것을 막는다.
    /// UI 타이머에서 주기적으로 부른다.
    /// </summary>
    public void Watchdog()
    {
        bool stale;

        lock (_gate)
        {
            stale = false;
            foreach (var key in _state.HeldKeys)
            {
                if (!Native.IsPhysicallyDown(key.VirtualKey))
                {
                    stale = true;
                    break;
                }
            }
        }

        if (stale) Reset();
    }

    // ---- 후크 -------------------------------------------------------------

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode != Native.HC_ACTION)
        {
            return Native.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }

        var data = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);

        // 우리가 만들어 넣은 입력은 락도 잡지 않고 그대로 통과시킨다.
        // (락을 잡으면 SendInput 호출 스레드와 교착할 수 있다.)
        if (data.dwExtraInfo == Native.InjectedMarker)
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

        var extended = (data.flags & Native.LLKHF_EXTENDED) != 0;
        var suppress = Handle((int)data.vkCode, (int)data.scanCode, extended, isDown);

        return suppress ? (IntPtr)1 : Native.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    private bool Handle(int vk, int scan, bool extended, bool isDown)
    {
        bool paused;
        EngineConfig config;

        lock (_gate)
        {
            paused = _paused;
            config = _config;
        }

        if (paused) return false;

        var trigger = TriggerFor(vk);
        EngineInput input;

        if (trigger is not null && config.IsEnabled(trigger))
        {
            var now = Environment.TickCount64;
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

        return Run(input);
    }

    private static TriggerKey? TriggerFor(int vk) => vk switch
    {
        Native.VK_CAPITAL => TriggerKey.Caps,
        Native.VK_LCONTROL => TriggerKey.LeftCtrl,
        Native.VK_RCONTROL => TriggerKey.RightCtrl,
        _ => null,
    };

    /// <summary>
    /// 상태 전이는 락 안에서, 실제 SendInput / 한영 전송은 락 밖에서 한다.
    /// SendInput 은 후크 스레드를 거치므로 락을 쥔 채 부르면 교착 위험이 있다.
    /// </summary>
    private bool Run(EngineInput input)
    {
        InputBatch batch;
        bool hangul;
        HangulMethod method;
        bool suppress;

        lock (_gate)
        {
            _pendingInput = new InputBatch();
            _pendingHangul = false;

            var result = Engine.Step(_config, _state, input);
            _state = result.NextState;
            Engine.ApplyEffects(this, result.Effects);

            batch = _pendingInput;
            hangul = _pendingHangul;
            method = _hangulMethod;
            suppress = result.Suppress;
        }

        batch.Flush();
        if (hangul) DispatchHangul(method);

        return suppress;
    }

    private void DispatchHangul(HangulMethod method)
    {
        var context = _uiContext;

        if (context is null)
        {
            HangulSender.Toggle(method);
            return;
        }

        // 후크 콜백 안에서 바로 쏘면 방금 통과시킨 Ctrl 키업보다 앞설 수 있다.
        // UI 스레드 큐에 넣어 후크가 반환된 뒤에 실행되도록 한다.
        context.Post(_ => HangulSender.Toggle(method), null);
    }

    // ---- IEffectSink ------------------------------------------------------

    public void SendCtrlDown()
        => _pendingInput.Key(Native.VK_LCONTROL, Native.SCAN_LCONTROL, extended: false, keyUp: false);

    public void SendCtrlUp()
        => _pendingInput.Key(Native.VK_LCONTROL, Native.SCAN_LCONTROL, extended: false, keyUp: true);

    public void SendHangulToggle() => _pendingHangul = true;

    public void SendCapsLockToggle()
        => _pendingInput.Tap(Native.VK_CAPITAL, Native.SCAN_CAPITAL);

    public void ResendKey(int vk, int scan, bool extended)
        => _pendingInput.Key(vk, (ushort)scan, extended, keyUp: false);

    public void ArmHoldTimer(TriggerKey key, int delayMs)
    {
        if (!_holdTimers.TryGetValue(key, out var timer))
        {
            timer = new Timer(OnHoldTimerElapsed, key, Timeout.Infinite, Timeout.Infinite);
            _holdTimers[key] = timer;
        }

        timer.Change(delayMs, Timeout.Infinite);
    }

    public void DisarmHoldTimer(TriggerKey key)
    {
        if (_holdTimers.TryGetValue(key, out var timer))
        {
            timer.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    private void OnHoldTimerElapsed(object? state)
    {
        if (state is not TriggerKey key) return;
        Run(EngineInput.NewHoldTimerElapsed(key));
    }

    public void Dispose()
    {
        Stop();

        foreach (var timer in _holdTimers.Values) timer.Dispose();
        _holdTimers.Clear();
    }
}
