using System;
using System.Runtime.InteropServices;

namespace MouseFlick;

/// <summary>
/// Global low-level keyboard hook, observe-only: it never swallows
/// or alters a key, stores nothing, and reports only the virtual-key
/// code of physical key presses. MouseFlick uses it to notice when
/// the user types a composition on the physical keyboard, so the
/// wheel can convert it the same way as board input. Injected keys
/// (MouseFlick's own SendInput) are ignored.
/// </summary>
public sealed class KeyboardHook : IDisposable
{
    private readonly NativeMethods.LowLevelMouseProc _callback;
    private IntPtr _hookHandle;

    /// <summary>Raised for each physical key press, with its VK code.</summary>
    public event Action<int>? KeyDown;

    public KeyboardHook()
    {
        // Keep a reference so the delegate is not garbage collected.
        _callback = HookCallback;
    }

    public void Install()
    {
        if (_hookHandle != IntPtr.Zero)
            return;

        var module = NativeMethods.GetModuleHandle(null);
        _hookHandle = NativeMethods.SetWindowsHookEx(
            NativeMethods.WH_KEYBOARD_LL, _callback, module, 0);

        if (_hookHandle == IntPtr.Zero)
            throw new InvalidOperationException(
                $"SetWindowsHookEx failed: {Marshal.GetLastWin32Error()}");
    }

    private IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var message = wParam.ToInt32();
            if (message == NativeMethods.WM_KEYDOWN ||
                message == NativeMethods.WM_SYSKEYDOWN)
            {
                var data = Marshal.PtrToStructure<
                    NativeMethods.KBDLLHOOKSTRUCT>(lParam);
                var injected =
                    (data.Flags & NativeMethods.LLKHF_INJECTED) != 0;
                if (!injected)
                {
                    try
                    {
                        KeyDown?.Invoke((int)data.VkCode);
                    }
                    catch
                    {
                        // Never let an exception escape into the
                        // hook chain.
                    }
                }
            }
        }

        return NativeMethods.CallNextHookEx(
            _hookHandle, code, wParam, lParam);
    }

    public void Dispose()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
    }
}
