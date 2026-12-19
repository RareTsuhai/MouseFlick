using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using MouseFlick.Core;

namespace MouseFlick;

/// <summary>
/// The flick board itself. It never takes keyboard focus
/// (WS_EX_NOACTIVATE), so keystrokes keep going to the app underneath.
/// The window is larger than the board by a transparent margin so the
/// flick cross can overflow the board edge like on the phone.
/// </summary>
public sealed partial class BoardWindow : Window
{
    // Margin fits one flick-cross cell past the edge keys,
    // plus a few px so the cell edge is not flush with the window.
    private double BoardMarginX => _settings.BoardWidth / 5 + 10;
    private double BoardMarginY => _settings.BoardHeight / 4 + 10;

    private readonly Grid _boardGrid = new();
    private readonly Canvas _overlay = new();
    private readonly Border _rootBorder;

    private AppSettings _settings;
    private BoardTheme _theme;
    private BoardMode _mode = BoardMode.Kana;

    private KeyDef? _pressedKey;
    private Border? _pressedBorder;
    private Point _pressPoint;
    private FlickDirection _currentDirection = FlickDirection.Center;
    private readonly Dictionary<FlickDirection, Border> _crossCells = new();
    private bool _crossShown;

    private readonly DispatcherTimer _repeatTimer = new();

