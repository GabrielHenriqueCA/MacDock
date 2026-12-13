using System.Windows;
using System.Windows.Threading;
using MacDock.App.Dock;
using MacDock.App.Tray;
using MacDock.Core.Pinned;
using MacDock.Core.Settings;

namespace MacDock.App;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private DockWindow? _dock;
    private TrayIcon? _tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(true, @"Local\MacDock.SingleInstance", out bool created);
        if (!created)
        {
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnUnhandledException;

        var store = new SettingsStore(SettingsStore.DefaultPath);
        var settings = store.Load();
        if (!settings.PinnedInitialized)
        {
            // Primeira execução: importa os fixados atuais da barra de tarefas.
            settings.Pinned = PinnedTaskbarReader.Read();
            settings.PinnedInitialized = true;
        }
        else
        {
            // Atalhos .lnk: mantém o nome localizado em dia (ex.: "Explorador de Arquivos").
            foreach (var p in settings.Pinned.Where(p => p.LaunchPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(p.LaunchPath)))
                p.Name = PinnedTaskbarReader.DisplayName(p.LaunchPath);
        }
        store.Save(settings);

        _dock = new DockWindow(settings, store);
        _dock.Start();

        _tray = new TrayIcon(settings, onToggleMagnification: () =>
        {
            settings.Magnification = !settings.Magnification;
            store.Save(settings);
            return settings.Magnification;
        }, onExit: ExitApp);

        Log.Write($"MacDock iniciado. Fixados: {settings.Pinned.Count}. Configurações: {store.FilePath}");
    }

    private void ExitApp()
    {
        _dock?.Shutdown();
        _tray?.Dispose();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Write("Erro não tratado: " + e.Exception);
        e.Handled = true;
    }
}
