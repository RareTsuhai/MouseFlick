using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Drawing;
using System.Windows;
using System.Windows.Threading;
using MouseFlick.Core;
using WinForms = System.Windows.Forms;

namespace MouseFlick;

/// <summary>

public sealed partial class AppController
{
    private static bool TryGetCaretPoint(IntPtr foreground, out int x, out int y)
    {
        x = 0;
        y = 0;
        try
        {
            if (foreground == IntPtr.Zero)
                return false;

            var threadId = NativeMethods.GetWindowThreadProcessId(foreground, out _);
            var info = new NativeMethods.GUITHREADINFO
            {
                Size = (uint)System.Runtime.InteropServices.Marshal
                    .SizeOf<NativeMethods.GUITHREADINFO>(),
            };

            if (!NativeMethods.GetGUIThreadInfo(threadId, ref info) ||
                info.CaretWindow == IntPtr.Zero)
                return false;

            var point = new NativeMethods.POINT
            {
                X = info.CaretRect.Left,
                Y = info.CaretRect.Top,
            };
            if (!NativeMethods.ClientToScreen(info.CaretWindow, ref point))
                return false;

            x = point.X;
            y = point.Y;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Kana are sent as romaji keys, so with the IME off they land as
    /// plain alphabet ("mamama"). Turn the IME on for the board session
    /// and restore the previous state when the board closes.
    /// </summary>
    private void RefreshTextFocusCache()
    {
        if (System.Threading.Interlocked.Exchange(
                ref _textFocusRefreshInFlight, 1) == 1)
            return;
        System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                _textFocusCached = TextInputDetector.IsTextInputFocused();
                _textFocusCheckedAt = Environment.TickCount64;
            }
            catch
            {
                // Keep the previous value.
            }
            finally
            {
                System.Threading.Interlocked.Exchange(
                    ref _textFocusRefreshInFlight, 0);
            }
        });
    }

    private void TurnImeOn(IntPtr foreground)
    {
        _imeWindowToRestore = IntPtr.Zero;
        if (!_settings.ImeAutoOn)
            return;

        try
        {
            var imeWindow = NativeMethods.ImmGetDefaultIMEWnd(foreground);
            if (imeWindow == IntPtr.Zero)
                return;

            var isOpen = ImeControl(imeWindow,
                NativeMethods.IMC_GETOPENSTATUS, IntPtr.Zero);
            if (isOpen != IntPtr.Zero)
                return; // already on; nothing to restore

            ImeControl(imeWindow,
                NativeMethods.IMC_SETOPENSTATUS, (IntPtr)1);
            _imeWindowToRestore = imeWindow;
        }
        catch
        {
            // IME control is best-effort.
        }
    }

    /// <summary>
    /// WM_IME_CONTROL with a timeout. A plain SendMessage to a hung
    /// app blocks the caller forever; this runs inside the mouse
    /// hook, so it must never block.
    /// </summary>
    private static IntPtr ImeControl(IntPtr imeWindow, int command, IntPtr value)
    {
        NativeMethods.SendMessageTimeout(imeWindow,
            NativeMethods.WM_IME_CONTROL,
            (IntPtr)command, value,
            NativeMethods.SMTO_ABORTIFHUNG, 200, out var result);
        return result;
    }

    private void ToggleIme(int cursorX, int cursorY)
    {
        try
        {
            var foreground = NativeMethods.GetForegroundWindow();
            var target = foreground;
            if (foreground != IntPtr.Zero)
            {
                NativeMethods.GetWindowThreadProcessId(foreground, out var pid);
                if (pid == (uint)Environment.ProcessId)
                    target = _targetWindow;
            }
            if (target == IntPtr.Zero)
                target = _targetWindow;
            if (target == IntPtr.Zero)
                return;

            var imeWindow = NativeMethods.ImmGetDefaultIMEWnd(target);

            if (target != foreground)
                NativeMethods.SetForegroundWindow(target);
            InputSender.SendKanjiToggle();

            if (imeWindow != IntPtr.Zero)
            {
                _imeIndicatorWindow = imeWindow;
                // Badge sits just above the pad, following only
                // the mouse x, so it never covers the keys.
                _imeIndicatorX = cursorX;
                _imeIndicatorY = (int)_board.BoardTopPhysical + 8;
                _imeIndicatorTimer.Stop();
                _imeIndicatorTimer.Start();
            }

            _imeWindowToRestore = IntPtr.Zero;
            ClearKanaHistory();
            _sound.Play(ClickKind.Function);
        }
        catch
        {
            // IME control is best-effort.
        }
    }

    private void RestoreIme()
    {
        if (_imeWindowToRestore == IntPtr.Zero)
            return;

        try
        {
            ImeControl(_imeWindowToRestore,
                NativeMethods.IMC_SETOPENSTATUS, IntPtr.Zero);
        }
        catch
        {
            // Best-effort.
        }
        _imeWindowToRestore = IntPtr.Zero;
    }

}
