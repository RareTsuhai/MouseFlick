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
    private void TryLaunchOrReplay()
    {
        if (_state != CandidateState.Pending || !_holdElapsed)
            return;

        if (_textInputResult is null)
            return; // still checking; the check will call back here

        if (CursorMovedTooFar())
        {
            // The user is right-dragging: give the swallowed
            // press back to the app.
            _state = CandidateState.Passthrough;
            InputSender.ReplayMouseButton(_candidateButton, down: true);
            return;
        }

        _state = CandidateState.Launched;
        ClearKanaHistory();
        _compositionActive = false;
        _conversionStarted = false;
        RefreshTextFocusCache();
        // Keep the board as it was when last closed.

        // Showing the board must not steal keyboard focus from the
        // text field, or the typed keys would go nowhere.
        var foreground = NativeMethods.GetForegroundWindow();
        _targetWindow = foreground;

        // Anchor the board per the position setting. Above the text
        // caret is the default: text grows downward from the caret
        // and the candidate list opens below it. When the caret
        // position cannot be obtained, fall back to the mouse cursor.
        var anchorX = _candidateX;
        var anchorY = _candidateY;
        var above = _settings.BoardPosition != BoardPositionKind.BelowMouseCursor;
        if (_settings.BoardPosition == BoardPositionKind.AboveTextCaret &&
            TryGetCaretPoint(foreground, out var caretX, out var caretY))
        {
            anchorX = caretX;
            anchorY = caretY;
        }
        // Defer the actual show (first-time layout/render, IME calls
        // with timeouts) out of the low-level mouse hook callback.
        // Running it synchronously in the hook blocks mouse input
        // system-wide until it returns, which froze everything on a
        // cold first launch.
        _board.Dispatcher.BeginInvoke(() =>
        {
            _board.ShowAt(anchorX, anchorY, above);
            RedrawCursor();
            if (foreground != IntPtr.Zero)
            {
                NativeMethods.SetForegroundWindow(foreground);
                TurnImeOn(foreground);
            }
        });
    }

    /// <summary>
    /// Screen position of the blinking text caret (its top-left),
    /// via the foreground thread's GUI info.
    /// </summary>
}
