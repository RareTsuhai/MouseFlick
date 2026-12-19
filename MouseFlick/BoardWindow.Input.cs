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

public sealed partial class BoardWindow
{
    private (bool Left, bool Right, bool Top, bool Bottom) EdgeAt(Point point)
    {
        if (!_settings.EdgeResizeEnabled)
            return (false, false, false, false);
        const double grip = 10;
        var left = BoardMarginX;
        var top = BoardMarginY;
        var right = left + _settings.BoardWidth;
        var bottom = top + _settings.BoardHeight;
        var inX = point.X >= left - grip && point.X <= right + grip;
        var inY = point.Y >= top - grip && point.Y <= bottom + grip;
        return (
            inY && Math.Abs(point.X - left) <= grip,
            inY && Math.Abs(point.X - right) <= grip,
            inX && Math.Abs(point.Y - top) <= grip,
            inX && Math.Abs(point.Y - bottom) <= grip);
    }

    private void OnBoardPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        var edge = EdgeAt(e.GetPosition(this));
        if (!edge.Left && !edge.Right && !edge.Top && !edge.Bottom)
            return;
        _resizingBoard = true;
        _resizeLeft = edge.Left;
        _resizeRight = edge.Right;
        _resizeTop = edge.Top;
        _resizeBottom = edge.Bottom;
        _resizeStartCursor = PointToScreen(e.GetPosition(this));
        _resizeStartWidth = _settings.BoardWidth;
        _resizeStartHeight = _settings.BoardHeight;
        _resizeStartLeft = Left;
        _resizeStartTop = Top;
        CaptureMouse();
        e.Handled = true;
    }

    private void OnBoardPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_resizingBoard)
        {
            var edge = EdgeAt(e.GetPosition(this));
            Cursor = (edge.Left || edge.Right) && (edge.Top || edge.Bottom)
                ? (edge.Left == edge.Top
                    ? Cursors.SizeNWSE : Cursors.SizeNESW)
                : edge.Left || edge.Right ? Cursors.SizeWE
                : edge.Top || edge.Bottom ? Cursors.SizeNS
                : Cursors.Arrow;
            return;
        }

        var cursor = PointToScreen(e.GetPosition(this));
        var scale = DpiScale();
        var dx = (cursor.X - _resizeStartCursor.X) / scale;
        var dy = (cursor.Y - _resizeStartCursor.Y) / scale;

        var width = _resizeStartWidth;
        var height = _resizeStartHeight;
        if (_resizeRight) width += dx;
        if (_resizeLeft) width -= dx;
        if (_resizeBottom) height += dy;
        if (_resizeTop) height -= dy;
        width = Math.Clamp(Math.Round(width / 5) * 5, 230, 770);
        height = Math.Clamp(Math.Round(height / 5) * 5, 150, 500);
        if (width == _settings.BoardWidth &&
            height == _settings.BoardHeight)
            return;

        if (_resizeLeft)
            Left = _resizeStartLeft + (_resizeStartWidth - width)
                + (_resizeStartWidth / 5 - width / 5);
        if (_resizeTop)
            Top = _resizeStartTop + (_resizeStartHeight - height)
                + (_resizeStartHeight / 4 - height / 4);
        _settings.BoardWidth = width;
        _settings.BoardHeight = height;
        ApplySettings(_settings);
        BoardResizing?.Invoke(width, height);
        e.Handled = true;
    }

    private void OnBoardPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_resizingBoard)
            return;
        _resizingBoard = false;
        ReleaseMouseCapture();
        BoardResized?.Invoke(_settings.BoardWidth, _settings.BoardHeight);
        e.Handled = true;
    }

    private void OnKeyMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border border || border.Tag is not KeyDef key)
            return;

        if (key.Action == KeyAction.DragHandle)
        {
            _draggingBoard = true;
            _dragStartCursor = PointToScreen(e.GetPosition(this));
            _dragStartWindow = new Point(Left, Top);
            border.CaptureMouse();
            e.Handled = true;
            return;
        }

        // A stale cross from a previous inward flick (mode key
        // flicked right, Enter flicked left) must not survive
        // into the next press.
        ClearCross();
        KeyPressed?.Invoke(key, false);
        SetHitAreaExpanded(true);
        _pressedKey = key;
        _pressedBorder = border;
        _pressPoint = e.GetPosition(this);
        _lastMovePoint = _pressPoint;
        _currentDirection = FlickDirection.Center;
        border.Background = _theme.KeyPressedBrush;
        border.CaptureMouse();

        if (key.Action == KeyAction.Backspace)
        {
            // Do not delete yet: a left flick means "delete to the
            // start of the line" and must not be preceded by a plain
            // backspace. A tap deletes on release; holding starts
            // the repeat after the initial delay.
            _repeatFired = false;
            _repeatTimer.Interval = TimeSpan.FromMilliseconds(400);
            _repeatTimer.Start();
        }

        // Edge-flick keys (mode keys, Enter) show no cross on
        // press (a tap stays quiet); it appears once the pointer
        // crosses the pad's edge.
        if (key.HasFlick && !IsEdgeFlick(key))
            ShowCross(key, border);

        e.Handled = true;
    }

    private void OnKeyMouseMove(object sender, MouseEventArgs e)
    {
        if (_draggingBoard)
        {
            var cursor = PointToScreen(e.GetPosition(this));
            var scale = DpiScale();
            Left = _dragStartWindow.X + (cursor.X - _dragStartCursor.X) / scale;
            Top = _dragStartWindow.Y + (cursor.Y - _dragStartCursor.Y) / scale;
            return;
        }

        if (_pressedKey is null)
            return;

        var point = e.GetPosition(this);
        var direction = ResolveFlick(point);

        if (IsModeSwitch(_pressedKey))
        {
            // Flick counts only past the boundary: pad's left
            // edge (left flick) or between column 0 and 1
            // (right flick), per settings.
            if (_settings.ModeFlickRight)
            {
                direction = point.X > BoardMarginX + _settings.BoardWidth / 5
                    ? FlickDirection.Right
                    : FlickDirection.Center;
            }
            else
            {
                direction = point.X < BoardMarginX
                    ? FlickDirection.Left
                    : FlickDirection.Center;
            }
            if (direction != FlickDirection.Center && !_crossShown &&
                _pressedBorder is not null)
                ShowCross(_pressedKey, _pressedBorder);
        }
        else if (_pressedKey.Action == KeyAction.Enter)
        {
            direction = ResolveEnterFlick(point);
            if (direction != FlickDirection.Center && !_crossShown &&
                _pressedBorder is not null)
                ShowCross(_pressedKey, _pressedBorder);
        }

        // Inward flicks release over another key inside the pad,
        // and that release can be missed (the 1917 mode-key bug,
        // same for Enter flicked left): if the button is already
        // up while a press is still active, finish it here so
        // the cross cannot stay on screen.
        if (e.LeftButton == MouseButtonState.Released &&
            _pressedBorder is not null)
        {
            FinishPress(_pressedBorder, direction);
            return;
        }

        // Holding the delete key at center repeats backspace;
        // holding it flicked right repeats DEL. Any other
        // direction cancels the repeat.
        if (_pressedKey.Action == KeyAction.Backspace)
        {
            // The hold delay counts from when the pointer stops,
            // not from the press: moving toward a flick (e.g. up
            // for settings) must not start deleting on the way.
            var moved = Math.Abs(point.X - _lastMovePoint.X) > 3 ||
                        Math.Abs(point.Y - _lastMovePoint.Y) > 3;
            if (moved)
            {
                _lastMovePoint = point;
                if (!_repeatFired &&
                    direction is FlickDirection.Center or FlickDirection.Right)
                {
                    _repeatTimer.Stop();
                    _repeatTimer.Interval = TimeSpan.FromMilliseconds(400);
                    _repeatTimer.Start();
                }
            }

            if (direction is FlickDirection.Center or FlickDirection.Right)
            {
                if (!_repeatTimer.IsEnabled)
                {
                    _repeatFired = false;
                    _repeatTimer.Interval = TimeSpan.FromMilliseconds(400);
                    _repeatTimer.Start();
                }
            }
            else
            {
                _repeatTimer.Stop();
            }
        }

        if (direction != _currentDirection)
        {
            // Restart the hold delay when switching between center
            // (backspace) and right (DEL); otherwise the delay
            // already spent at center makes DEL repeat start
            // almost immediately after flicking right.
            if (_pressedKey.Action == KeyAction.Backspace &&
                _currentDirection is FlickDirection.Center or FlickDirection.Right &&
                direction is FlickDirection.Center or FlickDirection.Right)
            {
                _repeatFired = false;
                _repeatTimer.Stop();
                _repeatTimer.Interval = TimeSpan.FromMilliseconds(400);
                _repeatTimer.Start();
            }
            _currentDirection = direction;
            HighlightCross(direction);
        }
    }

    public bool HasPressedKey => _pressedKey is not null;

    // Flick distance is a percentage of one key, so it scales
    // with the board size.
    private FlickDirection ResolveFlick(Point point)
    {
        var percent = _settings.FlickDistance / 100;
        return FlickDirectionResolver.Resolve(
            point.X - _pressPoint.X, point.Y - _pressPoint.Y,
            _settings.BoardWidth / 5 * percent,
            _settings.BoardHeight / 4 * percent);
    }

    /// <summary>
    /// Expands the hit area to the whole window (including the
    /// 96px margin) only while a flick is in progress, so the
    /// release cannot land on the app below. Normally the margin
    /// is click-through and does not block nearby UI.
    /// </summary>
    private void SetHitAreaExpanded(bool expanded)
    {
        Background = expanded
            ? new SolidColorBrush(Color.FromArgb(1, 0, 0, 0))
            : Brushes.Transparent;
    }

    /// <summary>
    /// Finishes a key press from the global mouse hook. The board
    /// is a no-activate window and can miss the mouse-up when the
    /// flick ends over another app; without this the flick cross
    /// stays on screen and the release lands on the app below,
    /// dragging whatever is under the cursor.
    /// </summary>
    public void FinishPressAtPhysical(int physicalX, int physicalY)
    {
        if (_pressedKey is null || _pressedBorder is null)
            return;

        var point = PointFromScreen(new Point(physicalX, physicalY));
        var direction = ResolveFlick(point);
        if (IsModeSwitch(_pressedKey))
        {
            direction = _settings.ModeFlickRight
                ? (point.X > BoardMarginX + _settings.BoardWidth / 5
                    ? FlickDirection.Right
                    : FlickDirection.Center)
                : (point.X < BoardMarginX
                    ? FlickDirection.Left
                    : FlickDirection.Center);
        }
        else if (_pressedKey.Action == KeyAction.Enter)
        {
            direction = ResolveEnterFlick(point);
        }
        FinishPress(_pressedBorder, direction);
    }

    private void FinishPress(Border border, FlickDirection direction)
    {
        SetHitAreaExpanded(false);
        if (_pressedKey is null)
        {
            border.ReleaseMouseCapture();
            return;
        }

        var key = _pressedKey;

        _repeatTimer.Stop();
        ClearCross();
        _currentDirection = FlickDirection.Center;
        border.Background = KeyBackground(key);
        border.ReleaseMouseCapture();
        Mouse.Capture(null);
        _pressedKey = null;
        _pressedBorder = null;

        if (key.Action == KeyAction.Backspace)
        {
            var fired = _repeatFired;
            _repeatFired = false;
            if (direction == FlickDirection.Center)
            {
                if (!fired)
                    KeyChosen?.Invoke(key, FlickDirection.Center);
            }
            else if (!(direction == FlickDirection.Right && fired))
            {
                // Right flick already repeated DEL while held;
                // releasing must not add one more.
                KeyChosen?.Invoke(key, direction);
            }
            ClearCross();
            return;
        }

        if (key.ValueFor(direction) is null && !IsModeSwitch(key))
            direction = FlickDirection.Center;

        KeyChosen?.Invoke(key, direction);
        // KeyChosen can rebuild the board (mode keys) or send
        // keys that stir up mouse events; clear again so no
        // cross outlives the release, as in the 1917 fix.
        ClearCross();
    }

    private void OnKeyMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border border)
            return;

        if (_draggingBoard)
        {
            _draggingBoard = false;
            border.ReleaseMouseCapture();
            e.Handled = true;
            return;
        }

        FinishPress(border, _currentDirection);
        e.Handled = true;
    }

    private void OnRepeatTimerTick(object? sender, EventArgs e)
    {
        if (_pressedKey is null || _pressedKey.Action != KeyAction.Backspace ||
            _currentDirection is not (FlickDirection.Center or FlickDirection.Right))
        {
            _repeatTimer.Stop();
            return;
        }

        // First tick ends the initial delay and deletes once;
        // then repeat quickly while held at center (backspace)
        // or flicked right (DEL).
        _repeatFired = true;
        _repeatTimer.Interval = TimeSpan.FromMilliseconds(50);
        KeyPressed?.Invoke(_pressedKey, true);
        KeyChosen?.Invoke(_pressedKey, _currentDirection);
    }

    private static bool IsModeSwitch(KeyDef key)
        => key.Action is KeyAction.SwitchKana or KeyAction.SwitchAlphabet
            or KeyAction.SwitchSymbols;

    // Keys whose flick counts only once the pointer crosses the
    // pad's edge: mode keys (left edge, or the column 0/1
    // boundary when set to right) and Enter (right edge).
    private static bool IsEdgeFlick(KeyDef key)
        => IsModeSwitch(key) || key.Action == KeyAction.Enter;

    private void ShowCross(KeyDef key, Border keyBorder)
    {
        ClearCross();
        _crossShown = true;

        var cellWidth = _settings.BoardWidth / 5;
        var cellHeight = _settings.BoardHeight / 4;
        // A key spanning two rows (Enter) gets flick cells as tall
        // as the key itself, so their top and bottom line up.
        var flickCellHeight = cellHeight * key.RowSpan;
        var origin = keyBorder.TranslatePoint(new Point(0, 0), this);
        var centerX = origin.X + keyBorder.ActualWidth / 2;
        var centerY = origin.Y + keyBorder.ActualHeight / 2;

        foreach (var (direction, value) in key.Values)
        {
            var (offsetX, offsetY) = direction switch
            {
                FlickDirection.Left => (-cellWidth, 0.0),
                FlickDirection.Right => (cellWidth, 0.0),
                FlickDirection.Up => (0.0, -cellHeight),
                FlickDirection.Down => (0.0, cellHeight),
                _ => (0.0, 0.0),
            };

            var cellDirection = direction;
            if (IsModeSwitch(key) && _settings.ModeFlickRight &&
                direction == FlickDirection.Left)
            {
                cellDirection = FlickDirection.Right;
                offsetX = cellWidth;
            }
            var crossText = CrossLabel(key, cellDirection, value);
            var crossFontSize = Math.Clamp(_settings.BoardHeight / 11, 18, 38);
            // Multi-character labels (全削除, 閉じる, 設定, 空白)
            // at 20px at the default height; longer or English
            // labels (貼り付け, DEL, TAB, Undo) at 18px.
            if (crossText.Length >= 4 ||
                (crossText.Length >= 2 &&
                 crossText.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z')))
                crossFontSize *= 0.66;
            else if (crossText.Length >= 2)
                crossFontSize *= 0.74;

            var cell = new Border
            {
                Width = cellWidth,
                Height = flickCellHeight,
                CornerRadius = new CornerRadius(10),
                Background = _theme.KeyPressedBrush,
                Opacity = 0.96,
                Child = crossText == "⌫"
                    ? CreateDeleteIcon(_settings.BoardHeight / 9 * 0.8 * 0.95 * 0.9 * 0.8,
                        widthRatio: 1.75)
                    : key.Action == KeyAction.Enter &&
                      direction != FlickDirection.Center
                    ? CreateEnterModifierLabel(
                        direction == FlickDirection.Left ? "Ctrl" : "Shift")
                    : new TextBlock
                    {
                    Text = crossText,
                    Foreground = _theme.TextBrush,
                    FontFamily = new FontFamily("Yu Gothic UI, Segoe UI"),
                    FontSize = crossFontSize,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextAlignment = TextAlignment.Center,
                },
                IsHitTestVisible = false,
            };

            Canvas.SetLeft(cell, centerX + offsetX - cellWidth / 2);
            Canvas.SetTop(cell, centerY + offsetY - flickCellHeight / 2);
            _overlay.Children.Add(cell);
            _crossCells[cellDirection] = cell;
        }

        HighlightCross(FlickDirection.Center);
    }

    // Enter's special flicks are boundary flicks, like the mode
    // keys: right past the pad's right edge is Shift+Enter, left
    // past the Enter column's left edge is Ctrl+Enter. Releasing
    // inside the Enter column is a plain Enter.
    private FlickDirection ResolveEnterFlick(Point point)
        => point.X > BoardMarginX + _settings.BoardWidth
            ? FlickDirection.Right
            : point.X < BoardMarginX + _settings.BoardWidth / 5 * 4
            ? FlickDirection.Left
            : FlickDirection.Center;

    // Shift/Ctrl+Enter: the Enter arrow as-is with the modifier
    // written under it, using the tall two-row cell.
    private UIElement CreateEnterModifierLabel(string modifier)
    {
        var baseSize = Math.Clamp(_settings.BoardHeight / 11, 18, 38);
        var stack = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        stack.Children.Add(new TextBlock
        {
            Text = "⏎",
            Foreground = _theme.TextBrush,
            FontFamily = new FontFamily("Yu Gothic UI, Segoe UI"),
            // Same size as the center cell's ⏎, so the arrow does
            // not grow between Enter and Shift+Enter.
            FontSize = baseSize,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
        });
        stack.Children.Add(new TextBlock
        {
            Text = modifier,
            Foreground = _theme.TextBrush,
            FontFamily = new FontFamily("Yu Gothic UI, Segoe UI"),
            FontSize = baseSize * 0.66,
            Margin = new Thickness(0, -2 * _settings.BoardHeight / 300, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
        });
        return stack;
    }

    private string CrossLabel(KeyDef key, FlickDirection direction, string value)
    {
        // Mode keys: center shows current variant, left shows the other.
        if (key.Action == KeyAction.SwitchAlphabet)
            return direction != FlickDirection.Center
                ? (UpperCase ? "abc" : "ABC")
                : (UpperCase ? "ABC" : "abc");
        if (key.Action == KeyAction.SwitchKana)
            return direction != FlickDirection.Center
                ? (Katakana ? "あいう" : "アイウ")
                : (Katakana ? "アイウ" : "あいう");
        if (key.Action == KeyAction.SwitchSymbols)
            return direction != FlickDirection.Center
                ? (FunctionKeys ? "☆123" : "Fキー")
                : (FunctionKeys ? "Fキー" : "☆123");
        if (_mode == BoardMode.Alphabet && !UpperCase && value.Length == 1 &&
            char.IsLetter(value[0]))
        {
            return value.ToLowerInvariant();
        }
        if (_mode == BoardMode.Kana && Katakana)
            return KanaConvert.ToKatakana(value);

        return value;
    }

    private void HighlightCross(FlickDirection direction)
    {
        foreach (var (cellDirection, cell) in _crossCells)
        {
            var selected = cellDirection == direction;
            cell.Background = selected
                ? _theme.AccentBrush
                : _theme.KeyPressedBrush;
            // Selected cell text uses the accent text colour so it
            // stays readable on a light accent (e.g. ブラック).
            if (cell.Child is TextBlock text)
                text.Foreground = selected
                    ? _theme.AccentTextBrush
                    : _theme.TextBrush;
            else if (cell.Child is StackPanel stack)
            {
                foreach (var line in stack.Children.OfType<TextBlock>())
                    line.Foreground = selected
                        ? _theme.AccentTextBrush
                        : _theme.TextBrush;
            }
            else if (cell.Child is Canvas canvas)
            {
                foreach (var shape in canvas.Children.OfType<Shape>())
                    shape.Stroke = selected
                        ? _theme.AccentTextBrush
                        : _theme.TextBrush;
            }
        }
    }

    private void ClearCross()
    {
        _crossShown = false;
        _overlay.Children.Clear();
        _crossCells.Clear();
    }
}
