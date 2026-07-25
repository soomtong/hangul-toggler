using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace HangulToggler.App.Interop;

/// <summary>
/// 저수준 키보드 후크와 입력 합성에 필요한 Win32 정의 모음.
///
/// 후크 경로에 있는 함수는 <see cref="LibraryImportAttribute"/> 로 선언한다.
/// 소스 생성기가 마샬링 없는 직접 호출 코드를 만들어 주므로,
/// 실행 시점에 스텁을 만들어 거치는 <c>DllImport</c> 보다 짧게 들어간다.
/// </summary>
internal static partial class Native
{
    // ---- 후크 -------------------------------------------------------------

    public const int WH_KEYBOARD_LL = 13;
    public const int HC_ACTION = 0;

    public const int WM_KEYDOWN = 0x0100;
    public const int WM_KEYUP = 0x0101;
    public const int WM_SYSKEYDOWN = 0x0104;
    public const int WM_SYSKEYUP = 0x0105;

    public const uint LLKHF_EXTENDED = 0x01;

    // ---- 가상 키 코드 -----------------------------------------------------

    public const int VK_CAPITAL = 0x14;
    public const int VK_HANGUL = 0x15;
    public const int VK_SHIFT = 0x10;
    public const int VK_LCONTROL = 0xA2;
    public const int VK_RCONTROL = 0xA3;
    public const int VK_RMENU = 0xA5;

    public const ushort SCAN_LCONTROL = 0x1D;
    public const ushort SCAN_CAPITAL = 0x3A;
    public const ushort SCAN_HANGUL = 0xF2;
    public const ushort SCAN_RMENU = 0x38;

    // ---- 입력 합성 --------------------------------------------------------

    public const uint INPUT_KEYBOARD = 1;
    public const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    public const uint KEYEVENTF_KEYUP = 0x0002;

    /// <summary>
    /// 우리가 직접 만들어 넣은 입력을 후크에서 알아보기 위한 표식 ("HANG").
    /// </summary>
    public static readonly UIntPtr InjectedMarker = (UIntPtr)0x48414E47u;

    /// <summary>INPUT 한 개의 크기. JIT 가 상수로 접어 넣는다.</summary>
    public static int InputSize => Unsafe.SizeOf<INPUT>();

    // ---- IME --------------------------------------------------------------

    public const int WM_IME_CONTROL = 0x0283;
    public const int IMC_GETCONVERSIONMODE = 0x0001;
    public const int IMC_SETCONVERSIONMODE = 0x0002;
    public const int IME_CMODE_NATIVE = 0x0001;
    public const uint SMTO_ABORTIFHUNG = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT
    {
        public uint type;
        public INPUTUNION u;
    }

    public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    // 델리게이트를 넘겨야 해서 이 하나만 DllImport 로 남는다. 시작할 때 한 번만 부른다.
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr SetWindowsHookExW(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnhookWindowsHookEx(IntPtr hhk);

    [LibraryImport("user32.dll")]
    public static partial IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    /// <summary>lpModuleName 이 NULL 이면 현재 프로세스 실행 파일의 핸들을 준다.</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial IntPtr GetModuleHandleW(IntPtr lpModuleName);

    /// <summary>반환값을 쓰지 않으므로 SetLastError 를 켜지 않는다 (호출마다 드는 비용이 있다).</summary>
    [LibraryImport("user32.dll")]
    public static partial uint SendInput(uint nInputs, ref INPUT pInputs, int cbSize);

    [LibraryImport("user32.dll")]
    public static partial short GetAsyncKeyState(int vKey);

    [LibraryImport("user32.dll")]
    public static partial IntPtr GetForegroundWindow();

    [LibraryImport("imm32.dll")]
    public static partial IntPtr ImmGetDefaultIMEWnd(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    public static partial IntPtr SendMessageTimeoutW(
        IntPtr hWnd,
        int msg,
        IntPtr wParam,
        IntPtr lParam,
        uint flags,
        uint timeout,
        out IntPtr result);

    /// <summary>키가 물리적으로 눌려 있는가.</summary>
    public static bool IsPhysicallyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
}