    // Re-assert topmost so the IME candidate list, which is also
    // topmost and appears after the board, stays behind the pad.
    private readonly DispatcherTimer _topmostTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(150),
    };
    private bool _repeatFired;
    private Point _lastMovePoint;

    private bool _resizingBoard;
    private bool _resizeLeft, _resizeRight, _resizeTop, _resizeBottom;
    private Point _resizeStartCursor;
    private double _resizeStartWidth, _resizeStartHeight;
    private double _resizeStartLeft, _resizeStartTop;

    private bool _draggingBoard;
    private Point _dragStartCursor;
    private Point _dragStartWindow;

    public bool UpperCase { get; private set; }
    public bool Katakana { get; private set; }
    public bool FunctionKeys { get; private set; }

    private string? _caseFlash;
    private readonly DispatcherTimer _caseFlashTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(500),
    };

    /// <summary>Pause topmost re-assertion (settings is open).</summary>
    public bool TopmostSuppressed { get; set; }

    public event Action<KeyDef, FlickDirection>? KeyChosen;

    /// <summary>Key pressed (or delete repeating): play the tap sound.</summary>
    public event Action<KeyDef, bool>? KeyPressed;

    /// <summary>Edge-drag resize finished; persist the new size.</summary>
    public event Action<double, double>? BoardResized;

    /// <summary>Edge-drag resize in progress, for live sync.</summary>
    public event Action<double, double>? BoardResizing;

    public BoardWindow(AppSettings settings)
    {
        _settings = settings;
        _theme = Themes.Resolve(settings.ThemeName);

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        // Fully transparent margin is click-through. The margin
        // exists only so the flick cross can extend past the board;
        // making it hit-testable would block clicks in a 96px band
        // around the board. Key presses are captured and finished
        // by the global hook, so click-through is safe.
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Title = "MouseFlick";
        Cursor = System.Windows.Input.Cursors.Arrow;

        _rootBorder = new Border
        {
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(8),
            Margin = new Thickness(96),
            Child = _boardGrid,
        };

        var root = new Grid();
        root.Children.Add(_rootBorder);
        root.Children.Add(_overlay);
        Content = root;
        PreviewMouseLeftButtonDown += OnBoardPreviewMouseDown;
        PreviewMouseMove += OnBoardPreviewMouseMove;
        PreviewMouseLeftButtonUp += OnBoardPreviewMouseUp;

        _repeatTimer.Tick += OnRepeatTimerTick;
        _caseFlashTimer.Tick += (_, _) =>
        {
            _caseFlashTimer.Stop();
            _caseFlash = null;
            Rebuild();
        };
        _topmostTimer.Tick += (_, _) =>
        {
            if (!TopmostSuppressed)
                BringToFront();
        };

        SourceInitialized += (_, _) =>
        {
            ApplyNoActivateStyle();
            var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            source?.AddHook(WndProc);
        };
        ApplySettings(settings);
    }

    public BoardMode Mode => _mode;

    public void ApplySettings(AppSettings settings)
    {
        _settings = settings;
        _theme = Themes.Resolve(settings.ThemeName);
        _rootBorder.Margin = new Thickness(
            BoardMarginX, BoardMarginY, BoardMarginX, BoardMarginY);
        Width = settings.BoardWidth + BoardMarginX * 2;
        Height = settings.BoardHeight + BoardMarginY * 2;
        _rootBorder.Background = _theme.BackgroundBrush;
        _rootBorder.BorderBrush = _theme.BorderBrush;
        _rootBorder.BorderThickness = new Thickness(1);
        Rebuild();
    }

    public void SetMode(BoardMode mode)
    {
        _mode = mode;
        Rebuild();
    }

    public void ToggleCase()
    {
        UpperCase = !UpperCase;
        Rebuild();
    }

    public void ToggleFunctionKeys()
    {
        FunctionKeys = !FunctionKeys;
        Rebuild();
    }

    public void ToggleKatakana()
    {
        Katakana = !Katakana;
        Rebuild();
    }

    /// <summary>Briefly show A/a on the a/A key after a flip.</summary>
    public void FlashCaseLabel(char c)
    {
        _caseFlash = c.ToString();
        Rebuild();
        _caseFlashTimer.Stop();
        _caseFlashTimer.Start();
    }

    /// <summary>
    /// Shows the board next to the cursor (physical pixels), offset so it
    /// never covers the cursor or the text caret. Prefers above the
    /// cursor: typed text grows downward from the caret and the IME
    /// candidate list opens below it, so the space above is free.
    /// Near a screen edge it clamps instead of flipping, keeping the
    /// transparent flick margin inside the screen.
    /// </summary>
    public void ShowAt(int physicalX, int physicalY, bool above = true)
    {
        SetHitAreaExpanded(false);
        var scale = DpiScale();
        var cursorX = physicalX / scale;
        var cursorY = physicalY / scale;
        var work = SystemParameters.WorkArea;
        const double gap = 18;
        const double gapAbove = 42; // a little higher above the caret

        // No flipping to the other side of the cursor: clamp so the
        // transparent flick margin stays inside the screen, i.e. the
        // board stops one margin away from the edge.
        // The left side only needs the full margin when mode keys flick
        // left; with right flick, 10px from the edge is enough.
        var leftGap = _settings.ModeFlickRight ? 10 : BoardMarginX;
        var boardLeft = Math.Clamp(cursorX + gap,
            work.Left + leftGap,
            work.Right - BoardMarginX - _settings.BoardWidth);
        var boardTop = Math.Clamp(
            above ? cursorY - gapAbove - _settings.BoardHeight
                  : cursorY + gap,
            work.Top + BoardMarginY,
            work.Bottom - BoardMarginY - _settings.BoardHeight);

        Left = Math.Clamp(boardLeft - BoardMarginX,
            work.Left - BoardMarginX, work.Right - Width + BoardMarginX);
        Top = Math.Clamp(boardTop - BoardMarginY,
            work.Top - BoardMarginY, work.Bottom - Height + BoardMarginY);

        if (!IsVisible)
            Show();

        ApplyNoActivateStyle();
        BringToFront();
        _topmostTimer.Start();
    }

    private void BringToFront()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
            NativeMethods.SetWindowPos(handle, NativeMethods.HWND_TOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE |
                NativeMethods.SWP_NOACTIVATE);
    }

    /// <summary>Cancel an in-progress key press without inputting.</summary>
    public void CancelPressedKey()
    {
        SetHitAreaExpanded(false);
        _repeatTimer.Stop();
        ClearCross();
        _currentDirection = FlickDirection.Center;
        _repeatFired = false;

        // Release the mouse capture too. Leaving it on the old key
        // makes the next press land on that key again, so the next
        // character becomes a flick from the previous position.
        if (_pressedBorder is not null)
        {
            if (_pressedKey is not null)
                _pressedBorder.Background = KeyBackground(_pressedKey);
            _pressedBorder.ReleaseMouseCapture();
        }

        _pressedKey = null;
        _pressedBorder = null;
    }

    /// <summary>Show once offscreen and hide, paying first-show
    /// layout/render costs at startup instead of first launch.</summary>
    public void WarmUp()
    {
        if (IsVisible)
            return;
        Left = -10000;
        Top = -10000;
        Show();
        UpdateLayout();
        HideBoard();
    }

    public void HideBoard()
    {
        _topmostTimer.Stop();
        SetHitAreaExpanded(false);
        _repeatTimer.Stop();
        ClearCross();
        _currentDirection = FlickDirection.Center;
        _repeatFired = false;
        if (_pressedBorder is not null)
            _pressedBorder.ReleaseMouseCapture();
        Mouse.Capture(null);
        _pressedKey = null;
        _pressedBorder = null;
        Hide();
    }

    /// <summary>Board top edge in physical pixels.</summary>
    public double BoardTopPhysical => (Top + BoardMarginY) * DpiScale();

    /// <summary>True when a physical-pixel point is on the board (not the margin).</summary>
    public bool IsPointOnBoard(int physicalX, int physicalY)
    {
        if (!IsVisible)
            return false;

        var scale = DpiScale();
        var boardLeft = (Left + BoardMarginX) * scale;
        var boardTop = (Top + BoardMarginY) * scale;
        var boardRight = boardLeft + _settings.BoardWidth * scale;
        var boardBottom = boardTop + _settings.BoardHeight * scale;

        return physicalX >= boardLeft && physicalX <= boardRight
            && physicalY >= boardTop && physicalY <= boardBottom;
    }

    private double DpiScale()
    {
        try
        {
            return VisualTreeHelper.GetDpi(this).DpiScaleX;
        }
        catch
        {
            return 1.0;
        }
    }


    /// <summary>
    /// Clicking the board must never activate it; keyboard focus has to
    /// stay in the text field underneath or typed keys go nowhere.
    /// </summary>
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam,
        ref bool handled)
    {
        const int WM_MOUSEACTIVATE = 0x0021;
        const int MA_NOACTIVATE = 3;
        if (msg == WM_MOUSEACTIVATE)
        {
            handled = true;
            return (IntPtr)MA_NOACTIVATE;
        }
        return IntPtr.Zero;
    }

    private void ApplyNoActivateStyle()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
            return;

        var style = NativeMethods.GetWindowLong(handle, NativeMethods.GWL_EXSTYLE);
        style |= NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW;
        NativeMethods.SetWindowLong(handle, NativeMethods.GWL_EXSTYLE, style);
    }

}
