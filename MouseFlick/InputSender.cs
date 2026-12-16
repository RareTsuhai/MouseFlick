using System;
using System.Runtime.InteropServices;

namespace MouseFlick;

/// <summary>
/// Sends keystrokes to the focused application. Kana are sent as romaji
/// letter keys so the user's IME composes and converts them as usual;
/// symbols are sent as Unicode input.
/// </summary>
public static class InputSender
{
    public static void SendRomaji(string romaji)
    {
        foreach (var c in romaji)
        {
            if (c is >= 'a' and <= 'z')
                SendVirtualKey(c - 'a' + 'A');
        }
    }

    public static void SendText(string text)
    {
        foreach (var c in text)
        {
            if (c is >= 'a' and <= 'z')
            {
                SendVirtualKey(c - 'a' + 'A');
            }
            else if (c is >= 'A' and <= 'Z')
            {
                SendVirtualKeyWithShift(c);
            }
            else if (c is >= '0' and <= '9')
            {
                SendVirtualKey(c);
            }
            else
            {
                SendUnicode(c);
            }
        }
    }

    /// <summary>Send as Unicode, bypassing the IME entirely.</summary>
    public static void SendTextDirect(string text)
    {
        foreach (var c in text)
            SendUnicode(c);
    }

    public static void SendFunctionKey(int number)
        => SendVirtualKey((ushort)(0x70 + number - 1)); // VK_F1..

    public static void SendBackspace() => SendVirtualKey(NativeMethods.VK_BACK);

    public static void SendDelete() => SendVirtualKey(NativeMethods.VK_DELETE);

    public static void SendTab() => SendVirtualKey(NativeMethods.VK_TAB);

    /// <summary>Ctrl+letter, for copy / paste / undo.</summary>
    public static void SendCtrlKey(char letter)
    {
        const ushort ctrl = 0x11; // VK_CONTROL
        var key = (ushort)char.ToUpperInvariant(letter);
        Send(new[]
        {
            KeyInput(ctrl, 0),
            KeyInput(key, 0),
            KeyInput(key, NativeMethods.KEYEVENTF_KEYUP),
            KeyInput(ctrl, NativeMethods.KEYEVENTF_KEYUP),
        });
    }

    /// <summary>Deletes from the caret back to the start of the line.</summary>
    public static void SendDeleteToLineStart()
    {
        SendVirtualKeyWithShift(NativeMethods.VK_HOME);
        SendBackspace();
    }

    /// <summary>Space doubles as the IME conversion key.</summary>
    public static void SendSpace() => SendVirtualKey(NativeMethods.VK_SPACE);

    public static void SendEnter() => SendVirtualKey(NativeMethods.VK_RETURN);

    public static void SendShiftEnter()
        => SendVirtualKeyWithShift(NativeMethods.VK_RETURN);

    public static void SendCtrlEnter()
    {
        const ushort ctrl = 0x11; // VK_CONTROL
        var enter = (ushort)NativeMethods.VK_RETURN;
        Send(new[]
        {
            KeyInput(ctrl, 0),
            KeyInput(enter, 0),
            KeyInput(enter, NativeMethods.KEYEVENTF_KEYUP),
            KeyInput(ctrl, NativeMethods.KEYEVENTF_KEYUP),
        });
    }

    public static void SendLeft() => SendVirtualKey(NativeMethods.VK_LEFT);

    public static void SendRight() => SendVirtualKey(NativeMethods.VK_RIGHT);

    public static void SendUp() => SendVirtualKey(NativeMethods.VK_UP);

    public static void SendDown() => SendVirtualKey(NativeMethods.VK_DOWN);

    /// <summary>The physical 半角/全角 key (VK_KANJI).</summary>
    public static void SendKanjiToggle() => SendVirtualKey(0x19);

    /// <summary>Ctrl+Left / Ctrl+Right, for segment-boundary cycling.</summary>
    public static void SendCtrlArrow(bool left)
    {
        const ushort ctrl = 0x11; // VK_CONTROL
        var arrow = (ushort)(left
            ? NativeMethods.VK_LEFT
            : NativeMethods.VK_RIGHT);
        Send(new[]
        {
            KeyInput(ctrl, 0),
            KeyInput(arrow, 0),
            KeyInput(arrow, NativeMethods.KEYEVENTF_KEYUP),
            KeyInput(ctrl, NativeMethods.KEYEVENTF_KEYUP),
        });
    }

    private static void SendVirtualKey(int virtualKey)
    {
        Send(new[]
        {
            KeyInput((ushort)virtualKey, 0),
            KeyInput((ushort)virtualKey, NativeMethods.KEYEVENTF_KEYUP),
        });
    }

    private static void SendVirtualKeyWithShift(int virtualKey)
    {
        const ushort shift = 0x10; // VK_SHIFT
        Send(new[]
        {
            KeyInput(shift, 0),
            KeyInput((ushort)virtualKey, 0),
            KeyInput((ushort)virtualKey, NativeMethods.KEYEVENTF_KEYUP),
            KeyInput(shift, NativeMethods.KEYEVENTF_KEYUP),
        });
    }

    private static void SendUnicode(char c)
    {
        Send(new[]
        {
            new NativeMethods.INPUT
            {
                Type = NativeMethods.INPUT_KEYBOARD,
                Keyboard = new NativeMethods.KEYBDINPUT
                {
                    VirtualKey = 0,
                    ScanCode = c,
                    Flags = NativeMethods.KEYEVENTF_UNICODE,
                },
            },
            new NativeMethods.INPUT
            {
                Type = NativeMethods.INPUT_KEYBOARD,
                Keyboard = new NativeMethods.KEYBDINPUT
                {
                    VirtualKey = 0,
                    ScanCode = c,
                    Flags = NativeMethods.KEYEVENTF_UNICODE | NativeMethods.KEYEVENTF_KEYUP,
                },
            },
        });
    }

    private static NativeMethods.INPUT KeyInput(ushort virtualKey, uint flags) => new()
    {
        Type = NativeMethods.INPUT_KEYBOARD,
        Keyboard = new NativeMethods.KEYBDINPUT
        {
            VirtualKey = virtualKey,
            ScanCode = 0,
            Flags = flags,
        },
    };

    private static void Send(NativeMethods.INPUT[] inputs)
    {
        NativeMethods.SendInput((uint)inputs.Length, inputs,
            Marshal.SizeOf<NativeMethods.INPUT>());
    }

    /// <summary>Replays a swallowed mouse button press/release.</summary>
    public static void ReplayMouseButton(MouseButtonKind button, bool down)
    {
        var flags = (button, down) switch
        {
            (MouseButtonKind.Right, true) => NativeMethods.MOUSEEVENTF_RIGHTDOWN,
            (MouseButtonKind.Right, false) => NativeMethods.MOUSEEVENTF_RIGHTUP,
            (MouseButtonKind.Middle, true) => NativeMethods.MOUSEEVENTF_MIDDLEDOWN,
            (MouseButtonKind.Middle, false) => NativeMethods.MOUSEEVENTF_MIDDLEUP,
            _ => 0u,
        };

        if (flags != 0)
            NativeMethods.mouse_event(flags, 0, 0, 0, IntPtr.Zero);
    }
}
