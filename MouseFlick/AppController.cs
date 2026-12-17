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
/// Owns the tray icon, the global mouse hook and the board.
/// Launch gesture (default): hold the right button for the configured
/// seconds while a text field is focused; the board appears at the cursor
/// and the right-click menu is suppressed. A normal right-click is
/// replayed untouched when the button is released early.
/// </summary>
public sealed class AppController : IDisposable
{
    private enum CandidateState
    {
        None,
        Pending,
        Launched,
        Passthrough,
    }

    private AppSettings _settings;
    private readonly BoardWindow _board;
    private readonly MouseHook _hook = new();
    private readonly KeyboardHook _keyboardHook = new();
    private readonly ClickSound _sound = new();
    private readonly WinForms.NotifyIcon _trayIcon;
    private readonly DispatcherTimer _holdTimer;

    private CandidateState _state = CandidateState.None;
    private MouseButtonKind _candidateButton;
    private int _candidateX;
    private int _candidateY;
    private int _candidateId;
    private bool _holdElapsed;
    private bool? _textInputResult;

    private DateTime _lastRightDownAt = DateTime.MinValue;
    private int _lastRightDownX;
    private int _lastRightDownY;

    // History of kana typed through the board, so deleting one
    // character re-exposes the previous kana for dakuten cycling
    // (たた -> delete -> だ). Null entries are non-kana input.
    private readonly List<string?> _kanaHistory = new();

    private string? LastKana =>
        _kanaHistory.Count > 0 ? _kanaHistory[^1] : null;

    private void PushKana(string? kana) => _kanaHistory.Add(kana);

    private void PopKana()
    {
        if (_kanaHistory.Count > 0)
            _kanaHistory.RemoveAt(_kanaHistory.Count - 1);
    }

    private void ClearKanaHistory() => _kanaHistory.Clear();

    // IME window we switched on at launch, to restore on close.
    private IntPtr _imeWindowToRestore;

    // The app window that was focused when the board launched.
    // IME control must target this, not whatever is foreground later
    // (which may be the board itself).
    private IntPtr _targetWindow;

    private SettingsWindow? _settingsWindow;
    private VersionWindow? _versionWindow;
    private DiagnosticsWindow? _diagnosticsWindow;
    private HelpWindow? _helpWindow;
    private long _lastDiagnosticsWheelTick;

    // Right button held while the board is open: wheel then scrolls
    // vertically (IME candidate list) instead of moving the caret.
    private bool _rightHeld;
    private bool _rightScrolled;
    private bool _rightInContext;
    private bool _leftHeld;
    private bool _suppressLeftUpAfterChord;
    private int _leftClickCount;
    private long _lastLeftDownTick;
    private int _lastLeftDownX;
    private int _lastLeftDownY;
    private bool _suppressLeftUpAfterQuadruple;
    private bool _suppressLeftUpAfterDeleteChord;
    private bool _suppressRightUpAfterClose;
    private bool _compositionActive;
    private bool _conversionStarted;
    private bool _rightWheelSpaceFired;

    // True once the wheel has entered segment-boundary cycling for
    // the current conversion (Left, then Ctrl+Right selects the
    // first segment; Ctrl+Left/Right then cycle between segments).
    private bool _segmentModeEntered;
    private readonly DispatcherTimer _closeHoldTimer = new();
    private readonly DispatcherTimer _deleteRepeatTimer = new();

