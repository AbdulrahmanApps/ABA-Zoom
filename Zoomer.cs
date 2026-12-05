using System.Windows.Threading;

namespace ABAZoom;

/// <summary>Connects the settings, the zoom window and the input hooks.</summary>
sealed class Zoomer : IDisposable
{
    public Config Config { get; }
    public Lens Lens { get; } = new();
    public TriggerLogic Logic { get; }
    readonly Hooks hooks;
    public bool Working => Lens.Ready && hooks.Working;
    public event Action? ButtonChanged;

    public Zoomer(Config config)
    {
        Config = config;
        var dispatcher = Dispatcher.CurrentDispatcher;
        // Hooks must answer quickly, so the work is queued.
        Logic = new TriggerLogic(() => Config, () => Lens.Showing, a => dispatcher.BeginInvoke(() => Do(a)));
        Lens.Apply(config);
        hooks = new Hooks(Logic);
    }

    void Do(ZoomAction action)
    {
        switch (action)
        {
            case ZoomAction.Show: Lens.Open(); break;
            case ZoomAction.Hide: Lens.CloseLens(); break;
            case ZoomAction.Toggle: if (Lens.Showing) Lens.CloseLens(); else Lens.Open(); break;
            case ZoomAction.Bound: Config.Save(); ButtonChanged?.Invoke(); break;
            case ZoomAction.RecordCancelled: ButtonChanged?.Invoke(); break;
        }
    }

    public void Changed()
    {
        Lens.Apply(Config);
        Config.Save();
    }

    public void Dispose()
    {
        hooks.Dispose();
        Lens.CloseLens();
        Lens.Dispose();
    }
}
