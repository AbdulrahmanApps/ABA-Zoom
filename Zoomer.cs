using System.Windows.Threading;

namespace ABAZoom;

/// <summary>Connects the settings, the zoom window and the input hooks.</summary>
sealed class Zoomer : IDisposable
{
    public Config Config { get; }
    public TriggerLogic Logic { get; }
    Lens? lens;
    readonly Hooks hooks;
    readonly DispatcherTimer save = new() { Interval = TimeSpan.FromMilliseconds(400) };
    public bool Working { get; }
    public bool Showing => lens?.Showing == true;
    /// <summary>Raised when the zoom button or strength changes outside the settings window.</summary>
    public event Action? SettingsChanged;

    public Zoomer(Config config)
    {
        Config = config;
        var dispatcher = Dispatcher.CurrentDispatcher;
        // Hooks must answer quickly, so the work is queued.
        Logic = new TriggerLogic(() => Config, () => Showing, a => dispatcher.BeginInvoke(() => Do(a)));
        save.Tick += (_, _) => Flush();
        bool ready = Current().Ready;
        hooks = new Hooks(Logic);
        Working = ready && hooks.Working;
    }

    /// <summary>The lens for the present size and shape, built only when one is needed.</summary>
    Lens Current()
    {
        if (lens != null && !lens.Matches(Config)) { lens.Dispose(); lens = null; }
        return lens ??= new Lens(Config);
    }

    public void Open()
    {
        if (!Showing) Current().Open();
    }

    public void Close() => lens?.CloseLens();

    void Do(ZoomAction action)
    {
        try
        {
            switch (action)
            {
                case ZoomAction.Show: Open(); break;
                case ZoomAction.Hide: Close(); break;
                case ZoomAction.Toggle: if (Showing) Close(); else Open(); break;
                case ZoomAction.ZoomIn: Step(0.5); break;
                case ZoomAction.ZoomOut: Step(-0.5); break;
                case ZoomAction.Bound: Flush(); SettingsChanged?.Invoke(); break;
                case ZoomAction.RecordCancelled: SettingsChanged?.Invoke(); break;
            }
        }
        catch (Exception e) { CrashLog.Write(e); Close(); }
    }

    void Step(double by)
    {
        Config.Zoom = Math.Clamp(Config.Zoom + by, 1.5, 8);
        lens?.ApplyZoom();
        SaveSoon();
        SettingsChanged?.Invoke();
    }

    /// <summary>Called by the settings window. Nothing is resized here: the next zoom uses the new settings.</summary>
    public void Changed()
    {
        if (lens != null && !lens.Matches(Config)) Close();
        else lens?.ApplyZoom();
        SaveSoon();
    }

    // Dragging a slider changes the value many times a second, so the file is written once it settles.
    void SaveSoon() { save.Stop(); save.Start(); }

    public void Flush()
    {
        save.Stop();
        Config.Save();
    }

    public void Dispose()
    {
        if (save.IsEnabled) Flush();
        hooks.Dispose();
        lens?.CloseLens();
        lens?.Dispose();
        lens = null;
    }
}
