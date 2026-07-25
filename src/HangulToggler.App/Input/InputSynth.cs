using HangulToggler.App.Interop;

namespace HangulToggler.App.Input;

/// <summary>
/// SendInput 배치 빌더. 여러 키 이벤트를 한 번의 호출로 밀어 넣어야
/// OS 입력 큐에서 순서가 뒤집히지 않는다. (예: Ctrl 다운 → C 다운)
///
/// 버퍼는 스레드마다 하나씩 만들어 두고 계속 재사용한다. 이 경로는 키 이벤트마다
/// 지나가므로 배치를 새로 만들면 그대로 GC 쓰레기가 된다. 스레드마다 따로 두는 덕에
/// 채워 넣기는 락 안에서, 실제 SendInput 은 락 밖에서 해도 서로를 덮어쓰지 않는다.
/// </summary>
internal static class InputSynth
{
    /// <summary>한 번의 상태 전이가 만드는 입력은 많아야 셋(Reset 시 Ctrl 업 3개)이다. 여유를 둔다.</summary>
    private const int Capacity = 8;

    [System.ThreadStatic] private static Native.INPUT[]? t_items;
    [System.ThreadStatic] private static int t_count;

    /// <summary>새 배치를 시작한다.</summary>
    public static void Begin() => t_count = 0;

    public static void Key(int vk, ushort scan, bool extended, bool keyUp)
    {
        if (t_count >= Capacity) return; // 상태기계상 도달할 수 없다. 넘치면 조용히 버린다.

        var items = t_items ??= new Native.INPUT[Capacity];

        uint flags = 0;
        if (extended) flags |= Native.KEYEVENTF_EXTENDEDKEY;
        if (keyUp) flags |= Native.KEYEVENTF_KEYUP;

        ref var slot = ref items[t_count++];
        slot = default; // 공용체의 다른 필드에 지난 배치의 값이 남지 않도록.
        slot.type = Native.INPUT_KEYBOARD;
        slot.u.ki.wVk = (ushort)vk;
        slot.u.ki.wScan = scan;
        slot.u.ki.dwFlags = flags;
        slot.u.ki.dwExtraInfo = Native.InjectedMarker;
    }

    public static void Tap(int vk, ushort scan, bool extended = false)
    {
        Key(vk, scan, extended, keyUp: false);
        Key(vk, scan, extended, keyUp: true);
    }

    /// <summary>쌓아 둔 이벤트를 한 번의 SendInput 으로 내보낸다.</summary>
    public static uint Flush()
    {
        var count = t_count;
        t_count = 0;

        if (count == 0 || t_items is null) return 0;

        return Native.SendInput((uint)count, ref t_items[0], Native.InputSize);
    }
}
