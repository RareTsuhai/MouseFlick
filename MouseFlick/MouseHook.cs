using System;
using System.Runtime.InteropServices;

namespace MouseFlick;

public enum MouseButtonKind
{
    Left,
    Right,
    Middle,
}

public sealed class MouseHookEventArgs : EventArgs
{
    public required int Message { get; init; }
    public required MouseButtonKind Button { get; init; }
    public required bool IsDown { get; init; }
    public required int X { get; init; }
    public required int Y { get; init; }

    /// <summary>True for wheel rotation; WheelDelta is +up / -down.</summary>
    public bool IsWheel { get; init; }
    public int WheelDelta { get; init; }

    /// <summary>Set to true to swallow the event instead of passing it on.</summary>
    public bool Handled { get; set; }
}

/// <summary>
/// Global low-level mouse hook. The handler runs on the thread that
/// installed the hook and must return quickly; Windows silently removes
/// hooks that take too long.
/// </summary>
public sealed class MouseHook : IDisposable
{
    private readonly NativeMethods.LowLevelMouseProc _callback;
    private IntPtr _hookHandle;

    public event EventHandler<MouseHookEventArgs>? MouseEvent;

    public MouseHook()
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
            NativeMethods.WH_MOUSE_LL, _callback, module, 0);

        if (_hookHandle == IntPtr.Zero)
            throw new InvalidOperationException(
                $"SetWindowsHookEx failed: {Marshal.GetLastWin32Error()}");
    }

    private IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var data = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
            var injected = (data.Flags & NativeMethods.LLMHF_INJECTED) != 0;
            var message = wParam.ToInt32();

            if (!injected && message == NativeMethods.WM_MOUSEWHEEL)
            {
                var wheelArgs = new MouseHookEventArgs
                {
                    Message = message,
                    Button = MouseButtonKind.Middle,
                    IsDown = false,
                    X = data.Pt.X,
                    Y = data.Pt.Y,
                    IsWheel = true,
                    WheelDelta = (short)(data.MouseData >> 16),
                };

                try
                {
                    MouseEvent?.Invoke(this, wheelArgs);
                }
                catch
                {
                    // Never let an exception escape into the hook chain.
                }

                if (wheelArgs.Handled)
                    return (IntPtr)1;
            }
            else if (!injected && TryMapButton(message, out var button, out var isDown))
            {
                var args = new MouseHookEventArgs
                {
                    Message = message,
                    Button = button,
                    IsDown = isDown,
                    X = data.Pt.X,
                    Y = data.Pt.Y,
                };

                try
                {
                    MouseEvent?.Invoke(this, args);
                }
                catch
                {
                    // Never let an exception escape into the hook chain.
                }

                if (args.Handled)
                    return (IntPtr)1;
            }
        }

        return NativeMethods.CallNextHookEx(_hookHandle, code, wParam, lParam);
    }

    private static bool TryMapButton(int message, out MouseButtonKind button, out bool isDown)
    {
        switch (message)
        {
            case NativeMethods.WM_LBUTTONDOWN:
                button = MouseButtonKind.Left; isDown = true; return true;
            case NativeMethods.WM_LBUTTONUP:
                button = MouseButtonKind.Left; isDown = false; return true;
            case NativeMethods.WM_RBUTTONDOWN:
                button = MouseButtonKind.Right; isDown = true; return true;
            case NativeMethods.WM_RBUTTONUP:
                button = MouseButtonKind.Right; isDown = false; return true;
            case NativeMethods.WM_MBUTTONDOWN:
                button = MouseButtonKind.Middle; isDown = true; return true;
            case NativeMethods.WM_MBUTTONUP:
                button = MouseButtonKind.Middle; isDown = false; return true;
            default:
                button = default; isDown = false; return false;
        }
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
