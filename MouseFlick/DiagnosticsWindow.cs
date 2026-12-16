using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MouseFlick;

/// <summary>
/// Shows raw mouse events as the global hook sees them, to tell apart
/// "the mouse never sent it" from "MouseFlick mishandled it".
/// </summary>
public sealed class DiagnosticsWindow : Window
{
    private readonly TextBlock _lastEvent = new()
    {
        FontSize = 20,
        FontWeight = FontWeights.Bold,
        Margin = new Thickness(0, 0, 0, 8),
        Text = "マウスを操作してください",
    };

    private readonly CheckBox _backgroundCheck = new()
    {
        Content = "バックグラウンドでも受け付ける",
        VerticalAlignment = VerticalAlignment.Center,
    };

    public bool AcceptBackground => _backgroundCheck.IsChecked == true;

    private readonly ListBox _log = new()
    {
        FontFamily = new FontFamily("Consolas, Yu Gothic UI"),
        FontSize = 12,
    };

    public DiagnosticsWindow()
    {
        Title = "MouseFlick 入力テスト";
        Width = 460;
        Height = 440;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Yu Gothic UI, Segoe UI");

        var clearButton = new Button
        {
            Content = "クリア",
            Width = 96,
            Height = 30,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0),
        };
        clearButton.Click += (_, _) =>
        {
            _log.Items.Clear();
            _lastEvent.Text = "マウスを操作してください";
        };

        var description = new TextBlock
        {
            Text = "ホイールを押す／回す、右クリック長押しなどを試すと、" +
                   "MouseFlick が受け取ったイベントがここに出ます。" +
                   "何も出なければマウス側の問題です。",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
        };

        var panel = new Grid { Margin = new Thickness(18) };
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition());
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(_backgroundCheck, Dock.Left);
        DockPanel.SetDock(clearButton, Dock.Right);
        bottom.Children.Add(_backgroundCheck);
        bottom.Children.Add(clearButton);
        clearButton.Margin = new Thickness(0);

        Grid.SetRow(description, 0);
        Grid.SetRow(_lastEvent, 1);
        Grid.SetRow(_log, 2);
        Grid.SetRow(bottom, 3);
        panel.Children.Add(description);
        panel.Children.Add(_lastEvent);
        panel.Children.Add(_log);
        panel.Children.Add(bottom);
        Content = panel;
    }

    public void AddEvent(string description)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff}  {description}";
        _lastEvent.Text = description;
        _log.Items.Insert(0, line);
        while (_log.Items.Count > 100)
            _log.Items.RemoveAt(_log.Items.Count - 1);
    }
}
