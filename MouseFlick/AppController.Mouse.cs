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
    private void OnPhysicalKeyDown(int virtualKey)
    {
        if (_diagnosticsWindow is { } diagnostics &&
            (diagnostics.IsActive || diagnostics.AcceptBackground))
        {
            var description =
                $"物理キー VK=0x{virtualKey:X2} パッド表示={_board.IsVisible}";
            diagnostics.Dispatcher.BeginInvoke(() =>
            {
                if (diagnostics.IsActive || diagnostics.AcceptBackground)
                    diagnostics.AddEvent(description);
            });
        }

        if (!_board.IsVisible)
            return;

        switch (virtualKey)
        {
            case NativeMethods.VK_RETURN:
            case NativeMethods.VK_ESCAPE:
                _compositionActive = false;
                _conversionStarted = false;
                _segmentModeEntered = false;
                return;
            case NativeMethods.VK_SPACE:
                if (_compositionActive)
                    _conversionStarted = true;
                    _segmentModeEntered = false;
                return;
        }

        // Letters and punctuation start or extend a composition,
        // unless they are part of a Ctrl/Alt shortcut.
        var isTextKey =
            virtualKey is >= 'A' and <= 'Z' ||
            virtualKey is >= '0' and <= '9' ||
            virtualKey is >= 0xBA and <= 0xC0 ||
            virtualKey is >= 0xDB and <= 0xDE;
        if (!isTextKey)
            return;
        if ((NativeMethods.GetAsyncKeyState(
                NativeMethods.VK_CONTROL) & 0x8000) != 0 ||
            (NativeMethods.GetAsyncKeyState(0x12) & 0x8000) != 0)
            return;

        _compositionActive = true;
        _conversionStarted = false;
        _segmentModeEntered = false;
    }

    private void OnMouseEvent(object? sender, MouseHookEventArgs e)
    {
        // Diagnostics only while its window is active, dispatched
        // asynchronously and throttled for wheel rotation. Doing UI
        // work synchronously inside the global mouse hook blocks
        // mouse input system-wide and can hang the process.
        if (_diagnosticsWindow is { } diagnostics &&
            (diagnostics.IsActive || diagnostics.AcceptBackground))
        {
            var now = Environment.TickCount64;
            if (!e.IsWheel || now - _lastDiagnosticsWheelTick >= 50)
            {
                _lastDiagnosticsWheelTick = now;
                var description = e.IsWheel
                    ? $"ホイール回転 delta={e.WheelDelta} ({e.X}, {e.Y})"
                    : $"{ButtonName(e.Button)} {(e.IsDown ? "押した" : "離した")} ({e.X}, {e.Y})";
                diagnostics.Dispatcher.BeginInvoke(() =>
                {
                    if (diagnostics.IsActive || diagnostics.AcceptBackground)
                        diagnostics.AddEvent(description);
                });
            }
        }

        // The release of the launch gesture must be swallowed even
        // though the board is already visible, or the app underneath
        // shows its right-click menu.
        if (!e.IsDown && _state == CandidateState.Launched &&
            e.Button == _candidateButton)
        {
            _state = CandidateState.None;
            e.Handled = true;
            return;
        }

        // Closing hides the board before the button is released, so
        // the release suppression must run even when it is already
        // hidden, or the app underneath gets a stray right-click
        // release and shows its context menu (e.g. on the desktop).
        if (!e.IsDown && e.Button == MouseButtonKind.Right &&
            _suppressRightUpAfterClose)
        {
            _suppressRightUpAfterClose = false;
            e.Handled = true;
            return;
        }
        if (!e.IsDown && e.Button == MouseButtonKind.Left &&
            _suppressLeftUpAfterQuadruple)
        {
            _suppressLeftUpAfterQuadruple = false;
            e.Handled = true;
            return;
        }

        if (_board.IsVisible)
        {
            // A click may have just moved focus into (or out of) a
            // text field; refresh the cached focus state right away
            // so the next wheel tick does not use a stale value.
            if (!e.IsWheel)
            {
                _lastClickAt = Environment.TickCount64;
                RefreshTextFocusCache();
                // Focus often settles on button-up, after the down
                // check already ran; check again shortly after.
                System.Threading.Tasks.Task.Delay(50).ContinueWith(
                    _ => RefreshTextFocusCache());
            }

            // Wheel rotation moves the text caret: up = left, down = right.
            // While the right button is held, it scrolls vertically
            // instead, for walking the IME candidate list.
            if (e.IsWheel)
            {
                if (_settingsWindow is { IsVisible: true } settingsWindow &&
                    IsPointOverWindow(settingsWindow, e.X, e.Y))
                    return; // slider wheel adjustment

                // Wheel caret movement only over the board itself;
                // elsewhere (including the margin) the wheel
                // scrolls the app underneath as usual. Right-held
                // candidate scrolling works anywhere in context.
                if (!_rightHeld && _settings.WheelCaretBoardOnly &&
                    !_board.IsPointOnBoard(e.X, e.Y))
                    return;

                // Wheel is only taken while actually editing text
                // or mid-composition. The decision uses the cached
                // UIA-backed focus state: the fast Win32 caret check
                // reports a caret in browsers even on plain pages,
                // which swallowed page scrolling. Refresh the cache
                // in the background when it goes stale.
                if (Environment.TickCount64 - _textFocusCheckedAt > 200)
                    RefreshTextFocusCache();
                if (!_compositionActive && !_conversionStarted &&
                    !_textFocusCached)
                {
                    // Just clicked: focus may have moved into a text
                    // field but the cache has not caught up yet.
                    // Swallow the tick instead of scrolling the page
                    // for a moment, then resuming caret movement.
                    if (Environment.TickCount64 - _lastClickAt < 300 &&
                        _textFocusCheckedAt < _lastClickAt)
                    {
                        RefreshTextFocusCache();
                        e.Handled = true;
                    }
                    return; // normal scrolling outside text input
                }

                // First wheel tick during composition presses Space
                // (conversion); later ticks move between segments.
                if (!_rightHeld && !_leftHeld &&
                    _compositionActive && !_conversionStarted)
                {
                    InputSender.SendSpace();
                    _conversionStarted = true;
                    _segmentModeEntered = false;
                    _sound.Play(ClickKind.Function);
                    e.Handled = true;
                    return;
                }

                // Right + wheel: first tick presses Space, later
                // ticks are Up/Down for the candidate list.
                if (_rightHeld && _conversionStarted &&
                    !_rightWheelSpaceFired)
                {
                    _rightWheelSpaceFired = true;
                    InputSender.SendSpace();
                    _rightScrolled = true;
                    _sound.Play(ClickKind.Function);
                    e.Handled = true;
                    return;
                }

                // Segment selection during conversion. The plain
                // Left arrow is caret movement in this state, so
                // the first tick enters segment-boundary cycling:
                // Left moves the caret inside the composition, then
                // Ctrl+Right selects the first segment (next,
                // wrapping from the last) or Ctrl+Left selects the
                // second-to-last segment (previous). Later ticks
                // cycle with Ctrl+Left / Ctrl+Right, wrapping at
                // both ends.
                if (!_rightHeld && !_leftHeld && _conversionStarted)
                {
                    if (!_segmentModeEntered)
                    {
                        InputSender.SendLeft();
                        InputSender.SendCtrlArrow(
                            left: e.WheelDelta > 0);
                        _segmentModeEntered = true;
                    }
                    else
                    {
                        InputSender.SendCtrlArrow(
                            left: e.WheelDelta > 0);
                    }
                    ClearKanaHistory();
                    _sound.Play(ClickKind.Input);
                    e.Handled = true;
                    return;
                }

                if (!_rightHeld)
                {
                    _wheelCaretBefore =
                        TryGetCaretPoint(_targetWindow, out var bx, out var by)
                            ? (bx, by)
                            : null;
                }

                var steps = Math.Clamp(Math.Abs(e.WheelDelta) / 120, 1, 10);
                for (var i = 0; i < steps; i++)
                {
                    if (_rightHeld)
                    {
                        if (e.WheelDelta > 0)
                            InputSender.SendUp();
                        else
                            InputSender.SendDown();
                    }
                    else if (e.WheelDelta > 0)
                    {
                        InputSender.SendLeft();
                    }
                    else
                    {
                        InputSender.SendRight();
                    }
                }
                if (_rightHeld)
                {
                    _rightScrolled = true;
                    _sound.Play(ClickKind.Input);
                }
                else if (_wheelCaretBefore is not null)
                {
                    // Click only if the caret actually moved; at the
                    // start/end of the text it stays put and stays silent.
                    _wheelSoundTimer.Stop();
                    _wheelSoundTimer.Start();
                }
                ClearKanaHistory();
                e.Handled = true;
                return;
            }

            if (e.Button == MouseButtonKind.Left)
            {
                _leftHeld = e.IsDown;

                // A board key press ends wherever the button is
                // released, even over another app.
                if (!e.IsDown && _board.HasPressedKey)
                {
                    // Finishing can close the board and touch WPF;
                    // doing that inside the hook callback stalls
                    // all mouse input until it returns.
                    var x = e.X;
                    var y = e.Y;
                    System.Windows.Application.Current?.Dispatcher
                        .BeginInvoke(() => _board.FinishPressAtPhysical(x, y));
                    return; // release passes through
                }

                // Right held + left click deletes one character.
                if (e.IsDown && _rightHeld && _rightInContext)
                {
                    _rightScrolled = true; // suppress Enter on release
                    _suppressLeftUpAfterDeleteChord = true;
                    InputSender.SendBackspace();
                    PopKana();
                    _sound.Play(ClickKind.Delete);
                    RedrawCursor();

                    // Holding left repeats the delete.
                    _deleteRepeatTimer.Interval =
                        TimeSpan.FromMilliseconds(400);
                    _deleteRepeatTimer.Start();

                    e.Handled = true;
                    return;
                }

                if (!e.IsDown && _suppressLeftUpAfterDeleteChord)
                {
                    _deleteRepeatTimer.Stop();
                    _suppressLeftUpAfterDeleteChord = false;
                    e.Handled = true;
                    return;
                }

                // Four rapid left clicks outside the board close it.
                if (e.IsDown &&
                    _settings.CloseHotkey == CloseHotkeyKind.LeftQuadrupleClick &&
                    !_board.IsPointOnBoard(e.X, e.Y) &&
                    IsBoardInputContext(e))
                {
                    var now = Environment.TickCount64;
                    var chained = now - _lastLeftDownTick <= 400 &&
                                  Math.Abs(e.X - _lastLeftDownX) <= 12 &&
                                  Math.Abs(e.Y - _lastLeftDownY) <= 12;
                    _leftClickCount = chained ? _leftClickCount + 1 : 1;
                    _lastLeftDownTick = now;
                    _lastLeftDownX = e.X;
                    _lastLeftDownY = e.Y;

                    if (_leftClickCount >= 4)
                    {
                        _leftClickCount = 0;
                        _suppressLeftUpAfterQuadruple = true;
                        // CloseBoard does IME restore with timeouts;
                        // keep it out of the hook callback.
                        System.Windows.Application.Current?.Dispatcher
                            .BeginInvoke(() => CloseBoard());
                        e.Handled = true;
                        return;
                    }
                }

                if (!e.IsDown && _suppressLeftUpAfterQuadruple)
                {
                    _suppressLeftUpAfterQuadruple = false;
                    e.Handled = true;
                    return;
                }

                return; // pass through to the board / app underneath
            }

            // Pressing the wheel (middle click) toggles the IME,
            // like the 半角/全角 key.
            if (e.Button == MouseButtonKind.Middle)
            {
                if (!IsBoardInputContext(e))
                    return;

                if (e.IsDown)
                {
                    // IME control can block briefly; never do it
                    // inside the mouse hook callback.
                    var x = e.X;
                    var y = e.Y;
                    System.Windows.Application.Current?.Dispatcher
                        .BeginInvoke(() => ToggleIme(x, y));
                }
                e.Handled = true;
                return;
            }

            // While the board is open, right-click is Enter
            // (confirm / newline). It fires on release, so that
            // holding the button and turning the wheel can scroll
            // the candidate list without confirming first.
            if (e.Button == MouseButtonKind.Right)
            {
                if (e.IsDown)
                {
                    // Same gesture opens and closes: left held +
                    // right click closes the board.
                    if (_leftHeld &&
                        _settings.CloseHotkey == CloseHotkeyKind.LeftRightChord)
                    {
                        _suppressLeftUpAfterChord = true;
                        _suppressRightUpAfterClose = true;
                        System.Windows.Application.Current?.Dispatcher
                            .BeginInvoke(() =>
                            {
                                _board.CancelPressedKey();
                                CloseBoard();
                            });
                        e.Handled = true;
                        return;
                    }

                    _rightInContext = IsBoardInputContext(e);
                    if (!_rightInContext)
                        return; // context menu as usual

                    _rightHeld = true;
                    _rightScrolled = false;
                    _rightWheelSpaceFired = false;

                    // Right-hold launch also closes on right hold.
                    if (_settings.CloseHotkey == CloseHotkeyKind.RightHold)
                    {
                        _closeHoldTimer.Interval =
                            TimeSpan.FromSeconds(_settings.HoldSeconds);
                        _closeHoldTimer.Start();
                    }
                }
                else
                {
                    _closeHoldTimer.Stop();
                    if (_suppressRightUpAfterClose)
                    {
                        _suppressRightUpAfterClose = false;
                        e.Handled = true;
                        return;
                    }

                    if (!_rightInContext)
                        return;

                    if (_rightHeld && !_rightScrolled)
                    {
                        InputSender.SendEnter();
                        _compositionActive = false;
                        _conversionStarted = false;
                        _segmentModeEntered = false;
                        ClearKanaHistory();
                        _sound.Play(ClickKind.Function);
                        RedrawCursor();
                    }
                    _rightHeld = false;
                    _rightScrolled = false;
                }
                e.Handled = true;
                return;
            }

            // Clicks off the board pass through to the app underneath
            // and do not close the board. Closing is the delete key's
            // right flick.
            return;
        }

        switch (_settings.Hotkey)
        {
            case HotkeyKind.RightHold:
                HandleHold(e, MouseButtonKind.Right);
                break;
            case HotkeyKind.MiddleHold:
                HandleHold(e, MouseButtonKind.Middle);
                break;
            case HotkeyKind.RightDoubleClick:
                HandleRightDoubleClick(e);
                break;
            case HotkeyKind.CtrlRightClick:
                HandleCtrlRightClick(e);
                break;
            case HotkeyKind.LeftRightChord:
                HandleLeftRightChord(e);
                break;
            case HotkeyKind.LeftQuadrupleClick:
                HandleLeftQuadrupleClick(e);
                break;
        }
    }

    /// <summary>
    /// Sent keystrokes count as typing, so Windows hides the mouse
    /// pointer until it moves ("hide pointer while typing"). When
    /// the mouse is stationary, as with right-click Enter, the
    /// pointer vanishes; nudging it to its current position forces
    /// a redraw.
    /// </summary>
    private void HandleHold(MouseHookEventArgs e, MouseButtonKind button)
    {
        if (e.Button != button)
            return;

        if (e.IsDown)
        {
            BeginCandidate(button, e.X, e.Y);
            e.Handled = true; // swallow until we know hold vs. click
            return;
        }

        switch (_state)
        {
            case CandidateState.Pending:
                // Released before the hold time: it was a normal click.
                CancelCandidate();
                e.Handled = true;
                InputSender.ReplayMouseButton(button, down: true);
                InputSender.ReplayMouseButton(button, down: false);
                break;
            case CandidateState.Launched:
                _state = CandidateState.None;
                e.Handled = true; // suppress the context menu
                break;
            case CandidateState.Passthrough:
                _state = CandidateState.None;
                break; // let the release through
        }
    }

    private void HandleRightDoubleClick(MouseHookEventArgs e)
    {
        if (e.Button != MouseButtonKind.Right)
            return;

        if (!e.IsDown)
        {
            if (_state == CandidateState.Launched)
            {
                _state = CandidateState.None;
                e.Handled = true;
            }
            return;
        }

        var now = DateTime.UtcNow;
        var isDouble = (now - _lastRightDownAt).TotalMilliseconds <= 400
            && Math.Abs(e.X - _lastRightDownX) <= 8
            && Math.Abs(e.Y - _lastRightDownY) <= 8;

        _lastRightDownAt = now;
        _lastRightDownX = e.X;
        _lastRightDownY = e.Y;

        if (isDouble)
        {
            e.Handled = true;
            BeginCandidate(MouseButtonKind.Right, e.X, e.Y);
            _holdElapsed = true; // no hold needed for double-click
            TryLaunchOrReplay();
        }
    }

    private void HandleCtrlRightClick(MouseHookEventArgs e)
    {
        if (e.Button != MouseButtonKind.Right)
            return;

        if (!e.IsDown)
        {
            if (_state == CandidateState.Launched)
            {
                _state = CandidateState.None;
                e.Handled = true;
            }
            return;
        }

        var ctrlDown = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_CONTROL)
            & 0x8000) != 0;
        if (!ctrlDown)
            return;

        e.Handled = true;
        BeginCandidate(MouseButtonKind.Right, e.X, e.Y);
        _holdElapsed = true;
        TryLaunchOrReplay();
    }

    /// <summary>
    /// Launch by holding the left button and right-clicking. Almost
    /// no app uses this chord, so it avoids the right-click menu
    /// conflicts of the hold gesture. The left press itself passes
    /// through (it may move the caret), but its release is
    /// suppressed after a launch so it does not click through.
    /// </summary>
    private void HandleLeftRightChord(MouseHookEventArgs e)
    {
        if (e.Button == MouseButtonKind.Left)
        {
            _leftHeld = e.IsDown;
            if (!e.IsDown)
                _suppressLeftUpAfterChord = false;
            return;
        }

        if (e.Button != MouseButtonKind.Right)
            return;

        if (!e.IsDown)
        {
            if (_state == CandidateState.Launched)
            {
                _state = CandidateState.None;
                e.Handled = true;
            }
            return;
        }

        if (!_leftHeld)
            return; // plain right-click: context menu as usual

        e.Handled = true;
        _suppressLeftUpAfterChord = true;
        BeginCandidate(MouseButtonKind.Right, e.X, e.Y);
        _holdElapsed = true;
        TryLaunchOrReplay();
    }

    /// <summary>
    /// Launch on the fourth rapid left click. The first three clicks
    /// pass through normally; the fourth is swallowed and opens
    /// the board in a text field.
    /// </summary>
    private void HandleLeftQuadrupleClick(MouseHookEventArgs e)
    {
        if (e.Button != MouseButtonKind.Left)
            return;

        if (!e.IsDown)
        {
            if (_suppressLeftUpAfterQuadruple)
            {
                _suppressLeftUpAfterQuadruple = false;
                if (_state == CandidateState.Passthrough)
                {
                    // Press was replayed to the app; release goes too.
                    _state = CandidateState.None;
                    return;
                }
                _state = CandidateState.None;
                e.Handled = true;
            }
            return;
        }

        var now = Environment.TickCount64;
        var chained = now - _lastLeftDownTick <= 400 &&
                      Math.Abs(e.X - _lastLeftDownX) <= 12 &&
                      Math.Abs(e.Y - _lastLeftDownY) <= 12;
        _leftClickCount = chained ? _leftClickCount + 1 : 1;
        _lastLeftDownTick = now;
        _lastLeftDownX = e.X;
        _lastLeftDownY = e.Y;

        if (_leftClickCount < 4)
            return;

        _leftClickCount = 0;
        e.Handled = true;
        _suppressLeftUpAfterQuadruple = true;
        BeginCandidate(MouseButtonKind.Left, e.X, e.Y);
        _holdElapsed = true;
        TryLaunchOrReplay();
    }

    private void BeginCandidate(MouseButtonKind button, int x, int y)
    {
        _state = CandidateState.Pending;
        _candidateButton = button;
        _candidateX = x;
        _candidateY = y;
        _holdElapsed = false;
        // Launch anywhere, not only in text fields.
        _textInputResult = true;
        _candidateId++;

        if (_settings.Hotkey is HotkeyKind.RightHold or HotkeyKind.MiddleHold)
        {
            _holdTimer.Interval = TimeSpan.FromSeconds(_settings.HoldSeconds);
            _holdTimer.Start();
        }
    }

    private void CancelCandidate()
    {
        _holdTimer.Stop();
        _state = CandidateState.None;
        _candidateId++;
    }

    private void OnHoldTimerTick(object? sender, EventArgs e)
    {
        _holdTimer.Stop();
        if (_state != CandidateState.Pending)
            return;

        _holdElapsed = true;
        TryLaunchOrReplay();
    }

}
