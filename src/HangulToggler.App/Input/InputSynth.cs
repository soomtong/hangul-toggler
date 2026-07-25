using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using HangulToggler.App.Interop;

namespace HangulToggler.App.Input;

/// <summary>
/// SendInput 배치 빌더. 여러 키 이벤트를 한 번의 호출로 밀어 넣어야
/// OS 입력 큐에서 순서가 뒤집히지 않는다. (예: Ctrl 다운 → C 다운)
/// </summary>
internal sealed class InputBatch
{
    private readonly List<Native.INPUT> _items = new(4);

    public InputBatch Key(int vk, ushort scan, bool extended, bool keyUp)
    {
        uint flags = 0;
        if (extended) flags |= Native.KEYEVENTF_EXTENDEDKEY;
        if (keyUp) flags |= Native.KEYEVENTF_KEYUP;

        _items.Add(new Native.INPUT
        {
            type = Native.INPUT_KEYBOARD,
            u = new Native.INPUTUNION
            {
                ki = new Native.KEYBDINPUT
                {
                    wVk = (ushort)vk,
                    wScan = scan,
                    dwFlags = flags,
                    time = 0,
                    dwExtraInfo = Native.InjectedMarker,
                },
            },
        });

        return this;
    }

    public InputBatch Tap(int vk, ushort scan, bool extended = false)
        => Key(vk, scan, extended, keyUp: false).Key(vk, scan, extended, keyUp: true);

    public uint Flush()
    {
        if (_items.Count == 0) return 0;

        var array = _items.ToArray();
        _items.Clear();
        return Native.SendInput((uint)array.Length, array, Marshal.SizeOf<Native.INPUT>());
    }
}
