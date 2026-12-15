using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using MacDock.App.Dock;
using MacDock.Core.Native;
using MacDock.Core.Notifications;
using MacDock.Core.Settings;
using MacDock.Core.Windows;

namespace MacDock.App.Notifications;

/// <summary>
/// --teste-badges: testa cada fonte de badge sem mexer em apps do usuário e sai.
/// <list type="number">
/// <item>UserNotificationListener: acesso, leitura e evento; conta por app (só nome e número).</item>
/// <item>Pedido de atenção: cria uma janela de teste própria, chama FlashWindowEx e espera o HSHELL_FLASH.</item>
/// <item>Título: abre um processo filho (este mesmo exe com --teste-badges-janela) que troca o próprio título
/// para "(3) ..." e "Caixa de entrada (12) ..."; o EVENT_OBJECT_NAMECHANGE é lido e passado no parser.</item>
/// <item>Badges detectados agora por app (janelas abertas + notificações), só nome e número.</item>
/// </list>
/// Com MACDOCK_BADGE_DEMO=1 abre ainda um Dock de teste (acima do verdadeiro) com badges falsos e o cursor
/// simulado sobre o 2º ícone, por MACDOCK_BADGE_SECONDS (padrão 8), para conferir em print.
/// Nunca grava texto de notificação nem título completo.
/// </summary>
internal static class BadgeDiagnostics
{
    private const string Tag = "[teste-badges]";
    private const string ChildFlag = "--teste-badges-janela";
    private const string ChildAppName = "Teste MacDock";

    public static void Run(Application app, string[] args)
    {
        if (args.Contains(ChildFlag))
        {
            RunChildWindow(app);
            return;
        }
        app.Dispatcher.BeginInvoke(async () =>
        {
            try
            {
                await RunAsync(app);
            }
            catch (Exception ex)
            {
                Log.Write($"{Tag} erro: {ex.GetType().Name}: {ex.Message}");
                app.Shutdown();
            }
        });
    }

    private static async Task RunAsync(Application app)
    {
        var sources = new List<string>();

        // 1. Central de Notificações.
        var toasts = new ToastNotificationCounter();
        bool ok = await toasts.InitAsync(requestAccess: true);
        Log.Write($"{Tag} UserNotificationListener: {(ok ? "FUNCIONA" : "NÃO funciona")} sem pacote ({toasts.Status})");
        List<ToastApp> toastApps = new();
        if (ok)
        {
            toastApps = await toasts.ReadAsync() ?? new List<ToastApp>();
            Log.Write($"{Tag}   leitura: {toastApps.Count} notificação(ões); evento NotificationChanged: {(toasts.EventAvailable ? "ok" : "indisponível (leitura sob gatilho)")}");
            foreach (var g in toastApps.GroupBy(t => t.Name ?? "(sem nome)").OrderByDescending(g => g.Count()))
                Log.Write($"{Tag}   {g.Key}: {g.Count()}");
            sources.Add(toasts.EventAvailable ? "notificações (evento)" : "notificações (leitura sob gatilho)");
        }
        toasts.Stop();

        // 2. Pedido de atenção: janela de teste própria + FlashWindowEx.
        bool flashOk = await TestFlashAsync();
        if (flashOk) sources.Add("atenção (HSHELL_FLASH)");

        // 3. Título: processo filho troca o próprio título.
        var titleCounts = await TestTitleAsync();
        bool titleOk = titleCounts.Contains(3) && titleCounts.Contains(12);
        Log.Write($"{Tag} título (EVENT_OBJECT_NAMECHANGE): {(titleOk ? "FUNCIONA" : "falhou")}; contagens lidas da janela de teste: {(titleCounts.Count == 0 ? "nenhuma" : string.Join(", ", titleCounts))}");
        if (titleOk) sources.Add("título");

        // 4. Badges agora, por app.
        var groups = new WindowService().GetGroups((uint)Environment.ProcessId);
        int found = 0;
        foreach (var g in groups)
        {
            int title = g.Windows.Select(w => TitleBadgeParser.Parse(w.Title, g.DisplayName)).DefaultIfEmpty(0).Max();
            int notif = toastApps.Count(t => NotificationAppMatcher.Matches(t.Aumid, t.Name, g.Identity, g.DisplayName));
            if (title == 0 && notif == 0) continue;
            found++;
            var s = new BadgeState(Math.Max(title, notif), false);
            Log.Write($"{Tag}   badge {g.DisplayName}: {s.Text} (título={title}, notificações={notif})");
        }
        Log.Write($"{Tag} janelas abertas: {groups.Count} apps, {found} com badge");
        Log.Write($"{Tag} fontes ativas sem pacote: {(sources.Count == 0 ? "nenhuma" : string.Join(" | ", sources))}");

        if (Environment.GetEnvironmentVariable("MACDOCK_BADGE_DEMO") == "1")
        {
            RunDemo(app);
            return;
        }
        app.Shutdown();
    }

