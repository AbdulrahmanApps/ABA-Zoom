using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace ABAZoom;

public partial class MainWindow : Window
{
    readonly Zoomer zoomer;
    UpdateResult? update;
    bool ready;

    internal MainWindow(Zoomer zoomer)
    {
        this.zoomer = zoomer;
        InitializeComponent();
        var c = zoomer.Config;
        HoldChip.IsChecked = c.Hold; ToggleChip.IsChecked = !c.Hold;
        CircleChip.IsChecked = c.Circle; SquareChip.IsChecked = !c.Circle;
        ZoomSlider.Value = c.Zoom; SizeSlider.Value = c.Size;
        SmoothOff.IsChecked = c.Smoothing == "off"; SmoothNormal.IsChecked = c.Smoothing == "normal"; SmoothStrong.IsChecked = c.Smoothing == "strong";
        Wheel.IsChecked = c.Wheel;
        Startup.IsChecked = c.Startup;
        VersionLabel.Text = $"Version {Updates.Current}";
        UpdateText.Text = $"You are using version {Updates.Current}.";
        AboutStack.Children.Add(Credit.Create());
        zoomer.SettingsChanged += FromZoomer;
        ready = true;
        Refresh();
    }

    public void ShowAbout() => NavAbout.IsChecked = true;

    void Navigate(object sender, RoutedEventArgs e)
    {
        if (!ready) return;
        zoomer.Logic.Recording = false; Refresh();
        ZoomPage.Visibility = NavZoom.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        AboutPage.Visibility = NavAbout.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    void FromZoomer()
    {
        // The scroll wheel may have changed the zoom.
        ready = false;
        ZoomSlider.Value = zoomer.Config.Zoom;
        ready = true;
        Refresh();
    }

    void Refresh()
    {
        var c = zoomer.Config;
        TriggerText.Text = zoomer.Logic.Recording ? "Press any key or mouse button…" : c.TriggerName;
        ChangeButton.Content = zoomer.Logic.Recording ? "Cancel" : "Change";
        ModeHint.Text = c.Hold ? "Zoom shows while you hold the button." : "Press once to show the zoom, press again to hide it.";
        ZoomText.Text = $"{c.Zoom:0.0}×";
        SizeText.Text = $"{c.Size} px";
    }

    void ChangeTrigger(object sender, RoutedEventArgs e)
    {
        zoomer.Logic.Recording = !zoomer.Logic.Recording;
        Refresh();
    }

    void SettingChanged(object sender, RoutedEventArgs e)
    {
        var c = zoomer.Config;
        var mode = HoldChip.IsChecked == true ? "hold" : "toggle";
        if (mode != c.Mode) zoomer.Close();
        c.Mode = mode;
        c.Circle = CircleChip.IsChecked == true;
        c.Smoothing = SmoothOff.IsChecked == true ? "off" : SmoothStrong.IsChecked == true ? "strong" : "normal";
        c.Wheel = Wheel.IsChecked == true;
        zoomer.Changed(); Refresh();
    }

    void SliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!ready) return;
        zoomer.Config.Zoom = ZoomSlider.Value;
        zoomer.Config.Size = (int)SizeSlider.Value;
        zoomer.Changed(); Refresh();
    }

    void StartupChanged(object sender, RoutedEventArgs e)
    {
        bool on = Startup.IsChecked == true;
        try { StartWithWindows.Set(on); zoomer.Config.Startup = on; zoomer.Config.Save(); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        { Startup.IsChecked = zoomer.Config.Startup; Status.Text = "Windows didn't allow the change: " + ex.Message; }
    }

    // Closing the window only hides it; the app stays in the tray.
    protected override void OnClosing(CancelEventArgs e)
    {
        zoomer.Logic.Recording = false;
        Refresh();
        zoomer.Flush();
        e.Cancel = true;
        Hide();
        base.OnClosing(e);
    }

    void Quit(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

    async void CheckUpdates(object sender, RoutedEventArgs e)
    {
        UpdateButton.IsEnabled = false;
        InstallButton.Visibility = PageButton.Visibility = Visibility.Collapsed;
        UpdateText.Text = "Checking…";
        update = await Updates.CheckAsync();
        UpdateText.Text = $"{update.Message} (Installed: {Updates.Current})";
        InstallButton.Visibility = update.Available ? Visibility.Visible : Visibility.Collapsed;
        UpdateButton.IsEnabled = true;
    }

    async void InstallUpdate(object sender, RoutedEventArgs e)
    {
        if (update is not { Available: true }) return;
        UpdateButton.IsEnabled = InstallButton.IsEnabled = false;
        UpdateProgress.Visibility = Visibility.Visible;
        UpdateText.Text = $"Downloading version {update.Latest}…";
        try
        {
            var file = await Updates.DownloadAsync(update, new Progress<double>(v => UpdateProgress.Value = v));
            UpdateText.Text = "Restarting…";
            Updates.StartInstall(file);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            UpdateText.Text = "Update failed: " + ex.Message;
            PageButton.Visibility = Visibility.Visible;
            UpdateProgress.Visibility = Visibility.Collapsed;
            UpdateButton.IsEnabled = InstallButton.IsEnabled = true;
        }
    }

    void OpenPage(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(Updates.ReleasesPage) { UseShellExecute = true }); }
        catch (Win32Exception ex) { UpdateText.Text = ex.Message; }
    }
}