    // Floating あ/A badge shown after an IME toggle.
    private ImeIndicatorWindow? _imeIndicator;
    private readonly DispatcherTimer _imeIndicatorTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(120),
    };
    private IntPtr _imeIndicatorWindow;

    // Wheel caret movement only clicks if the caret actually moved.
    private readonly DispatcherTimer _wheelSoundTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(60),
    };
    private (int X, int Y)? _wheelCaretBefore;

    private int _imeIndicatorX;
    private int _imeIndicatorY;

    public AppController(AppSettings settings)
    {
        _settings = settings;
        _sound.SetChoice(settings.SoundChoice);

        _board = new BoardWindow(settings);
        _board.KeyChosen += OnKeyChosen;
        _board.BoardResizing += (width, height) =>
        {
            _settings.BoardWidth = width;
            _settings.BoardHeight = height;
            _settingsWindow?.UpdateBoardSize(width, height);
        };
        _board.BoardResized += (width, height) =>
        {
            _settings.BoardWidth = width;
            _settings.BoardHeight = height;
            _settings.Save();
            _settingsWindow?.UpdateBoardSize(width, height);
        };
        _board.KeyPressed += (key, isRepeat) =>
        {
            // Tap sound on press, three tiers like a phone:
            // low = delete, mid = left column / space / enter,
            // high = character keys.
            _sound.Play(key.Action == KeyAction.Backspace
                ? ClickKind.Delete
                : key.Column == 0 || key.Action is KeyAction.Space or KeyAction.Enter
                    ? ClickKind.Function
                    : ClickKind.Input);
        };

        _wheelSoundTimer.Tick += (_, _) =>
        {
            _wheelSoundTimer.Stop();
            if (_wheelCaretBefore is { } before &&
                TryGetCaretPoint(_targetWindow, out var x, out var y) &&
                (x != before.X || y != before.Y))
            {
                _sound.Play(ClickKind.Input);
            }
            _wheelCaretBefore = null;
        };


        _imeIndicatorTimer.Tick += (_, _) =>
        {
            _imeIndicatorTimer.Stop();
            if (_imeIndicatorWindow == IntPtr.Zero)
                return;
            var isOpen = ImeControl(_imeIndicatorWindow,
                NativeMethods.IMC_GETOPENSTATUS, IntPtr.Zero);
            var theme = Themes.ByName(_settings.ThemeName) ?? Themes.All[0];
            _imeIndicator ??= new ImeIndicatorWindow();
            _imeIndicator.ShowAt(_imeIndicatorX, _imeIndicatorY,
                isOpen != IntPtr.Zero, theme);
        };

        _holdTimer = new DispatcherTimer();
        _holdTimer.Tick += OnHoldTimerTick;

        _closeHoldTimer.Tick += (_, _) =>
        {
            _closeHoldTimer.Stop();
            if (_board.IsVisible && _rightHeld &&
                _settings.CloseHotkey == CloseHotkeyKind.RightHold)
            {
                _suppressRightUpAfterClose = true;
                CloseBoard();
            }
        };

        _deleteRepeatTimer.Tick += (_, _) =>
        {
            if (!_board.IsVisible || !_rightHeld || !_leftHeld ||
                !_suppressLeftUpAfterDeleteChord)
            {
                _deleteRepeatTimer.Stop();
                return;
            }

            _deleteRepeatTimer.Interval = TimeSpan.FromMilliseconds(50);
            InputSender.SendBackspace();
            PopKana();
            _sound.Play(ClickKind.Delete);
            RedrawCursor();
        };

        _trayIcon = CreateTrayIcon();

        _hook.MouseEvent += OnMouseEvent;
        _hook.Install();
        _keyboardHook.KeyDown += OnPhysicalKeyDown;
        _keyboardHook.Install();
    }

    // ---- tray ----

    private WinForms.NotifyIcon CreateTrayIcon()
    {
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("設定", null, (_, _) => ShowSettings());
        menu.Items.Add("バージョン情報", null, (_, _) => ShowVersion());
        menu.Items.Add("入力テスト", null, (_, _) => ShowDiagnostics());
        menu.Items.Add("使い方", null, (_, _) => ShowHelp());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("終了", null, (_, _) => Shutdown());

        var icon = new WinForms.NotifyIcon
        {
            Text = "MouseFlick",
            Icon = LoadAppIcon(),
            ContextMenuStrip = menu,
            Visible = true,
        };
        icon.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left)
                ShowSettings();
        };
        return icon;
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (path is not null)
            {
                var icon = Icon.ExtractAssociatedIcon(path);
                if (icon is not null)
                    return icon;
            }
        }
        catch
        {
            // Fall back below.
        }

        return SystemIcons.Application;
    }

    private void ShowSettings()
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }

        var originalSettings = _settings;
        var boardWasVisible = _board.IsVisible;
        var previewSoundChoice = _settings.SoundChoice;

        _settingsWindow = new SettingsWindow(_settings)
        {
            // Above the board, which stays open for live preview.
            Topmost = true,
        };
        _settingsWindow.PreviewChanged += settings =>
        {
            _sound.SetChoice(settings.SoundChoice);
            if (settings.SoundChoice != previewSoundChoice)
            {
                previewSoundChoice = settings.SoundChoice;
                _sound.Play(ClickKind.Input);
            }
            // Live preview only when the board is already open;
            // showing it just for settings would cover the sliders
            // and swallow their wheel input.
            if (boardWasVisible)
                _board.ApplySettings(settings);
        };
        _settingsWindow.Saved += settings =>
        {
            // Save no longer closes the window; a later cancel
            // reverts to this saved state, not the original.
            originalSettings = settings;
            _settings = settings;
            _settings.Save();
            _sound.SetChoice(settings.SoundChoice);
            _board.ApplySettings(settings);
        };
        _board.TopmostSuppressed = true;
        _settingsWindow.Closed += (_, _) =>
        {
            _board.TopmostSuppressed = false;
            _settingsWindow = null;
            // Drop any unsaved preview; originalSettings tracks
            // the last saved state.
            _sound.SetChoice(originalSettings.SoundChoice);
            _board.ApplySettings(originalSettings);
            if (!boardWasVisible)
                _board.HideBoard();
        };
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void ShowVersion()
    {
        if (_versionWindow is not null)
        {
            _versionWindow.Activate();
            return;
        }

        _versionWindow = new VersionWindow();
        _versionWindow.Closed += (_, _) => _versionWindow = null;
        _versionWindow.Show();
        _versionWindow.Activate();
    }

    private void ShowDiagnostics()
    {
        // Only record while the diagnostics window is active; updating
        // its UI from inside the global hook on every event is heavy.
        if (_diagnosticsWindow is not null)
        {
            _diagnosticsWindow.Activate();
            return;
        }

        _diagnosticsWindow = new DiagnosticsWindow();
        _diagnosticsWindow.Closed += (_, _) => _diagnosticsWindow = null;
        _diagnosticsWindow.Show();
        _diagnosticsWindow.Activate();
    }

    private void ShowHelp()
    {
        if (_helpWindow is not null)
        {
            _helpWindow.Activate();
            return;
        }
        _helpWindow = new HelpWindow();
        _helpWindow.Closed += (_, _) => _helpWindow = null;
        _helpWindow.Show();
        _helpWindow.Activate();
    }

    private void Shutdown()
    {
        // Force-exit: the graceful path (closing windows, disposing
        // the hook) can deadlock and leave an unkillable process.
        // The tray icon is hidden first so it does not linger.
        try
        {
            _trayIcon.Visible = false;
            _hook.Dispose();
            _keyboardHook.Dispose();
        }
        catch
        {
            // Exit regardless.
        }
        Environment.Exit(0);
    }

    // ---- mouse hook / launch gesture ----

    /// <summary>
    /// Tracks compositions typed on the physical keyboard while the
    /// board is open, so the wheel converts them like board input.
    /// Only the two state flags are touched; nothing is recorded.
    /// </summary>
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
                // (caret/edit focus, or mid-composition). Merely being
                // the window the board was opened on is not enough:
                // that swallowed page scrolling in browsers.
                if (!_compositionActive && !_conversionStarted &&
                    !TextInputDetector.HasCaretOrEditFocusFast())
                    return; // normal scrolling outside text input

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
                        CloseBoard();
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
        _board.ShowAt(anchorX, anchorY, above);

        RedrawCursor();
        if (foreground != IntPtr.Zero)
        {
            NativeMethods.SetForegroundWindow(foreground);
            TurnImeOn(foreground);
        }
    }

    /// <summary>
    /// Screen position of the blinking text caret (its top-left),
    /// via the foreground thread's GUI info.
    /// </summary>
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

    public void Dispose()
    {
        _holdTimer.Stop();
        _hook.Dispose();
        _keyboardHook.Dispose();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _sound.Dispose();
        _board.Close();
    }
}
