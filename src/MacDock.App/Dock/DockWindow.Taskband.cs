using System.Windows.Threading;
using MacDock.Core.Pinned;
using MacDock.Core.Settings;

namespace MacDock.App.Dock;

/// <summary>
/// Fixados da barra guardados no registro (Taskband\Favorites), inclusive apps da Store sem .lnk:
/// observa a chave sem polling e aplica adições e remoções, como o observador da pasta faz.
/// </summary>
public partial class DockWindow
{
    private TaskbandWatcher? _taskbandWatcher;
    private DispatcherTimer? _taskbandDebounce;
    private List<PinnedApp>? _lastTaskband;

    private void StartTaskbandWatcher()
    {
        if (!_settings.SyncTaskbarPins) return;
        _lastTaskband = PinnedTaskbarReader.ReadTaskband(out _);
        _taskbandDebounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(700) };
        _taskbandDebounce.Tick += (_, _) =>
        {
            _taskbandDebounce.Stop();
            if (!_shuttingDown) ApplyTaskbandChanges();
        };
        _taskbandWatcher = new TaskbandWatcher();
        _taskbandWatcher.Changed += () => Dispatcher.BeginInvoke(() =>
        {
            _taskbandDebounce?.Stop();
            _taskbandDebounce?.Start();
        });
        _taskbandWatcher.Failed += msg => Log.Write("Observação do Taskband parou: " + msg);
        _taskbandWatcher.Start();
    }

    private void StopTaskbandWatcher()
    {
        _taskbandDebounce?.Stop();
        _taskbandWatcher?.Dispose();
        _taskbandWatcher = null;
    }

    private void ApplyTaskbandChanges()
    {
        var now = PinnedTaskbarReader.ReadTaskband(out string? problem);
        if (now is null)
        {
            Log.Write("Taskband ilegível na sincronização (" + problem + ").");
            return;
        }
        var before = _lastTaskband;
        _lastTaskband = now;
        if (before is null) return; // sem leitura anterior não dá para saber o que saiu
        if (!TaskbandFavorites.ApplyDiff(_settings.Pinned, before, now)) return;
        Log.Write("Fixados da barra sincronizados pelo registro.");
        SaveSettings();
        Refresh();
    }
}
