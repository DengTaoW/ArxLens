using System.ComponentModel;
using System.Drawing;


using System.Windows;
using Forms = System.Windows.Forms;

namespace ArxLens.Services;

internal sealed class TrayService : IDisposable
{
    private readonly Window window;
    private readonly Forms.NotifyIcon tray = new();
    private readonly Forms.ContextMenuStrip menu = new() { ShowImageMargin = false };
    private readonly Icon icon = CreateIcon();
    private WindowState lastState = WindowState.Normal;
    private bool disposed;

    public TrayService(Window window, Action exit)
    {
        this.window = window;
        try
        {
            menu.Items.Add("显示界面", null, (_, _) => Restore());
            menu.Items.Add("退出", null, (_, _) =>
            {
                // Let the native menu finish processing its click before disposing it.
                window.Dispatcher.InvokeAsync(() => { Dispose(); exit(); });
            });
            tray.Text = "ArxLens";
            tray.Icon = icon;
            tray.ContextMenuStrip = menu;
            tray.MouseDoubleClick += (_, e) =>
            {
                if (e.Button == Forms.MouseButtons.Left) Restore();
            };
            tray.Visible = true;
            window.StateChanged += TrackState;
            window.Closing += HideOnClose;
        }
        catch { Dispose(); throw; }
    }

    private void TrackState(object? sender, EventArgs e)
    {
        if (window.WindowState != WindowState.Minimized) lastState = window.WindowState;
    }

    private void HideOnClose(object? sender, CancelEventArgs e)
    {
        if (disposed || window.Dispatcher.HasShutdownStarted) return;
        e.Cancel = true;
        window.Hide();
    }

    internal void Restore()
    {
        if (disposed) return;
        if (!window.IsVisible) window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = lastState;
        var target = window.OwnedWindows.OfType<Window>().FirstOrDefault(w => w.IsVisible) ?? window;
        target.Activate();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        window.Closing -= HideOnClose;
        window.StateChanged -= TrackState;
        tray.Visible = false;
        tray.Dispose();
        menu.Dispose();
        icon.Dispose();
    }

    private static Icon CreateIcon()
    {
        using var stream = typeof(TrayService).Assembly.GetManifestResourceStream("ArxLens.ico")
            ?? throw new InvalidOperationException("找不到托盘图标。");
        using var source = new Icon(stream, Forms.SystemInformation.SmallIconSize);
        return (Icon)source.Clone();
    }
}
