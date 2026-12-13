using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using MacDock.Core.Settings;

namespace MacDock.App.Dock;

/// <summary>
/// Diagnóstico --teste-fluidez: abre um Dock de teste acima do verdadeiro, passa um cursor simulado
/// de um lado ao outro (sem mexer no mouse) e grava no log intervalo entre quadros, custo por quadro
/// e CPU do processo. Não salva configurações nem mexe na barra do Windows.
/// </summary>
internal static class FluidityBench
{
    public static void Run(Application app)
    {
        var store = new SettingsStore(SettingsStore.DefaultPath);
        var settings = store.Load();
        var dock = new DockWindow(settings, new SettingsStore(Path.Combine(Path.GetTempPath(), "macdock-bench.json")))
        {
            BenchMode = true,
        };
        string? exp = Environment.GetEnvironmentVariable("MACDOCK_BENCH");
        if (exp == "opaco")
        {
            dock.AllowsTransparency = false;
            dock.Background = Brushes.Black;
        }
        dock.Start();
        if (exp == "semsombra") dock.BenchDisableShadow();
        if (exp != null && exp.EndsWith("fps") && int.TryParse(exp[..^3], out int fps)) dock.MaxFps = fps;

        var proc = Process.GetCurrentProcess();
        var clock = Stopwatch.StartNew();
        TimeSpan cpuStart = default;
        const double warm = 1.5, sweep = 6.0;
        bool started = false;

        void OnFrame(object? s, EventArgs e)
        {
            double t = clock.Elapsed.TotalSeconds;
            if (t < warm) return;
            if (!started)
            {
                started = true;
                proc.Refresh();
                cpuStart = proc.TotalProcessorTime;
                dock.BenchFrames = new List<(double, double)>(600);
            }
            double u = (t - warm) / sweep;
            if (u >= 1)
            {
                CompositionTarget.Rendering -= OnFrame;
                proc.Refresh();
                double cpuMs = (proc.TotalProcessorTime - cpuStart).TotalMilliseconds;
                Report(dock.BenchFrames!, cpuMs, sweep);
                Log.Write($"[teste-fluidez] experimento={exp ?? "nenhum"} janela={dock.ActualWidth:F0}x{dock.ActualHeight:F0} DIPs");
                dock.BenchFrames = null;
                dock.BenchCursor = null;
                var t2 = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                t2.Tick += (_, _) =>
                {
                    t2.Stop();
                    dock.Shutdown();
                    app.Shutdown();
                };
                t2.Start();
                return;
            }
            Rect r = dock.BenchPanelRect;
            double phase = 0.5 - 0.5 * Math.Cos(u * 2 * Math.PI * 2); // vai e volta duas vezes
            dock.BenchCursor = new Point(r.Left + 8 + (r.Width - 16) * phase, r.Top + r.Height / 2);
            dock.BenchKick();
        }

        CompositionTarget.Rendering += OnFrame;
    }

    /// <summary>--teste-fluidez-launchpad: abre o Launchpad e troca de página a cada 450 ms.</summary>
    public static void RunLaunchpad(Application app)
    {
        var lp = new LaunchpadWindow(new IconCache(!DockTheme.SystemIsLight(), IconCache.LaunchpadCanvas), _ => false, (_, _) => { }, !DockTheme.SystemIsLight());
        var proc = Process.GetCurrentProcess();
        var clock = Stopwatch.StartNew();
        var frames = new List<(double, double)>(4000);
        TimeSpan cpuStart = default;
        bool started = false;
        int flips = 0, dir = 1, page = 0;
        double nextFlip = 0;
        double openAt = -1;

        void OnFrame(object? s, EventArgs e)
        {
            double t = clock.Elapsed.TotalSeconds;
            if (openAt < 0)
            {
                openAt = t;
                lp.Open();
                return;
            }
            if (t - openAt < 2.0) return; // espera catálogo e ícones
            if (!started)
            {
                started = true;
                proc.Refresh();
                cpuStart = proc.TotalProcessorTime;
                nextFlip = t;
            }
            frames.Add((clock.Elapsed.TotalMilliseconds, 0));
            if (t >= nextFlip && lp.BenchPageCount > 1)
            {
                if (page + dir >= lp.BenchPageCount || page + dir < 0) dir = -dir;
                page += dir;
                lp.BenchGoTo(page);
                flips++;
                nextFlip = t + 0.45;
            }
            if (t - openAt >= 8.0)
            {
                CompositionTarget.Rendering -= OnFrame;
                proc.Refresh();
                Report(frames, (proc.TotalProcessorTime - cpuStart).TotalMilliseconds, 6.0);
                Log.Write($"[teste-fluidez] launchpad: {flips} trocas de página, experimento={Environment.GetEnvironmentVariable("MACDOCK_BENCH") ?? "nenhum"}");
                app.Shutdown();
            }
        }

        CompositionTarget.Rendering += OnFrame;
    }

    private static void Report(List<(double At, double CostMs)> frames, double cpuMs, double seconds)
    {
        if (frames.Count < 3)
        {
            Log.Write("[teste-fluidez] poucos quadros: " + frames.Count);
            return;
        }
        var gaps = new List<double>();
        for (int i = 1; i < frames.Count; i++) gaps.Add(frames[i].At - frames[i - 1].At);
        gaps.Sort();
        var costs = frames.Select(f => f.CostMs).OrderBy(x => x).ToList();
        double P(List<double> l, double q) => l[Math.Min(l.Count - 1, (int)(l.Count * q))];
        int janks = gaps.Count(g => g > 25);
        Log.Write($"[teste-fluidez] quadros={frames.Count} ({frames.Count / seconds:F0} fps) " +
                  $"intervalo med={P(gaps, 0.5):F1}ms p95={P(gaps, 0.95):F1}ms max={gaps[^1]:F1}ms travadas(>25ms)={janks} | " +
                  $"custo/quadro med={P(costs, 0.5):F2}ms p95={P(costs, 0.95):F2}ms | CPU={cpuMs:F0}ms em {seconds:F0}s ({cpuMs / (seconds * 10):F1}% de um núcleo)");
    }
}
