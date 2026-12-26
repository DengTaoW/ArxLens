using System.Windows;
using ArxLens.Services;

namespace ArxLens;

public partial class App : Application
{
    private TrayService? tray;
    private EventWaitHandle? activation;
    private RegisteredWaitHandle? listener;

    protected override void OnStartup(StartupEventArgs e)
    {
        // The event retains a launch request during window initialization.
        bool first;
        try
        {
            activation = new EventWaitHandle(false, EventResetMode.AutoReset,
                @"Global\ArxLens.Activate.7815AF6E", out first);
        }
        catch (UnauthorizedAccessException)
        {
            MessageBox.Show("另一个用户正在运行 ArxLens。", "ArxLens");
            Shutdown();
            return;
        }

        if (!first)
        {
            activation.Set();
            Shutdown();
            return;
        }

        base.OnStartup(e);
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        try
        {
            tray = new TrayService(window, Shutdown);
        }
        catch (Exception ex)
        {
            MessageBox.Show(window, $"无法启用系统托盘，关闭窗口将退出程序。\n{ex.Message}", "ArxLens");
        }

        listener = ThreadPool.RegisterWaitForSingleObject(activation, (_, _) =>
            Dispatcher.InvokeAsync(() =>
            {
                if (tray != null) tray.Restore();
                else
                {
                    window.Show();
                    if (window.WindowState == WindowState.Minimized)
                        window.WindowState = WindowState.Normal;
                    window.Activate();
                }
            }), null, Timeout.Infinite, false);
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (!e.Cancel) tray?.Dispose();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        listener?.Unregister(null);
        activation?.Dispose();
        base.OnExit(e);
    }
}
