using System.Windows;
using ArxLens.Services;

namespace ArxLens;

public partial class App : Application
{
    private TrayService? tray;

    protected override void OnStartup(StartupEventArgs e)
    {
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
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (!e.Cancel) tray?.Dispose();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        base.OnExit(e);
    }
}
