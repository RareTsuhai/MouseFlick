using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;

namespace MouseFlick;

public sealed class SettingsWindow : Window
{
    private readonly ComboBox _themeBox = new();
    private readonly ComboBox _soundBox = new();
    private readonly ComboBox _hotkeyBox = new();

    private static readonly HotkeyKind[] HotkeyOptions =
    {
        HotkeyKind.LeftRightChord,
        HotkeyKind.RightHold,
        HotkeyKind.LeftQuadrupleClick,
    };
    private readonly ComboBox _closeHotkeyBox = new();

    private static readonly CloseHotkeyKind[] CloseHotkeyOptions =
    {
        CloseHotkeyKind.LeftRightChord,
        CloseHotkeyKind.RightHold,
        CloseHotkeyKind.LeftQuadrupleClick,
        CloseHotkeyKind.None,
    };
    private readonly ComboBox _positionBox = new();
    private readonly Slider _holdSlider = new();
    private readonly TextBlock _holdValue = new();
    private readonly Slider _widthSlider = new();
    private readonly TextBlock _widthValue = new();
    private readonly Slider _heightSlider = new();
    private readonly TextBlock _heightValue = new();
    private readonly Slider _flickSlider = new();
    private readonly TextBlock _flickValue = new();
    private readonly CheckBox _aspectCheck = new();
    private bool _syncingSize;
    private double _aspectRatio;
    private readonly CheckBox _imeCheck = new();
    private readonly CheckBox _wheelBoardOnlyCheck = new();
    private readonly CheckBox _edgeResizeCheck = new();
    private readonly CheckBox _halfwidthCheck = new();
    private readonly RadioButton _modeFlickLeft = new();
    private readonly RadioButton _modeFlickRight = new();

    /// <summary>Raised with the edited settings when the user saves.</summary>
    public event Action<AppSettings>? Saved;

    /// <summary>Raised on every edit, for live board preview.</summary>
    public event Action<AppSettings>? PreviewChanged;