    private static async Task<bool> TestFlashAsync()
    {
        using var hook = new ShellHookWindow();
        if (!hook.IsRegistered)
        {
            Log.Write($"{Tag} atenção: shell hook NÃO registrado ({hook.Error})");
            return false;
        }
        var win = new Window
        {
            Title = "MacDock teste de atenção",
            Width = 280,
            Height = 90,
            Left = 30,
            Top = 30,
            ShowActivated = false,
            ShowInTaskbar = true,
            WindowStartupLocation = WindowStartupLocation.Manual,
        };
        win.Show();
        IntPtr hwnd = new WindowInteropHelper(win).Handle;
        int flashes = 0;
        hook.Event += (ev, h) =>
        {
            if (ev == ShellHookEvent.Flash && h == hwnd) flashes++;
        };
        await Task.Delay(300);
        ShellHookWindow.Flash(hwnd, 2);
        var sw = Stopwatch.StartNew();
        while (flashes == 0 && sw.ElapsedMilliseconds < 2500) await Task.Delay(50);
        long ms = sw.ElapsedMilliseconds;
        win.Close(); // janela do próprio teste
        Log.Write(flashes > 0
            ? $"{Tag} atenção (RegisterShellHookWindow + HSHELL_FLASH): FUNCIONA, chegou em {ms} ms ({flashes} aviso(s)) para a janela de teste"
            : $"{Tag} atenção: shell hook registrado mas o HSHELL_FLASH não chegou em 2,5 s");
        return flashes > 0;
    }

    private static async Task<List<int>> TestTitleAsync()
    {
        var counts = new List<int>();
        string? exe = Environment.ProcessPath;
        if (exe == null) return counts;
        Process? child;
        try
        {
            child = Process.Start(new ProcessStartInfo(exe, ChildFlag) { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            Log.Write($"{Tag} título: não abriu o processo de teste ({ex.Message})");
            return counts;
        }
        if (child == null) return counts;

        using var watcher = new WindowEventWatcher();
        uint childPid = (uint)child.Id;
        watcher.WindowEvent += (kind, hwnd) =>
        {
            if (kind != WindowEventKind.NameChanged) return;
            MacDock.Core.Native.User32.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid != childPid) return;
            int n = TitleBadgeParser.Parse(MacDock.Core.Native.User32.GetWindowText(hwnd), ChildAppName);
            if (n > 0 && !counts.Contains(n)) counts.Add(n);
        };
        watcher.Start();
        var sw = Stopwatch.StartNew();
        while (!child.HasExited && sw.ElapsedMilliseconds < 8000 && counts.Count < 2) await Task.Delay(50);
        await Task.Delay(200);
        if (!child.HasExited)
        {
            try { child.Kill(); } catch (Exception) { } // processo do próprio teste
        }
        return counts;
    }

    /// <summary>Processo filho: janela de teste que troca o próprio título e fecha sozinha.</summary>
    private static void RunChildWindow(Application app)
    {
        var win = new Window
        {
            Title = ChildAppName,
            Width = 280,
            Height = 90,
            Left = 30,
            Top = 140,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
        };
        win.Show();
        string[] titles = { "(3) " + ChildAppName, "Caixa de entrada (12) - " + ChildAppName, ChildAppName + " (64 bits)" };
        int step = 0;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        t.Tick += (_, _) =>
        {
            if (step < titles.Length) win.Title = titles[step++];
            else
            {
                t.Stop();
                win.Close();
                app.Shutdown();
            }
        };
        t.Start();
    }

    /// <summary>Dock de teste com badges falsos (7, ponto, 128 → 99+, 1) e ampliação no 2º ícone.</summary>
    private static void RunDemo(Application app)
    {
        var settings = new SettingsStore(SettingsStore.DefaultPath).Load();
        var dock = new DockWindow(settings, new SettingsStore(Path.Combine(Path.GetTempPath(), "macdock-badges-demo.json")))
        {
            BenchMode = true,
        };
        dock.Start();
        dock.BenchSetFakeBadges(new Dictionary<int, BadgeState>
        {
            [0] = new BadgeState(7, false),
            [1] = new BadgeState(0, true),
            [2] = new BadgeState(128, false),
            [3] = new BadgeState(1, false),
        });
        int secs = int.TryParse(Environment.GetEnvironmentVariable("MACDOCK_BADGE_SECONDS"), out int s) && s > 0 ? s : 8;
        Log.Write($"{Tag} demo: Dock de teste com badges 7, ponto, 99+ e 1 por {secs} s (metade do tempo sem ampliação, metade com o cursor no 2º ícone)");

        if (Environment.GetEnvironmentVariable("MACDOCK_BADGE_TOGGLE") == "1")
        {
            // Liga e desliga ShowBadges na hora, como a janela de Configurações fará (não salva nada).
            void At(double sec, bool on)
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(sec) };
                t.Tick += (_, _) =>
                {
                    t.Stop();
                    settings.ShowBadges = on;
                    dock.ApplyBadgesSetting();
                    Log.Write($"{Tag} demo: ShowBadges={on} -> fontes {(dock.BadgesActive ? "ligadas" : "desligadas")} ({dock.BadgeSourcesSummary})");
                };
                t.Start();
            }
            At(secs * 0.15, false);
            At(secs * 0.35, true);
        }

        var hover = new DispatcherTimer { Interval = TimeSpan.FromSeconds(secs / 2.0) };
        hover.Tick += (_, _) =>
        {
            hover.Stop();
            Rect r = dock.BenchPanelRect;
            // 2º ícone de app: depois do Launchpad (se houver) fica perto do começo do painel.
            double x = r.Left + settings.IconSize * (settings.ShowLaunchpad ? 2.5 : 1.5);
            dock.BenchHover(new Point(x, r.Top + r.Height / 2));
            var keep = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            keep.Tick += (_, _) => dock.BenchHover(new Point(x, r.Top + r.Height / 2));
            keep.Start();
        };
        hover.Start();

        var end = new DispatcherTimer { Interval = TimeSpan.FromSeconds(secs) };
        end.Tick += (_, _) =>
        {
            end.Stop();
            dock.Shutdown();
            app.Shutdown();
        };
        end.Start();
    }
}
