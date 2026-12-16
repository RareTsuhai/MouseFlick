using System;
using System.Threading;
using System.Windows;

namespace MouseFlick;

public static class Program
{
    [STAThread]
    public static void Main()
    {
        using var mutex = new Mutex(
            initiallyOwned: true,
            name: @"Local\MouseFlick.SingleInstance",
            createdNew: out var createdNew);

        if (!createdNew)
        {
            MessageBox.Show("MouseFlickは既に起動しています。",
                "MouseFlick", MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        // Keep IME components out of this process entirely; input is
        // sent to other apps, never typed into MouseFlick itself.
        NativeMethods.ImmDisableIME(-1);

        var app = new Application
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown,
        };

        var settings = AppSettings.Load();
        using var controller = new AppController(settings);

        app.Run();
    }
}
