using System.Runtime;
using System.Windows;
using System.Windows.Threading;
using MacDock.App.Dock;
using MacDock.App.Setup;
using MacDock.App.Tray;
using MacDock.Core.Pinned;
using MacDock.Core.Settings;
using MacDock.Core.Setup;
using MacDock.Core.Shell;

namespace MacDock.App;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private DockWindow? _dock;
    private TrayIcon? _tray;
    private DockSettings? _settings;
    private SettingsStore? _store;
    private EventWaitHandle? _quitEvent;
    private RegisteredWaitHandle? _quitWait;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Instalador de dois cliques: exe baixado oferece instalar; --desinstalar remove tudo.
        // Flags de teste (--teste-*, --listar-apps) e builds em bin\/obj\ seguem direto para o Dock.
        if (Installer.HandleStartup(e.Args))
        {
            Shutdown();
            return;
        }

        if (e.Args.Contains("--teste-instalador"))
        {
            // Diagnóstico: mostra a janela "Instalar o MacDock?" e sai sem instalar (InstallPlan trata
            // --teste-* como diagnóstico, então HandleStartup acima nunca instala com esta flag).
            Installer.PreviewAskInstall();
            Shutdown();
            return;
        }

        if (e.Args.Contains("--listar-apps"))
        {
            // Diagnóstico: escreve no log os apps que o Launchpad mostraria e sai.
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var apps = AppsCatalog.Enumerate();
            Log.Write($"[listar-apps] {apps.Count} apps em {sw.ElapsedMilliseconds} ms (detalhes em apps.txt)");
            File.WriteAllLines(Path.Combine(Path.GetDirectoryName(SettingsStore.DefaultPath)!, "apps.txt"),
                apps.Select(a => $"{a.Name} | {a.ParsingName} | {a.Aumid} | {a.TargetPath}"));
            Shutdown();
            return;
        }

        if (e.Args.Contains("--teste-fluidez-launchpad"))
        {
            FluidityBench.RunLaunchpad(this);
            return;
        }

        if (e.Args.Contains("--teste-fluidez"))
        {
            FluidityBench.Run(this);
            return;
        }

        if (e.Args.Contains("--teste-launchpad"))
        {
            // Diagnóstico: abre o Launchpad por 6 s e sai (para conferir em print, sem mexer no mouse).
            var lp = new LaunchpadWindow(new IconCache(!DockTheme.SystemIsLight(), IconCache.LaunchpadCanvas), _ => false, (_, _) => { }, !DockTheme.SystemIsLight());
            lp.Open();
            // MACDOCK_LP_PAGE=n: vai para a página n (1 = primeira) depois de carregar.
            if (int.TryParse(Environment.GetEnvironmentVariable("MACDOCK_LP_PAGE"), out int pageNum) && pageNum > 1)
            {
                var tp = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                tp.Tick += (_, _) =>
                {
                    tp.Stop();
                    lp.BenchGoTo(pageNum - 1);
                    Log.Write($"[teste-launchpad] páginas={lp.BenchPageCount}, indo para {pageNum}");
                };
                tp.Start();
            }
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            t.Tick += (_, _) => Shutdown();
            t.Start();
            return;
        }

        if (e.Args.Contains("--teste-seletor"))
        {
            // Diagnóstico: mostra o seletor de janelas do app com mais janelas por 5 s e sai.
            var groups = new MacDock.Core.Windows.WindowService().GetGroups((uint)Environment.ProcessId);
            var g = groups.OrderByDescending(x => x.Windows.Count).FirstOrDefault();
            if (g == null)
            {
                Shutdown();
                return;
            }
            var icons = new IconCache(!DockTheme.SystemIsLight(), 128);
            var picker = new WindowPicker(g.DisplayName, g.Windows, icons.ForGroup(g), IntPtr.Zero, !DockTheme.SystemIsLight());
            picker.ShowAbove(new Point(SystemParameters.PrimaryScreenWidth / 2, SystemParameters.PrimaryScreenHeight - 90),
                new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight));
            Log.Write($"[teste-seletor] {g.DisplayName}: {g.Windows.Count} janelas");
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            t.Tick += (_, _) => Shutdown();
            t.Start();
            return;
        }

        _singleInstance = new Mutex(true, @"Local\MacDock.SingleInstance", out bool created);
        if (!created)
        {
            Shutdown();
            return;
        }

        // O instalador (atualizar/desinstalar) pede para esta instância sair de forma limpa e devolver a barra.
        _quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, InstallPlan.QuitEventName);
        _quitWait = ThreadPool.RegisterWaitForSingleObject(_quitEvent, (_, _) =>
            Dispatcher.BeginInvoke(() =>
            {
                Log.Write("Saindo a pedido do instalador.");
                ExitApp();
            }), null, Timeout.Infinite, executeOnlyOnce: true);

        DispatcherUnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log.Write("Erro fatal: " + args.ExceptionObject);
            _dock?.RestoreNativeTaskbar(); // nunca deixar a barra do Windows escondida
        };
        // Windows desligando/reiniciando: mantém a barra nativa oculta para o próximo login já abrir só
        // com o Dock (o estado original continua salvo e volta ao sair pela bandeja).
        SessionEnding += (_, _) =>
        {
            _endingSession = true;
            _dock?.Shutdown(restoreTaskbar: !(_settings?.HideNativeTaskbar ?? false));
        };

        _store = new SettingsStore(SettingsStore.DefaultPath);
        _settings = _store.Load();
        if (!_settings.PinnedInitialized)
        {
            // Primeira execução: importa os fixados atuais da barra de tarefas.
            _settings.Pinned = PinnedTaskbarReader.Read();
            _settings.PinnedInitialized = true;
        }
        else
        {
            // Atalhos .lnk: mantém o nome localizado em dia (ex.: "Explorador de Arquivos").
            foreach (var p in _settings.Pinned.Where(p => p.LaunchPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(p.LaunchPath)))
                p.Name = PinnedTaskbarReader.DisplayName(p.LaunchPath);
        }
        _store.Save(_settings);
        ApplyStartWithWindows();

        _dock = new DockWindow(_settings, _store);
        _dock.Start();

        var settings = _settings;
        var store = _store;
        _tray = new TrayIcon(new[]
        {
            new TrayToggle("Ampliação dos ícones", () => settings.Magnification, v =>
            {
                settings.Magnification = v;
                store.Save(settings);
            }),
            new TrayToggle("Ocultar o Dock automaticamente", () => _dock.AutoHide, v => _dock.AutoHide = v),
            new TrayToggle("Esconder a barra do Windows", () => _dock.NativeTaskbarHidden, v => _dock.NativeTaskbarHidden = v),
            new TrayToggle("Iniciar com o Windows", () => settings.StartWithWindows, v =>
            {
                settings.StartWithWindows = v;
                store.Save(settings);
                ApplyStartWithWindows();
            }),
        }, ExitApp, Installer.LaunchUninstaller);

        Log.Write($"MacDock iniciado. Fixados: {_settings.Pinned.Count}. Configurações: {_store.FilePath}");

        // Depois de montar a tela, devolve memória que só foi usada na inicialização.
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: true);
        });
    }

    /// <summary>
    /// Registra em HKCU\...\Run só quando roda da pasta instalada (dotnet publish), para não apontar
    /// para bin\ do projeto. Desligar remove o registro.
    /// </summary>
    private void ApplyStartWithWindows()
    {
        if (_settings == null) return;
        try
        {
            string exe = Environment.ProcessPath ?? string.Empty;
            if (!_settings.StartWithWindows) StartupRegistration.Unregister();
            else if (StartupRegistration.IsInstalledPath(exe)) StartupRegistration.Register(exe);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Write("Falha ao configurar o início com o Windows: " + ex.Message);
        }
    }

    private void ExitApp()
    {
        _dock?.Shutdown();
        _tray?.Dispose();
        Shutdown();
    }

    private bool _endingSession;

    protected override void OnExit(ExitEventArgs e)
    {
        if (!_endingSession) _dock?.Shutdown(); // na sessão terminando já foi feito sem devolver a barra
        _tray?.Dispose();
        _quitWait?.Unregister(null);
        _quitEvent?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Write("Erro não tratado: " + e.Exception);
        e.Handled = true;
    }
}
