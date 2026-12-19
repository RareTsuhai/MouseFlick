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
    private void Rebuild()
    {
        ClearCross();
        _boardGrid.Children.Clear();
        _boardGrid.RowDefinitions.Clear();
        _boardGrid.ColumnDefinitions.Clear();

        for (var i = 0; i < 4; i++)
            _boardGrid.RowDefinitions.Add(new RowDefinition
            {
                Height = new GridLength(1, GridUnitType.Star),
                MinHeight = 0,
            });
        for (var i = 0; i < 5; i++)
            _boardGrid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(1, GridUnitType.Star),
                MinWidth = 0,
            });

        foreach (var key in _mode == BoardMode.Symbols && FunctionKeys
                     ? Boards.FunctionBoard()
                     : Boards.For(_mode))
            _boardGrid.Children.Add(CreateKeyBorder(key));
    }

    private Border CreateKeyBorder(KeyDef key)
    {
        var labelFontSize = Math.Clamp(_settings.BoardHeight / 12.5, 15, 34);
        var isLongLabel = key.Label.Length >= 3;

        var displayText = DisplayLabel(key);
        // Alphabet labels get ~1px letter spacing (hair space)
        // at their 16px size.
        if (_mode == BoardMode.Alphabet && key.Action == KeyAction.Text &&
            displayText.Length >= 2 &&
            displayText.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z'))
        {
            displayText = string.Join("\u200A", displayText.ToCharArray());
        }

        var label = new TextBlock
        {
            Text = displayText,
            Foreground = _theme.TextBrush,
            FontFamily = new FontFamily("Yu Gothic UI, Segoe UI"),
            // Alphabet labels (abc, wxyz, ...) at 16px at the
            // default board height (2/3 of the 24px base).
            // 空白 near the phone board's proportion against the
            // kana labels: 19px at the default board height.
            FontSize = key.Action == KeyAction.Function
                ? labelFontSize * 0.79
                : key.Label == "空白"
                ? labelFontSize * 0.79
                : isLongLabel
                    ? labelFontSize * (_mode == BoardMode.Alphabet &&
                                       key.Action == KeyAction.Text
                        ? 2.0 / 3.0
                        : 0.62)
                    : labelFontSize,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
        };

        UIElement content = key.Action == KeyAction.Backspace
            ? CreateDeleteIcon(_settings.BoardHeight / 12.5 * 0.95 * 0.9 * 0.8,
                widthRatio: 1.75)
            : label;
        if (key.SubLabel is not null)
        {
            var stack = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                // Line boxes leave more room above the digit than
                // below the symbols; shift up to balance.
                Margin = new Thickness(0, -3 * _settings.BoardHeight / 300, 0, 0),
            };
            stack.Children.Add(label);
            stack.Children.Add(new TextBlock
            {
                // Thin spaces between symbols, like the phone board.
                Text = string.Join("\u2009", key.SubLabel.ToCharArray()),
                Foreground = _theme.TextBrush,
                FontFamily = label.FontFamily,
                FontSize = labelFontSize * 0.542,
                Margin = new Thickness(0, -2 * _settings.BoardHeight / 300, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
            });
            content = stack;
        }

        var border = new Border
        {
            Margin = new Thickness(3),
            CornerRadius = new CornerRadius(10),
            Background = KeyBackground(key),
            Child = content,
            Tag = key,
            Cursor = Cursors.Hand,
        };

        Grid.SetRow(border, key.Row);
        Grid.SetColumn(border, key.Column);
        Grid.SetRowSpan(border, key.RowSpan);

        border.MouseLeftButtonDown += OnKeyMouseDown;
        border.MouseMove += OnKeyMouseMove;
        border.MouseLeftButtonUp += OnKeyMouseUp;
        return border;
    }

    // iPhone-style delete symbol: a left-pointing tag outline
    // with an x inside, drawn as shapes so it does not depend
    // on font glyph coverage.
    private UIElement CreateDeleteIcon(double height, double widthRatio = 1.35)
    {
        var width = height * widthRatio;
        var stroke = Math.Max(2, height / 13);
        var canvas = new Canvas
        {
            Width = width,
            Height = height,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var tag = new Polygon
        {
            Points = new PointCollection
            {
                new(0, height / 2),
                new(width * 0.28, 0),
                new(width, 0),
                new(width, height),
                new(width * 0.28, height),
            },
            Stroke = _theme.TextBrush,
            StrokeThickness = stroke,
            StrokeLineJoin = PenLineJoin.Round,
            Fill = Brushes.Transparent,
        };
        canvas.Children.Add(tag);

        var xCenter = width * 0.62;
        var xHalf = height * 0.21;
        foreach (var (x1, y1, x2, y2) in new[]
        {
            (xCenter - xHalf, height / 2 - xHalf, xCenter + xHalf, height / 2 + xHalf),
            (xCenter - xHalf, height / 2 + xHalf, xCenter + xHalf, height / 2 - xHalf),
        })
        {
            canvas.Children.Add(new Line
            {
                X1 = x1,
                Y1 = y1,
                X2 = x2,
                Y2 = y2,
                Stroke = _theme.TextBrush,
                StrokeThickness = stroke,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
            });
        }

        return canvas;
    }

    private string DisplayLabel(KeyDef key)
    {
        if (key.Action == KeyAction.ToggleCase && _caseFlash is not null)
            return _caseFlash;
        if (key.Action == KeyAction.SwitchAlphabet)
            return UpperCase ? "ABC" : "abc";
        if (key.Action == KeyAction.SwitchKana)
            return Katakana ? "アイウ" : "あいう";
        if (key.Action == KeyAction.SwitchSymbols)
            return FunctionKeys ? "Fキー" : "☆123";
        if (_mode == BoardMode.Alphabet && !UpperCase &&
            key.Action == KeyAction.Text && key.Label.All(char.IsLetter))
        {
            return key.Label.ToLowerInvariant();
        }
        if (_mode == BoardMode.Kana && Katakana &&
            key.Action == KeyAction.Kana)
        {
            return KanaConvert.ToKatakana(key.Label);
        }

        return key.Label;
    }

    private Brush KeyBackground(KeyDef key)
    {
        if (key.Action is KeyAction.SwitchKana or KeyAction.SwitchAlphabet
            or KeyAction.SwitchSymbols or KeyAction.DragHandle)
        {
            return key.IsModeKey ? _theme.ModeKeyActiveBrush : _theme.ModeKeyBrush;
        }

        return _theme.KeyBrush;
    }


}
