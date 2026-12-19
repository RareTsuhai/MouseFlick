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
    private static void RedrawCursor()
    {
        if (NativeMethods.GetCursorPos(out var point))
            NativeMethods.SetCursorPos(point.X, point.Y);
    }

    /// <summary>
    /// True when board gestures (right-click Enter, wheel caret,
    /// IME toggle) should apply: the user is in the app the board
    /// was launched for, or another text field. On the desktop,
    /// Explorer, tray, or other apps, clicks pass through untouched
    /// even while the board is open.
    /// </summary>
    private static bool IsPointOverWindow(
        System.Windows.Window window, int physicalX, int physicalY)
    {
        try
        {
            var topLeft = window.PointToScreen(new System.Windows.Point(0, 0));
            var bottomRight = window.PointToScreen(
                new System.Windows.Point(window.ActualWidth, window.ActualHeight));
            return physicalX >= topLeft.X && physicalX <= bottomRight.X &&
                   physicalY >= topLeft.Y && physicalY <= bottomRight.Y;
        }
        catch
        {
            return false;
        }
    }

    private void CloseBoard()
    {
        _closeHoldTimer.Stop();
        _deleteRepeatTimer.Stop();
        _rightHeld = false;
        _rightScrolled = false;
        _board.HideBoard();
        _compositionActive = false;
        _conversionStarted = false;
        _segmentModeEntered = false;

        ClearKanaHistory();
        // IME restore can block on the target app; keep it off
        // the UI/hook path so closing never freezes input.
        Task.Run(() =>
        {
            RestoreIme();
        });
    }

    private bool IsBoardInputContext(MouseHookEventArgs e)
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground != IntPtr.Zero && foreground == _targetWindow)
            return true;

        return TextInputDetector.HasCaretOrEditFocusFast();
    }

    private static string ButtonName(MouseButtonKind button) => button switch
    {
        MouseButtonKind.Left => "左クリック",
        MouseButtonKind.Right => "右クリック",
        MouseButtonKind.Middle => "ホイール押し（中クリック）",
        _ => button.ToString(),
    };

    private bool CursorMovedTooFar()
    {
        if (!NativeMethods.GetCursorPos(out var point))
            return false;

        return Math.Abs(point.X - _candidateX) > 12
            || Math.Abs(point.Y - _candidateY) > 12;
    }

    // ---- board input ----

    private void OnKeyChosen(KeyDef key, FlickDirection direction)
    {
        switch (key.Action)
        {
            case KeyAction.SwitchKana:
                // Tap: kana board. Left flick: あいう/アイウ toggle.
                if (_board.Mode != BoardMode.Kana)
                    _board.SetMode(BoardMode.Kana);
                if (IsModeFlick(direction))
                    _board.ToggleKatakana();
                break;
            case KeyAction.SwitchAlphabet:
                // Tap: alphabet board. Left flick: ABC/abc toggle.
                if (_board.Mode != BoardMode.Alphabet)
                    _board.SetMode(BoardMode.Alphabet);
                if (IsModeFlick(direction))
                    _board.ToggleCase();
                break;
            case KeyAction.SwitchSymbols:
                // Tap: symbol board. Left flick: ☆123/Fキー toggle.
                if (_board.Mode != BoardMode.Symbols)
                    _board.SetMode(BoardMode.Symbols);
                if (IsModeFlick(direction))
                    _board.ToggleFunctionKeys();
                break;
            case KeyAction.Function:
                if (key.Values.TryGetValue(FlickDirection.Center, out var f) &&
                    int.TryParse(f.AsSpan(1), out var number))
                    InputSender.SendFunctionKey(number);
                ClearKanaHistory();
                break;
            case KeyAction.ToggleCase:
                ToggleCase();
                break;
            case KeyAction.Backspace:
                switch (direction)
                {
                    case FlickDirection.Down:
                        CloseBoard();
                        break;
                    case FlickDirection.Up:
                        ShowSettings();
                        break;
                    case FlickDirection.Left:
                        InputSender.SendDeleteToLineStart();
                        ClearKanaHistory();
                        break;
                    case FlickDirection.Right:
                        InputSender.SendDelete();
                        break;
                    default:
                        InputSender.SendBackspace();
                        PopKana();
                        break;
                }
                break;
            case KeyAction.Space:
                switch (direction)
                {
                    case FlickDirection.Left:
                        InputSender.SendTab();
                        break;
                    case FlickDirection.Up:
                        InputSender.SendCtrlKey('C');
                        break;
                    case FlickDirection.Down:
                        InputSender.SendCtrlKey('V');
                        ClearKanaHistory();
                        break;
                    case FlickDirection.Right:
                        InputSender.SendCtrlKey('Z');
                        ClearKanaHistory();
                        break;
                    default:
                        // Blank key: space, and the IME conversion key.
                        // With always-halfwidth, a plain space (no
                        // composition to convert) stays halfwidth.
                        if (_settings.AlphabetAlwaysHalfwidth &&
                            !_compositionActive)
                            InputSender.SendTextDirect(" ");
                        else
                            InputSender.SendSpace();
                        _conversionStarted = true;
                        _segmentModeEntered = false;
                        ClearKanaHistory();
                        RedrawCursor();
                        break;
                }
                break;
            case KeyAction.Enter:
                if (direction == FlickDirection.Right)
                    InputSender.SendShiftEnter();
                else if (direction == FlickDirection.Left)
                    InputSender.SendCtrlEnter();
                else
                    InputSender.SendEnter();
                _compositionActive = false;
                _conversionStarted = false;
                _segmentModeEntered = false;
                ClearKanaHistory();
                RedrawCursor();
                break;
            case KeyAction.DakutenCycle:
                CycleLastKana();
                break;
            case KeyAction.Kana:
                InputKana(key.ValueFor(direction), direction);
                break;
            case KeyAction.Text:
                InputText(key.ValueFor(direction), direction);
                break;
        }
    }

    private void InputKana(string? value, FlickDirection direction)
    {
        if (value is null)
            return;

        if (_board.Katakana)
        {
            InputSender.SendTextDirect(KanaConvert.ToKatakana(value));
            PushKana(KanaRomaji.TryGetRomaji(value, out _) ? value : null);
        }
        else if (KanaRomaji.TryGetRomaji(value, out var romaji))
        {
            InputSender.SendRomaji(romaji);
            PushKana(value);
        }
        else
        {
            // Brackets, long-vowel mark, etc.
            InputSender.SendText(value);
            PushKana(null);
        }

        _compositionActive = true;
        _conversionStarted = false;
        _segmentModeEntered = false;
    }

    private void InputText(string? value, FlickDirection direction)
    {
        if (value is null)
            return;

        if (_board.Mode == BoardMode.Alphabet && !_board.UpperCase &&
            value.Length == 1 && char.IsLetter(value[0]))
        {
            value = value.ToLowerInvariant();
        }

        if (_settings.AlphabetAlwaysHalfwidth &&
            _board.Mode is BoardMode.Alphabet or BoardMode.Symbols)
            InputSender.SendTextDirect(value);
        else
            InputSender.SendText(value);
        // Remember single letters so a/A can flip their case,
        // like on the phone.
        PushKana(value.Length == 1 && char.IsLetter(value[0])
            ? value : null);
    }

    private bool IsModeFlick(FlickDirection direction)
        => direction == (_settings.ModeFlickRight
            ? FlickDirection.Right
            : FlickDirection.Left);

    private void ToggleCase()
    {
        // a/A only flips the previous character; board case is
        // switched with the ABC/abc key on the left.
        if (LastKana is { Length: 1 } last && char.IsLetter(last[0]))
        {
            var flipped = char.IsLower(last[0])
                ? char.ToUpperInvariant(last[0])
                : char.ToLowerInvariant(last[0]);
            InputSender.SendBackspace();
            if (_settings.AlphabetAlwaysHalfwidth)
                InputSender.SendTextDirect(flipped.ToString());
            else
                InputSender.SendText(flipped.ToString());
            _kanaHistory[^1] = flipped.ToString();
            _board.FlashCaseLabel(flipped);
        }
    }

    private void CycleLastKana()
    {
        if (LastKana is null ||
            !DakutenCycle.TryGetNext(LastKana, out var next) ||
            !KanaRomaji.TryGetRomaji(next, out var romaji))
        {
            return;
        }

        // Replace the kana still being composed in the IME.
        InputSender.SendBackspace();
        if (_board.Katakana)
            InputSender.SendTextDirect(KanaConvert.ToKatakana(next));
        else
            InputSender.SendRomaji(romaji);
        _kanaHistory[^1] = next;
    }

}
