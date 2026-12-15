using System.Runtime;
using System.Windows;
using System.Windows.Threading;
using MacDock.App.Dock;
using MacDock.App.MenuBar;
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
    private MenuBarWindow? _menuBar;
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

        if (e.Args.Contains("--teste-config"))
        {
            Settings.ConfigPreview.Run(this);
            return;
        }

        if (e.Args.Contains("--teste-monitores"))
        {
            // Diagnóstico: grava no log as telas (pixels físicos, área de trabalho, DPI) e sai.
            var screens = MacDock.Core.Windows.MonitorLayout.Enumerate();
            Log.Write($"[teste-monitores] {screens.Count} tela(s)");
            foreach (var sc in screens) Log.Write("[teste-monitores]   " + sc);
            var start = screens.FirstOrDefault(sc => sc.IsPrimary);
            Log.Write("[teste-monitores] o Dock começaria em " + (string.IsNullOrEmpty(start.DeviceName) ? "(nenhuma)" : start.DeviceName));
            Shutdown();
            return;
        }

        if (e.Args.Contains("--teste-menubar"))
        {
            // Diagnóstico: mostra a barra de menu por 8 s (MACDOCK_MB_SECONDS) sem reservar a faixa do topo.
            // MACDOCK_MB_DEMO=logo|app|confirmar abre um menu ou a prévia da confirmação (nada é executado).
            var mb = new MenuBarWindow(reserveAppBar: false);
            mb.Start();
            string? demo = Environment.GetEnvironmentVariable("MACDOCK_MB_DEMO");
            if (!string.IsNullOrWhiteSpace(demo))
            {
                var td = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                td.Tick += (_, _) =>
                {
                    td.Stop();
                    mb.RunDemo(demo);
                };
                td.Start();
            }
            int secs = int.TryParse(Environment.GetEnvironmentVariable("MACDOCK_MB_SECONDS"), out int s) && s > 0 ? s : 8;
            Log.Write($"[teste-menubar] app ativo: {(string.IsNullOrEmpty(mb.ActiveAppName) ? "(nenhum)" : "ok")}; {secs} s; demo={demo ?? "-"}");
            var tm = new DispatcherTimer { Interval = TimeSpan.FromSeconds(secs) };
            tm.Tick += (_, _) =>
            {
                tm.Stop();
                mb.Shutdown();
                Shutdown();
            };
            tm.Start();
            return;
        }

        if (e.Args.Contains("--teste-fixados"))
        {
            // Diagnóstico: grava no log os fixados lidos do Taskband (tipo e posição, sem caminhos) e sai.
            var bar = PinnedTaskbarReader.ReadTaskband(out string? problem);
            if (bar is null) Log.Write("[teste-fixados] Taskband ilegível (" + problem + "); o Dock usaria a pasta de atalhos.");
            else
            {
                Log.Write($"[teste-fixados] {bar.Count} fixados na ordem da barra:");
                for (int i = 0; i < bar.Count; i++)
                {
                    var p = bar[i];
                    string kind = p.LaunchPath.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase) ? "AUMID"
                        : p.LaunchPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? ".lnk" : "arquivo";
                    Log.Write($"[teste-fixados] {i + 1}. {kind} {p.Name}");
                }
            }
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

        if (e.Args.Any(a => a.StartsWith("--teste-badges", StringComparison.Ordinal)))
        {
            // Diagnóstico: testa as fontes de badge (notificações, atenção, título), grava no log e sai.
            MacDock.App.Notifications.BadgeDiagnostics.Run(this, e.Args);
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

        if (e.Args.Contains("--teste-genio"))
        {
            GenieBench.RunGenie(this);
            return;
        }

        if (e.Args.Contains("--teste-soltar"))
        {
            GenieBench.RunDrop(this);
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
            // Pixels físicos da tela principal (o seletor agora posiciona por SetWindowPos com o DPI da tela).
            var primary = MacDock.Core.Windows.MonitorLayout.Enumerate().FirstOrDefault(sc => sc.IsPrimary);
            var screenPx = primary.Bounds;
            picker.ShowAbove(new MacDock.Core.Native.POINT { X = (screenPx.Left + screenPx.Right) / 2, Y = screenPx.Bottom - (int)Math.Round(90 * primary.Scale) },
                screenPx, primary.Scale);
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
            _menuBar?.ReleaseAppBar(); // nunca deixar a faixa do topo reservada
            _dock?.RestoreNativeTaskbar(); // nunca deixar a barra do Windows escondida
            _dock?.RestoreSystemAnimation(); // nem a animação de minimizar desligada (efeito gênio)
        };
        // Windows desligando/reiniciando: mantém a barra nativa oculta para o próximo login já abrir só
        // com o Dock (o estado original continua salvo e volta ao sair pela bandeja).
        SessionEnding += (_, _) =>
        {
            _endingSession = true;
            _menuBar?.ReleaseAppBar();
            _dock?.Shutdown(restoreTaskbar: !(_settings?.HideNativeTaskbar ?? false));
        };

        _store = new SettingsStore(SettingsStore.DefaultPath);
        _settings = _store.Load();
        if (!_settings.PinnedInitialized)
        {
            // Primeira execução: importa os fixados atuais da barra de tarefas, na ordem real (Taskband).
            _settings.Pinned = PinnedTaskbarReader.Read(warn: Log.Write);
            _settings.PinnedInitialized = true;
        }
        else
        {
            if (_settings.PendingStorePinMerge)
            {
                // Migração v5 (uma vez só): fixados da Store que faltam entram no fim, sem reordenar.
                var fromBar = PinnedTaskbarReader.ReadTaskband(out string? problem);
                int added = fromBar is null ? 0 : PinnedMigration.AppendMissingStorePins(_settings.Pinned, fromBar);
                Log.Write(fromBar is null ? "Migração v5: Taskband ilegível (" + problem + ")." : $"Migração v5: {added} fixados da Store acrescentados.");
                _settings.PendingStorePinMerge = false;
            }
            // Atalhos .lnk: mantém o nome localizado em dia (ex.: "Explorador de Arquivos").
            foreach (var p in _settings.Pinned.Where(p => p.LaunchPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(p.LaunchPath)))
                p.Name = PinnedTaskbarReader.DisplayName(p.LaunchPath);
        }
        _store.Save(_settings);
        ApplyStartWithWindows();

        _dock = new DockWindow(_settings, _store);
        _dock.Start();
        if (_settings.ShowMenuBar) SetMenuBar(true);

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
            new TrayToggle("Mostrar a barra de menu", () => _menuBar != null, v =>
            {
                settings.ShowMenuBar = v;
                store.Save(settings);
                SetMenuBar(v);
            }),
            new TrayToggle("Dock segue o mouse entre telas", () => _dock.FollowMouseAcrossScreens, v => _dock.FollowMouseAcrossScreens = v),
            new TrayToggle("Esconder a barra do Windows", () => _dock.NativeTaskbarHidden, v => _dock.NativeTaskbarHidden = v),
            new TrayToggle("Iniciar com o Windows", () => settings.StartWithWindows, v =>
            {
                settings.StartWithWindows = v;
                store.Save(settings);
                ApplyStartWithWindows();
            }),
        }, ExitApp, Installer.LaunchUninstaller);

        // "Configurações…" da bandeja e do menu do logo abrem a mesma janela (única).
        var settingsHost = new Settings.SettingsHost(settings, store, _dock, SetMenuBar, ApplyStartWithWindows);
        TrayIcon.OpenSettings = () => Settings.SettingsWindow.ShowSingle(settingsHost);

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

    /// <summary>Cria ou fecha a barra de menu na hora. Fechar libera a faixa do topo (AppBar).</summary>
    private void SetMenuBar(bool on)
    {
        if (on && _menuBar == null)
        {
            try
            {
                _menuBar = new MenuBarWindow(reserveAppBar: true);
                _menuBar.Start();
            }
            catch (Exception ex)
            {
                Log.Write("Falha ao abrir a barra de menu: " + ex);
                _menuBar?.Shutdown();
                _menuBar = null;
            }
        }
        else if (!on && _menuBar != null)
        {
            _menuBar.Shutdown();
            _menuBar = null;
        }
    }

    private void ExitApp()
    {
        SetMenuBar(false);
        _dock?.Shutdown();
        _tray?.Dispose();
        Shutdown();
    }

    private bool _endingSession;

    protected override void OnExit(ExitEventArgs e)
    {
        _menuBar?.Shutdown();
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
        if (_menuBar != null && e.Exception.StackTrace?.Contains("MenuBar") == true)
        {
            // Erro na barra de menu: fecha só ela (libera a faixa do topo) e o Dock segue.
            try { _menuBar.Shutdown(); } catch { _menuBar.ReleaseAppBar(); }
            _menuBar = null;
        }
        e.Handled = true;
    }
}
