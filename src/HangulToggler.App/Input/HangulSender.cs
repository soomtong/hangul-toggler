using System;
using HangulToggler.App.Interop;

namespace HangulToggler.App.Input;

/// <summary>
/// 한/영 토글을 IME 로 전달하는 방식. IME 구현마다 받아들이는 신호가 달라서 선택지를 둔다.
/// </summary>
public enum HangulMethod
{
    /// <summary>SendInput 으로 VK_HANGUL 을 합성한다. 대부분의 환경에서 동작.</summary>
    VkHangul = 0,

    /// <summary>VK_HANGUL 을 한/영 키의 실제 스캔코드(0xF2)와 함께 보낸다. 스캔코드를 보는 IME 용.</summary>
    VkHangulWithScanCode = 1,

    /// <summary>오른쪽 Alt 를 한/영으로 쓰는 구형 한글 키보드 레이아웃 방식.</summary>
    RightAlt = 2,

    /// <summary>
    /// 포커스 창의 기본 IME 창에 WM_IME_CONTROL 을 보내 변환 모드를 직접 뒤집는다.
    /// 가짜 입력이 아니라 명령이라 가장 확실하지만, 표준 IME 프로토콜을 따르지 않는
    /// 3rd party IME(날개셋 등)에서는 무시될 수 있다.
    /// </summary>
    ImeApi = 3,
}

internal static class HangulSender
{
    /// <summary>
    /// 한/영 상태를 토글한다. ImeApi 가 실패하면 VK_HANGUL 합성으로 자동 폴백한다.
    /// </summary>
    public static void Toggle(HangulMethod method)
    {
        switch (method)
        {
            case HangulMethod.VkHangul:
                SendVirtualKey(Native.VK_HANGUL, scan: 0, extended: false);
                break;

            case HangulMethod.VkHangulWithScanCode:
                SendVirtualKey(Native.VK_HANGUL, Native.SCAN_HANGUL, extended: false);
                break;

            case HangulMethod.RightAlt:
                SendVirtualKey(Native.VK_RMENU, Native.SCAN_RMENU, extended: true);
                break;

            case HangulMethod.ImeApi:
                ToggleViaImeApi(Native.GetForegroundWindow());
                break;

            default:
                SendVirtualKey(Native.VK_HANGUL, scan: 0, extended: false);
                break;
        }
    }

    /// <summary>
    /// 포커스 창의 IME 창에 변환 모드 반전을 명령한다. 실패하면 VK_HANGUL 합성으로 폴백한다.
    ///
    /// SendMessageTimeout 은 상대 프로세스가 메시지를 처리할 때까지(또는 제한 시간까지)
    /// 기다린다. 후크 스레드에서 부르면 그 시간만큼 시스템 전체의 키 입력이 멈추므로
    /// 반드시 배경 스레드에서 부른다.
    /// </summary>
    public static void ToggleViaImeApi(IntPtr foreground)
    {
        if (!TryImeApiToggle(foreground))
        {
            SendVirtualKey(Native.VK_HANGUL, scan: 0, extended: false);
        }
    }

    private static void SendVirtualKey(int vk, ushort scan, bool extended)
    {
        InputSynth.Begin();
        InputSynth.Tap(vk, scan, extended);
        InputSynth.Flush();
    }

    private static bool TryImeApiToggle(IntPtr foreground)
    {
        if (foreground == IntPtr.Zero) return false;

        var imeWindow = Native.ImmGetDefaultIMEWnd(foreground);
        if (imeWindow == IntPtr.Zero) return false;

        var ok = Native.SendMessageTimeoutW(
            imeWindow,
            Native.WM_IME_CONTROL,
            (IntPtr)Native.IMC_GETCONVERSIONMODE,
            IntPtr.Zero,
            Native.SMTO_ABORTIFHUNG,
            200,
            out var mode);

        if (ok == IntPtr.Zero) return false;

        var flipped = (IntPtr)(mode.ToInt64() ^ Native.IME_CMODE_NATIVE);

        var applied = Native.SendMessageTimeoutW(
            imeWindow,
            Native.WM_IME_CONTROL,
            (IntPtr)Native.IMC_SETCONVERSIONMODE,
            flipped,
            Native.SMTO_ABORTIFHUNG,
            200,
            out _);

        return applied != IntPtr.Zero;
    }

    public static string DisplayName(HangulMethod method) => method switch
    {
        HangulMethod.VkHangul => "VK_HANGUL (기본)",
        HangulMethod.VkHangulWithScanCode => "VK_HANGUL + 스캔코드 0xF2",
        HangulMethod.RightAlt => "오른쪽 Alt",
        HangulMethod.ImeApi => "IME API (WM_IME_CONTROL)",
        _ => method.ToString(),
    };
}
