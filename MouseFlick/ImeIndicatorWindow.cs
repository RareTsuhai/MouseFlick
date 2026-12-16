using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace MouseFlick;

/// <summary>
/// Small floating badge ("あ" / "A") shown briefly when the IME is
/// toggled, so the current input mode is visible at a glance.
/// Never takes focus.
/// </summary>
public sealed class ImeIndicatorWindow : Window
{
    private readonly TextBlock _label = new()
    {
        FontSize = 30,
        FontWeight = FontWeights.Bold,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        TextAlignment = TextAlignment.Center,
    };

    private readonly Border _badge;
    private readonly DispatcherTimer _hideTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(500),
    };

    public ImeIndicatorWindow()
    {
        Width = 64;
        Height = 64;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowActivated = false;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = new FontFamily("Yu Gothic UI, Segoe UI");
        IsHitTestVisible = false;

        _badge = new Border
        {
            CornerRadius = new CornerRadius(14),
            Child = _label,
        };
        Content = _badge;

        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            Hide();
        };

        SourceInitialized += (_, _) => ApplyNoActivateStyle();
    }

    /// <summary>Shows the badge above the given physical-pixel point.</summary>
    public void ShowAt(int physicalX, int physicalY, bool imeOn, BoardTheme theme)
    {
        _label.Text = imeOn ? "あ" : "A";
        _label.Foreground = theme.TextBrush;
        _badge.Background = theme.BackgroundBrush;
        _badge.BorderBrush = theme.AccentBrush;
        _badge.BorderThickness = new Thickness(2);

        var scale = 1.0;
        try
        {
            scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        }
        catch
        {
            // Fall back to 100% scaling.
        }

        Left = physicalX / scale - Width / 2;
        Top = physicalY / scale - Height - 16;

        if (!IsVisible)
            Show();
        ApplyNoActivateStyle();

        _hideTimer.Stop();
        _hideTimer.Start();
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
