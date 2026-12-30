using System.Windows;
using Microsoft.Win32;

namespace RubbishCleaner.App;

/// <summary>为 MessageBox 与文件对话框解析可用的主窗口 Owner。</summary>
internal static class DialogOwner
{
    public static Window? Resolve()
    {
        var app = Application.Current;
        if (app is null)
        {
            return null;
        }

        if (IsUsable(app.MainWindow))
        {
            return app.MainWindow;
        }

        foreach (Window window in app.Windows)
        {
            if (IsUsable(window))
            {
                return window;
            }
        }

        return null;
    }

    public static MessageBoxResult ShowMessageBox(
        string message,
        string title,
        MessageBoxButton buttons,
        MessageBoxImage icon,
        MessageBoxResult defaultResult = MessageBoxResult.None)
    {
        var owner = Resolve();
        return owner is null
            ? MessageBox.Show(message, title, buttons, icon, defaultResult)
            : MessageBox.Show(owner, message, title, buttons, icon, defaultResult);
    }

    public static bool? ShowDialog(CommonDialog dialog)
    {
        var owner = Resolve();
        return owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
    }

    private static bool IsUsable(Window? window)
        => window is { IsVisible: true, IsLoaded: true }
           && window.Dispatcher is { HasShutdownStarted: false, HasShutdownFinished: false };
}
