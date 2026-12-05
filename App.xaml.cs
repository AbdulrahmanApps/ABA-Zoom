using System.IO;
using System.Windows;
using Forms = System.Windows.Forms;

namespace ABAZoom;

public partial class App : Application
{
    Mutex? single;
    EventWaitHandle? showSignal;
    Zoomer? zoomer;
    Forms.NotifyIcon? tray;
    MainWindow? window;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length == 3 && e.Args[0] == "--apply-update")
        {
            Shutdown(await Updates.ApplyAsync(e.Args[1], int.TryParse(e.Args[2], out var pid) ? pid : 0));
            return;
        }
        if (e.Args.Length == 2 && e.Args[0] == "--updatecheck") { Shutdown(await Updates.LiveTestAsync(Path.GetFullPath(e.Args[1]))); return; }
        AppDomain.CurrentDomain.UnhandledException += (_, args) => CrashLog.Write(args.ExceptionObject as Exception);
        Forms.Application.SetUnhandledExceptionMode(Forms.UnhandledExceptionMode.CatchException);
        Forms.Application.ThreadException += (_, args) => CrashLog.Write(args.Exception);
        Native.MagInitialize();
        if (e.Args.Length == 2 && e.Args[0] == "--selftest") { Shutdown(await SelfTest.RunAsync(Path.GetFullPath(e.Args[1]))); return; }

        single = new Mutex(true, @"Local\ABAZoom.v2", out var first);
        showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ABAZoom.v2.Show");
        if (!first) { showSignal.Set(); Shutdown(); return; }

        DispatcherUnhandledException += (_, args) =>
        {
            CrashLog.Write(args.Exception);
            MessageBox.Show(args.Exception.Message, "ABA Zoom", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };
        var config = Config.Load();
        zoomer = new Zoomer(config);
        if (!zoomer.Working)
        {
            MessageBox.Show("Windows could not start the zoom.", "ABA Zoom", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1); return;
        }
        // Keep the startup entry pointing at this exe if it was moved.
        if (config.Startup) TrySetStartup(true);

        using (var icon = GetResourceStream(new Uri("pack://application:,,,/app.ico")).Stream)
            tray = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(icon, Forms.SystemInformation.SmallIconSize), Text = "ABA Zoom", Visible = true };
        tray.MouseUp += (_, args) => { if (args.Button is Forms.MouseButtons.Left or Forms.MouseButtons.Right) OpenWindow(); };
        if (!config.Seen)
        {
            tray.ShowBalloonTip(6000, "ABA Zoom is in the tray", "Hold the middle mouse button to zoom. Right-click this icon for settings.", Forms.ToolTipIcon.Info);
            config.Seen = true; config.Save();
        }
        var signal = showSignal;
        new Thread(() => { while (signal.WaitOne()) Dispatcher.BeginInvoke(OpenWindow); }) { IsBackground = true }.Start();
    }

    static void TrySetStartup(bool on)
    {
        try { StartWithWindows.Set(on); }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }
    }

    void OpenWindow()
    {
        if (window == null) window = new MainWindow(zoomer!);
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (tray != null) { tray.Visible = false; tray.Dispose(); }
        zoomer?.Dispose();
        Native.MagUninitialize();
        single?.Dispose();
        base.OnExit(e);
    }
}

/// <summary>Keeps a short note of unexpected errors, so a problem can be traced.</summary>
static class CrashLog
{
    public static void Write(Exception? error)
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ABA Zoom");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "error.log");
            if (File.Exists(file) && new FileInfo(file).Length > 200_000) File.Delete(file);
            File.AppendAllText(file, $"{DateTime.Now:s} {Updates.Current} {error}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