    public SettingsWindow(AppSettings current)
    {
        Title = "MouseFlick 設定";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new System.Windows.Media.FontFamily("Yu Gothic UI, Segoe UI");

        foreach (var theme in Themes.All)
            _themeBox.Items.Add(theme.Name);
        _themeBox.SelectedItem = current.ThemeName;

        _hotkeyBox.Items.Add("左クリック+右クリック");
        _hotkeyBox.Items.Add("右クリック長押し");
        _hotkeyBox.Items.Add("左クリック4連打");
        _hotkeyBox.SelectedIndex = Math.Max(0,
            Array.IndexOf(HotkeyOptions, current.Hotkey));

        _closeHotkeyBox.Items.Add("左クリック+右クリック");
        _closeHotkeyBox.Items.Add("右クリック長押し");
        _closeHotkeyBox.Items.Add("左クリック4連打");
        _closeHotkeyBox.Items.Add("なし");
        _closeHotkeyBox.SelectedIndex = Math.Max(0,
            Array.IndexOf(CloseHotkeyOptions, current.CloseHotkey));

        _positionBox.Items.Add("テキストカーソル（点滅）の上");
        _positionBox.Items.Add("マウスカーソルの上");
        _positionBox.Items.Add("マウスカーソルの下");
        _positionBox.SelectedIndex = (int)current.BoardPosition;

        ConfigureSlider(_holdSlider, 0.15, 1.0, current.HoldSeconds, 0.05);
        ConfigureSlider(_widthSlider, 230, 770, current.BoardWidth, 5);
        ConfigureSlider(_heightSlider, 150, 500, current.BoardHeight, 5);
        ConfigureSlider(_flickSlider, 10, 60, current.FlickDistance, 1);

        // Wheel over a slider moves it in fixed steps:
        // 0.05 seconds for the hold time, 5px for the board size.
        _holdSlider.PreviewMouseWheel += (_, e) => WheelStep(_holdSlider, e, 0.05);
        _widthSlider.PreviewMouseWheel += (_, e) => WheelStep(_widthSlider, e, 5);
        _heightSlider.PreviewMouseWheel += (_, e) => WheelStep(_heightSlider, e, 5);
        _flickSlider.PreviewMouseWheel += (_, e) => WheelStep(_flickSlider, e, 1);

        _aspectCheck.Content = "縦横比を維持";
        _aspectCheck.Margin = new Thickness(0, 8, 0, 0);
        _aspectCheck.Checked += (_, _) =>
            _aspectRatio = _widthSlider.Value / _heightSlider.Value;
        _aspectRatio = _widthSlider.Value / _heightSlider.Value;
        _aspectCheck.IsChecked = current.PreserveAspectRatio;

        foreach (var choice in ClickSound.Choices)
            _soundBox.Items.Add(choice);
        _soundBox.SelectedItem = current.SoundChoice;

        _imeCheck.Content = "起動時にIMEをオンにする（閉じたら戻す）";
        _imeCheck.IsChecked = current.ImeAutoOn;
        _imeCheck.Margin = new Thickness(0, 8, 0, 0);

        _wheelBoardOnlyCheck.Content = "ホイールのカーソル移動はパッドの上だけ";
        _wheelBoardOnlyCheck.IsChecked = current.WheelCaretBoardOnly;
        _wheelBoardOnlyCheck.Margin = new Thickness(0, 8, 0, 0);

        _edgeResizeCheck.Content = "パッドの端をつかんでサイズ変更";
        _edgeResizeCheck.IsChecked = current.EdgeResizeEnabled;
        _edgeResizeCheck.Margin = new Thickness(0, 8, 0, 0);

        _halfwidthCheck.Content = "英字・記号は常に半角";
        _halfwidthCheck.IsChecked = current.AlphabetAlwaysHalfwidth;
        _halfwidthCheck.Margin = new Thickness(0, 8, 0, 0);

        _modeFlickLeft.Content = "左";
        _modeFlickLeft.IsChecked = !current.ModeFlickRight;
        _modeFlickRight.Content = "右";
        _modeFlickRight.IsChecked = current.ModeFlickRight;
        _modeFlickRight.Margin = new Thickness(24, 0, 0, 0);

        _holdSlider.ValueChanged += (_, _) => OnEdited();
        _widthSlider.ValueChanged += (_, _) => OnSizeEdited(widthChanged: true);
        _heightSlider.ValueChanged += (_, _) => OnSizeEdited(widthChanged: false);
        _flickSlider.ValueChanged += (_, _) => OnEdited();
        _themeBox.SelectionChanged += (_, _) => OnEdited();
        _hotkeyBox.SelectionChanged += (_, _) => OnEdited();
        _closeHotkeyBox.SelectionChanged += (_, _) => OnEdited();
        _positionBox.SelectionChanged += (_, _) => OnEdited();
        _soundBox.SelectionChanged += (_, _) => OnEdited();
        _imeCheck.Checked += (_, _) => OnEdited();
        _imeCheck.Unchecked += (_, _) => OnEdited();
        _wheelBoardOnlyCheck.Checked += (_, _) => OnEdited();
        _wheelBoardOnlyCheck.Unchecked += (_, _) => OnEdited();
        _edgeResizeCheck.Checked += (_, _) => OnEdited();
        _edgeResizeCheck.Unchecked += (_, _) => OnEdited();
        _halfwidthCheck.Checked += (_, _) => OnEdited();
        _halfwidthCheck.Unchecked += (_, _) => OnEdited();
        _modeFlickLeft.Checked += (_, _) => OnEdited();
        _modeFlickRight.Checked += (_, _) => OnEdited();
        UpdateLabels();

        var buttonStyle = MakeButtonStyle();
        var resetButton = new Button { Style = buttonStyle, Content = "デフォルトに戻す", Width = 110, Padding = new Thickness(4, 0, 4, 0), Height = 32 };
        resetButton.Click += (_, _) => ResetToDefaults();
        var saveButton = new Button { Style = buttonStyle, Content = "保存", Width = 56, Padding = new Thickness(4, 0, 4, 0), Height = 32, IsDefault = true };
        var cancelButton = new Button { Style = buttonStyle, Content = "キャンセル", Width = 76, Padding = new Thickness(4, 0, 4, 0), Height = 32, IsCancel = true };
        var closeButton = new Button { Style = buttonStyle, Content = "閉じる", Width = 56, Padding = new Thickness(4, 0, 4, 0), Height = 32 };
        saveButton.Click += (_, _) =>
        {
            // Saving keeps the window open for further tweaks.
            Saved?.Invoke(ReadSettings());
        };
        cancelButton.Click += (_, _) => Close();
        closeButton.Click += (_, _) => Close();

        var rightButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        rightButtons.Children.Add(cancelButton);
        rightButtons.Children.Add(new Border { Width = 8 });
        rightButtons.Children.Add(saveButton);
        rightButtons.Children.Add(new Border { Width = 8 });
        rightButtons.Children.Add(closeButton);

        var buttons = new DockPanel
        {
            Margin = new Thickness(0, 16, 0, 0),
            LastChildFill = false,
        };
        DockPanel.SetDock(resetButton, Dock.Left);
        DockPanel.SetDock(rightButtons, Dock.Right);
        buttons.Children.Add(resetButton);
        buttons.Children.Add(rightButtons);

        var panel = new StackPanel { Margin = new Thickness(20, 0, 20, 20) };

        // Dropdowns in two columns: three left, two right.
        StackPanel Dropdown(string label, ComboBox box)
        {
            var stack = new StackPanel();
            stack.Children.Add(Label(label));
            stack.Children.Add(box);
            return stack;
        }
        var dropdowns = new Grid();
        dropdowns.ColumnDefinitions.Add(new ColumnDefinition());
        dropdowns.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(16),
        });
        dropdowns.ColumnDefinitions.Add(new ColumnDefinition());
        var leftDropdowns = new StackPanel();
        leftDropdowns.Children.Add(Dropdown("テーマ", _themeBox));
        leftDropdowns.Children.Add(Dropdown("入力時の効果音", _soundBox));
        leftDropdowns.Children.Add(Dropdown("パッドの表示位置", _positionBox));
        var rightDropdowns = new StackPanel();
        rightDropdowns.Children.Add(Dropdown("起動方法", _hotkeyBox));
        rightDropdowns.Children.Add(Dropdown("閉じる方法", _closeHotkeyBox));
        Grid.SetColumn(rightDropdowns, 2);
        dropdowns.Children.Add(leftDropdowns);
        dropdowns.Children.Add(rightDropdowns);
        panel.Children.Add(dropdowns);
        panel.Children.Add(new Border { Height = 8 });
        panel.Children.Add(Label("起動までの秒数（長押し）"));
        panel.Children.Add(Row(_holdSlider, _holdValue));
        panel.Children.Add(Label("パッドの横幅"));
        panel.Children.Add(Row(_widthSlider, _widthValue));
        panel.Children.Add(Label("パッドの縦幅"));
        panel.Children.Add(Row(_heightSlider, _heightValue));
        panel.Children.Add(_aspectCheck);
        panel.Children.Add(Label("フリック距離"));
        panel.Children.Add(Row(_flickSlider, _flickValue));
        panel.Children.Add(new Border { Height = 14 });
        panel.Children.Add(_imeCheck);
        panel.Children.Add(_wheelBoardOnlyCheck);
        panel.Children.Add(_edgeResizeCheck);
        panel.Children.Add(_halfwidthCheck);
        var modeFlickLabel = Label("モードキー列のフリック");
        modeFlickLabel.Margin = new Thickness(0, 12, 0, 4);
        panel.Children.Add(modeFlickLabel);
        var modeFlickRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
        };
        modeFlickRow.Children.Add(_modeFlickLeft);
        modeFlickRow.Children.Add(_modeFlickRight);
        panel.Children.Add(modeFlickRow);
        panel.Children.Add(buttons);

        Content = panel;
    }

    /// <summary>Reflect an edge-drag resize in the sliders.</summary>
    public void UpdateBoardSize(double width, double height)
    {
        _syncingSize = true;
        _widthSlider.Value = width;
        _heightSlider.Value = height;
        _syncingSize = false;
        if (_aspectCheck.IsChecked == true)
            _aspectRatio = width / height;
        UpdateLabels();
    }

    private void OnEdited()
    {
        UpdateLabels();
        PreviewChanged?.Invoke(ReadSettings());
    }

    private void OnSizeEdited(bool widthChanged)
    {
        if (_aspectCheck.IsChecked == true && !_syncingSize && _aspectRatio > 0)
        {
            _syncingSize = true;
            try
            {
                // The other side is always derived from the fixed
                // ratio captured when the box was checked, never
                // from the rounded slider values, so moving the
                // sliders back and forth cannot accumulate drift.
                // Only the other side moves. Recalculating the side
                // the user is dragging from the rounded other side
                // eats each wheel step and the slider feels stuck.
                if (widthChanged)
                {
                    var height = Math.Round(_widthSlider.Value / _aspectRatio / 5) * 5;
                    if (height < _heightSlider.Minimum || height > _heightSlider.Maximum)
                    {
                        height = Math.Clamp(height,
                            _heightSlider.Minimum, _heightSlider.Maximum);
                        _widthSlider.Value = Math.Clamp(
                            Math.Round(height * _aspectRatio / 5) * 5,
                            _widthSlider.Minimum, _widthSlider.Maximum);
                    }
                    _heightSlider.Value = height;
                }
                else
                {
                    var width = Math.Round(_heightSlider.Value * _aspectRatio / 5) * 5;
                    if (width < _widthSlider.Minimum || width > _widthSlider.Maximum)
                    {
                        width = Math.Clamp(width,
                            _widthSlider.Minimum, _widthSlider.Maximum);
                        _heightSlider.Value = Math.Clamp(
                            Math.Round(width / _aspectRatio / 5) * 5,
                            _heightSlider.Minimum, _heightSlider.Maximum);
                    }
                    _widthSlider.Value = width;
                }
            }
            finally
            {
                _syncingSize = false;
            }
        }

        OnEdited();
    }

    private void ResetToDefaults()
    {
        var defaults = new AppSettings();
        _themeBox.SelectedItem = defaults.ThemeName;
        _hotkeyBox.SelectedIndex = Math.Max(0,
            Array.IndexOf(HotkeyOptions, defaults.Hotkey));
        _closeHotkeyBox.SelectedIndex = Math.Max(0,
            Array.IndexOf(CloseHotkeyOptions, defaults.CloseHotkey));
        _positionBox.SelectedIndex = (int)defaults.BoardPosition;
        _holdSlider.Value = defaults.HoldSeconds;
        _syncingSize = true;
        _widthSlider.Value = defaults.BoardWidth;
        _heightSlider.Value = defaults.BoardHeight;
        _syncingSize = false;
        _aspectCheck.IsChecked = defaults.PreserveAspectRatio;
        _aspectRatio = _widthSlider.Value / _heightSlider.Value;
        _flickSlider.Value = defaults.FlickDistance;
        _soundBox.SelectedItem = defaults.SoundChoice;
        _imeCheck.IsChecked = defaults.ImeAutoOn;
        _wheelBoardOnlyCheck.IsChecked = defaults.WheelCaretBoardOnly;
        _edgeResizeCheck.IsChecked = defaults.EdgeResizeEnabled;
        _halfwidthCheck.IsChecked = defaults.AlphabetAlwaysHalfwidth;
        _modeFlickLeft.IsChecked = !defaults.ModeFlickRight;
        _modeFlickRight.IsChecked = defaults.ModeFlickRight;
        OnEdited();
    }

    private static void WheelStep(Slider slider, MouseWheelEventArgs e, double step)
    {
        // Wheel down (toward you) moves the knob right / value up,
        // wheel up moves it left / value down.
        var direction = e.Delta > 0 ? -1 : 1;
        slider.Value = Math.Clamp(
            Math.Round((slider.Value + direction * step) / step) * step,
            slider.Minimum, slider.Maximum);
        e.Handled = true;
    }

    private AppSettings ReadSettings() => new()
    {
        ThemeName = _themeBox.SelectedItem as string ?? Themes.DefaultName,
        Hotkey = HotkeyOptions[Math.Clamp(_hotkeyBox.SelectedIndex, 0,
            HotkeyOptions.Length - 1)],
        CloseHotkey = CloseHotkeyOptions[Math.Clamp(_closeHotkeyBox.SelectedIndex, 0,
            CloseHotkeyOptions.Length - 1)],
        BoardPosition = (BoardPositionKind)Math.Max(0, _positionBox.SelectedIndex),
        HoldSeconds = Math.Round(_holdSlider.Value, 2),
        BoardWidth = Math.Round(_widthSlider.Value),
        BoardHeight = Math.Round(_heightSlider.Value),
        FlickDistance = Math.Round(_flickSlider.Value),
        SoundChoice = _soundBox.SelectedItem as string ?? ClickSound.Flick,
        ImeAutoOn = _imeCheck.IsChecked == true,
        WheelCaretBoardOnly = _wheelBoardOnlyCheck.IsChecked == true,
        PreserveAspectRatio = _aspectCheck.IsChecked == true,
        EdgeResizeEnabled = _edgeResizeCheck.IsChecked == true,
        AlphabetAlwaysHalfwidth = _halfwidthCheck.IsChecked == true,
        ModeFlickRight = _modeFlickRight.IsChecked == true,
    };

    private void UpdateLabels()
    {
        _holdValue.Text = $"{_holdSlider.Value:0.00} 秒";
        _widthValue.Text = $"{_widthSlider.Value:0} px";
        _heightValue.Text = $"{_heightSlider.Value:0} px";
        _flickValue.Text = $"{_flickSlider.Value:0} %";
    }

    private static void ConfigureSlider(Slider slider, double min, double max,
        double value, double tick)
    {
        slider.Minimum = min;
        slider.Maximum = max;
        slider.Value = Math.Clamp(value, min, max);
        slider.TickFrequency = tick;
        slider.IsSnapToTickEnabled = true;
        slider.Width = 310;
        slider.VerticalAlignment = VerticalAlignment.Center;
    }

    private static Style MakeButtonStyle()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty,
            new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0)));
        border.SetValue(Border.BorderBrushProperty,
            new SolidColorBrush(Color.FromRgb(0xAD, 0xAD, 0xAD)));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        border.Name = "border";
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(ContentPresenter.HorizontalAlignmentProperty,
            HorizontalAlignment.Center);
        content.SetValue(ContentPresenter.VerticalAlignmentProperty,
            VerticalAlignment.Center);
        border.AppendChild(content);

        var template = new ControlTemplate(typeof(Button))
        {
            VisualTree = border,
        };
        var hover = new Trigger
        {
            Property = UIElement.IsMouseOverProperty,
            Value = true,
        };
        hover.Setters.Add(new Setter(Border.BackgroundProperty,
            new SolidColorBrush(Color.FromRgb(0xE5, 0xF1, 0xFB)), "border"));
        hover.Setters.Add(new Setter(Border.BorderBrushProperty,
            new SolidColorBrush(Color.FromRgb(0x00, 0x78, 0xD7)), "border"));
        template.Triggers.Add(hover);
        var pressed = new Trigger
        {
            Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty,
            Value = true,
        };
        pressed.Setters.Add(new Setter(Border.BackgroundProperty,
            new SolidColorBrush(Color.FromRgb(0xCC, 0xE4, 0xF7)), "border"));
        pressed.Setters.Add(new Setter(Border.BorderBrushProperty,
            new SolidColorBrush(Color.FromRgb(0x00, 0x5A, 0x9E)), "border"));
        template.Triggers.Add(pressed);

        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        return style;
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 12, 0, 4),
    };

    private static StackPanel Row(Slider slider, TextBlock value)
    {
        value.Width = 60;
        value.VerticalAlignment = VerticalAlignment.Center;
        value.Margin = new Thickness(10, 0, 0, 0);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(slider);
        row.Children.Add(value);
        return row;
    }
}
