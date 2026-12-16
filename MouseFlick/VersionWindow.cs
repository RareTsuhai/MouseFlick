using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Documents;

namespace MouseFlick;

public sealed class VersionWindow : Window
{
    public const string Version = "1.0.0";
    public const string Credit = "Rare⚡︎Tsuhai";

    public VersionWindow()
    {
        Title = "MouseFlick バージョン情報";
        Width = 380;
        Height = 300;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Yu Gothic UI, Segoe UI");

        var closeButton = new Button
        {
            Content = "閉じる",
            Width = 96,
            Height = 32,
            IsDefault = true,
            IsCancel = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 18, 0, 0),
        };
        closeButton.Click += (_, _) => Close();

        var panel = new StackPanel
        {
            Margin = new Thickness(24),
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        panel.Children.Add(new TextBlock
        {
            Text = "MouseFlick",
            FontSize = 30,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        panel.Children.Add(new TextBlock
        {
            Text = $"バージョン {Version}",
            FontSize = 15,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0),
        });
        panel.Children.Add(new TextBlock
        {
            Text = "パソコンのマウスでフリック入力",
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 14, 0, 0),
        });
        var credit = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 10, 0, 0),
        };
        credit.Inlines.Add(new Run("© Rare"));
        // Yu Gothic renders the bolt hollow; Segoe UI Symbol fills it.
        credit.Inlines.Add(new Run("⚡︎")
        {
            FontFamily = new FontFamily("Segoe UI Symbol"),
        });
        credit.Inlines.Add(new Run("Tsuhai"));
        panel.Children.Add(credit);
        panel.Children.Add(closeButton);

        Content = panel;
    }
}
