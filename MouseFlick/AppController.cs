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
/// Split across partial files: Mouse (hook handling), Launch,
/// Ime, Input (key actions). Heavy work (showing the board, IME
/// control) is deferred out of the low-level hook callback, which
/// must return quickly or it blocks mouse input system-wide.
/// </summary>
public sealed partial class AppController : IDisposable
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
    // Cached text-focus state for wheel handling. The fast Win32
    // caret check reports a caret in browsers even on plain pages,
    // so wheel decisions use this UIA-backed cache, refreshed
    // asynchronously off the hook thread.
    private volatile bool _textFocusCached;
    private long _textFocusCheckedAt;
    private int _textFocusRefreshInFlight;
    private long _lastClickAt;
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

        // Warm up first-show costs (layout, render, fonts) offscreen
        // at startup so the first real launch does not pay them.
        _board.Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Background,
            () => _board.WarmUp());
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
