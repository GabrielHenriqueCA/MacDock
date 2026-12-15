using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MacDock.Core.Dock;
using MacDock.Core.Native;
using MacDock.Core.Settings;
using MacDock.Core.Shell;
using MacDock.Core.Windows;

namespace MacDock.App.Dock;

/// <summary>
/// Diagnósticos do efeito gênio e do fixar arrastando. --teste-genio: cria uma janela de teste própria, minimiza com o gênio até
/// um alvo no centro da base da tela principal, restaura com o inverso e sai; grava duração, fps e o
/// iMinAnimate antes/durante/depois. Prints em %TEMP%\macdock-genio (fora do repositório).
/// --teste-soltar: Dock de teste (como o --teste-fluidez) e a lógica de inserção com posições fixas.
/// </summary>
internal static class GenieBench
{
    private static string ShotsDir => Path.Combine(Path.GetTempPath(), "macdock-genio");

    public static void RunGenie(Application app)
    {
        int? before = MinimizeAnimation.Get();
        Log.Write($"[teste-genio] iMinAnimate antes={Fmt(before)}");
        Directory.CreateDirectory(ShotsDir);
        foreach (var f in Directory.EnumerateFiles(ShotsDir, "genio-*.png")) File.Delete(f);

        var screen = MonitorLayout.Enumerate().FirstOrDefault(s => s.IsPrimary);
        double scale = screen.Scale;
        var win = CreateTestWindow(screen);
        var anim = new MinimizeAnimation(MinimizeAnimation.DefaultStatePath);
        var overlay = new GenieOverlay();
        int iconPx = (int)Math.Round(48 * scale);
        int cx = (screen.Bounds.Left + screen.Bounds.Right) / 2;
        var icon = new RECT
        {
            Left = cx - iconPx / 2,
            Top = screen.Bounds.Bottom - (int)Math.Round(70 * scale) - iconPx,
            Right = cx - iconPx / 2 + iconPx,
            Bottom = screen.Bounds.Bottom - (int)Math.Round(70 * scale),
        };

        void Finish(string why)
        {
            anim.Restore();
            int? after = MinimizeAnimation.Get();
            Log.Write($"[teste-genio] {why}; iMinAnimate depois={Fmt(after)} (antes={Fmt(before)}) igual ao original: {(after == before ? "sim" : "NÃO")}; " +
                      $"arquivo de estado presente: {File.Exists(MinimizeAnimation.DefaultStatePath)}");
            overlay.Close();
            win.Close();
            app.Shutdown();
        }

        After(900, () =>
        {
            IntPtr hwnd = new WindowInteropHelper(win).Handle;
            var sw = Stopwatch.StartNew();
            var shot = GenieCapture.Capture(hwnd);
            long captureMs = sw.ElapsedMilliseconds;
            if (shot == null)
            {
                Finish("captura falhou");
                return;
            }
            Log.Write($"[teste-genio] captura {shot.Image.PixelWidth}x{shot.Image.PixelHeight} em {captureMs} ms; janela={R(shot.Visible)} alvo={R(icon)}");

            sw.Restart();
            anim.Hold(genieEnabled: true);
            Log.Write($"[teste-genio] SPI desligar pedido em {sw.Elapsed.TotalMilliseconds:F1} ms na thread da interface (troca em segundo plano)");
            RECT region = Union(shot.Visible, icon);
            overlay.Play(new GenieJob
            {
                Image = shot.Image,
                WindowPx = shot.Visible,
                IconPx = icon,
                Covered = () =>
                {
                    var w = Stopwatch.StartNew();
                    bool applied = anim.WaitApplied(120);
                    Log.Write($"[teste-genio] 1º quadro na tela; espera pelo SPI {w.Elapsed.TotalMilliseconds:F1} ms (aplicado={applied}); iMinAnimate={Fmt(MinimizeAnimation.Get())}");
                    User32.ShowWindow(hwnd, User32.SW_MINIMIZE);
                    TakeShots(region, "min", 90, 200, 310);
                },
                Done = (frames, secs) =>
                {
                    sw.Restart();
                    anim.Release();
                    Log.Write($"[teste-genio] minimizar: {secs * 1000:F0} ms, {frames} quadros ({frames / Math.Max(secs, 0.001):F0} fps); " +
                              $"minimizada={User32.IsIconic(hwnd)}; SPI religar pedido em {sw.Elapsed.TotalMilliseconds:F1} ms; iMinAnimate após a fila={(anim.WaitApplied(2000) ? Fmt(MinimizeAnimation.Get()) : "?")}");
                    var small = GenieCapture.Shrink(shot);
                    After(700, () =>
                    {
                        RECT target = DockWindow.RestoreTarget(hwnd, small);
                        Log.Write($"[teste-genio] restaurar para {R(target)} (GetWindowPlacement)");
                        anim.Hold(genieEnabled: true);
                        overlay.Play(new GenieJob
                        {
                            Image = small.Image,
                            WindowPx = target,
                            IconPx = icon,
                            Reverse = true,
                            Covered = () => TakeShots(Union(target, icon), "restaurar", 140, 280),
                            Finished = () =>
                            {
                                anim.WaitApplied(120);
                                User32.ShowWindow(hwnd, 4 /* SW_SHOWNOACTIVATE */);
                            },
                            Done = (f2, s2) =>
                            {
                                anim.Release();
                                Log.Write($"[teste-genio] restaurar: {s2 * 1000:F0} ms, {f2} quadros ({f2 / Math.Max(s2, 0.001):F0} fps); minimizada={User32.IsIconic(hwnd)}");
                                After(400, () => Finish("fim"));
                            },
                        });
                    });
                },
            });
        });
    }

    private static Window CreateTestWindow(ScreenInfo screen)
    {
        var stripes = new Grid();
        for (int i = 0; i < 8; i++) stripes.ColumnDefinitions.Add(new ColumnDefinition());
        var colors = new[] { "#FF5F57", "#FEBC2E", "#28C840", "#0A84FF", "#BF5AF2", "#FF375F", "#64D2FF", "#FFD60A" };
        for (int i = 0; i < 8; i++)
        {
            var b = new Border { Background = (Brush)new BrushConverter().ConvertFromString(colors[i])!, Opacity = 0.85 };
            Grid.SetColumn(b, i);
            stripes.Children.Add(b);
        }
        var root = new Grid { Background = new LinearGradientBrush(Color.FromRgb(30, 34, 48), Color.FromRgb(70, 80, 120), 90) };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(120) });
        root.Children.Add(new TextBlock
        {
            Text = "MacDock\nteste do efeito gênio",
            Foreground = Brushes.White,
            FontSize = 40,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });
        Grid.SetRow(stripes, 1);
        root.Children.Add(stripes);

        var win = new Window
        {
            Title = "MacDock teste do gênio",
            Width = 760,
            Height = 460,
            Topmost = true,
            ShowActivated = false,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize,
            Content = root,
            WindowStartupLocation = WindowStartupLocation.Manual,
        };
        IntPtr hwnd = new WindowInteropHelper(win).EnsureHandle();
        int w = (int)Math.Round(760 * screen.Scale), h = (int)Math.Round(460 * screen.Scale);
        int x = (screen.Bounds.Left + screen.Bounds.Right - w) / 2, y = screen.Bounds.Top + screen.Bounds.Height / 7;
        win.Show();
        User32.SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
        return win;
    }

    /// <summary>Prints da região em momentos (ms) depois de agora, numa thread de fundo (não trava a animação).</summary>
    private static void TakeShots(RECT region, string tag, params int[] delaysMs)
    {
        var start = Stopwatch.StartNew();
        var t = new Thread(() =>
        {
            int n = 0;
            foreach (int ms in delaysMs)
            {
                int wait = ms - (int)start.ElapsedMilliseconds;
                if (wait > 0) Thread.Sleep(wait);
                long at = start.ElapsedMilliseconds;
                try
                {
                    using var bmp = new System.Drawing.Bitmap(region.Width, region.Height);
                    using (var g = System.Drawing.Graphics.FromImage(bmp))
                        g.CopyFromScreen(region.Left, region.Top, 0, 0, bmp.Size,
                            System.Drawing.CopyPixelOperation.SourceCopy);
                    string file = Path.Combine(ShotsDir, $"genio-{tag}-{++n}-{at}ms.png");
                    bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                    Log.Write($"[teste-genio] print {tag} {n} em {at} ms: {file}");
                }
                catch (Exception ex)
                {
                    Log.Write("[teste-genio] print falhou: " + ex.Message);
                }
            }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
        t.Start();
    }

    // ---------------- --teste-soltar ----------------

    public static void RunDrop(Application app)
    {
        var store = new SettingsStore(SettingsStore.DefaultPath);
        var settings = store.Load();
        var dock = new DockWindow(settings, new SettingsStore(Path.Combine(Path.GetTempPath(), "macdock-soltar.json"))) { BenchMode = true };
        dock.Start();

        After(1500, () =>
        {
            var items = dock.BenchItems;
            int pinnedCount = items.Count(i => i.Kind == DockItemKind.Pinned);
            Log.Write($"[teste-soltar] {items.Count} itens, {pinnedCount} fixados: " + string.Join(" ", items.Select(i => KindCode(i.Kind))));
            int ok = 0, total = 0, seenPinned = 0;
            bool afterSeparator = false;

            void Probe(string where, double x, int expected)
            {
                int got = dock.BenchDropIndex(x);
                total++;
                if (got == expected) ok++;
                Log.Write($"[teste-soltar] x={x,7:F1} {where,-28} índice={got,2} esperado={expected,2} {(got == expected ? "ok" : "ERRADO")}");
            }

            if (items.Count > 0) Probe("antes do 1º item", items[0].Left - 20, 0);
            foreach (var it in items)
            {
                double q1 = it.Left + it.Width * 0.25, mid = it.Left + it.Width / 2, q3 = it.Left + it.Width * 0.75;
                switch (it.Kind)
                {
                    case DockItemKind.Pinned when !afterSeparator:
                        Probe($"fixado {seenPinned + 1}, metade esquerda", q1, seenPinned);
                        Probe($"fixado {seenPinned + 1}, metade direita", q3, seenPinned + 1);
                        seenPinned++;
                        break;
                    case DockItemKind.Launchpad:
                        Probe("Launchpad (centro)", mid, seenPinned);
                        break;
                    case DockItemKind.Separator when !afterSeparator:
                        Probe("separador (fim dos fixados)", mid, pinnedCount);
                        afterSeparator = true;
                        break;
                    case DockItemKind.Running:
                        Probe("app aberto (centro)", mid, -1);
                        break;
                    case DockItemKind.Trash:
                        Probe("Lixeira (centro)", mid, -1);
                        Probe("depois da Lixeira", it.Left + it.Width + 30, -1);
                        break;
                }
            }
            Log.Write($"[teste-soltar] posições fixas: {ok}/{total} certas");

            // Varredura com o espaço abrindo (como um arraste real): índices devem só crescer.
            double x0 = items.Count > 0 ? items[0].Left - 10 : 0;
            var sepItem = items.FirstOrDefault(i => i.Kind == DockItemKind.Separator);
            double x1 = sepItem.Width > 0 ? sepItem.Left + sepItem.Width : x0 + 200;
            var seq = new List<int>();
            var clock = Stopwatch.StartNew();
            var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
            timer.Tick += (_, _) =>
            {
                double u = clock.Elapsed.TotalSeconds / 1.6;
                if (u <= 1)
                {
                    dock.BenchDragOver(x0 + (x1 - x0) * u);
                    int idx = dock.BenchDropIndex(x0 + (x1 - x0) * u);
                    if (seq.Count == 0 || seq[^1] != idx) seq.Add(idx);
                    return;
                }
                timer.Stop();
                var gap = dock.BenchGap;
                bool monotonic = seq.Zip(seq.Skip(1)).All(p => p.Second >= p.First);
                Log.Write($"[teste-soltar] varredura com espaço aberto: índices {string.Join("→", seq)} (só crescem: {(monotonic ? "sim" : "NÃO")}); espaço na posição visual {gap.Visual}, largura {gap.Factor:F2} ícone");
                dock.BenchEndDrag();

                // Soltar de verdade (configurações do Dock de teste vão para %TEMP%, não para as reais).
                string folder = Path.Combine(Path.GetTempPath(), "macdock-soltar-teste", "Pasta de teste");
                Directory.CreateDirectory(folder);
                string txt = Path.Combine(Path.GetTempPath(), "macdock-soltar-teste", "nota.txt");
                File.WriteAllText(txt, "teste");
                var firstPinned = dock.BenchItems.FirstOrDefault(i => i.Kind == DockItemKind.Pinned);
                double xDrop = firstPinned.Width > 0 ? firstPinned.Left + firstPinned.Width * 0.75 : x0;
                int before = dock.BenchPinnedNames.Count;
                int at = dock.BenchDropPaths(xDrop, new[] { folder });
                int pos = dock.BenchPinnedNames.ToList().IndexOf("Pasta de teste");
                Log.Write($"[teste-soltar] soltar pasta na metade direita do 1º fixado: índice={at}, posição na lista={pos} (esperado 1), fixados {before}→{dock.BenchPinnedNames.Count}");
                int again = dock.BenchDropPaths(xDrop, new[] { folder });
                Log.Write($"[teste-soltar] soltar a mesma pasta de novo: fixados={dock.BenchPinnedNames.Count} (sem duplicar: {(dock.BenchPinnedNames.Count == before + 1 ? "sim" : "NÃO")})");
                int txtAt = dock.BenchDropPaths(xDrop, new[] { txt });
                Log.Write($"[teste-soltar] soltar .txt: fixados={dock.BenchPinnedNames.Count} (recusado: {(dock.BenchPinnedNames.Count == before + 1 ? "sim" : "NÃO")})");
                var trash = dock.BenchItems.LastOrDefault(i => i.Kind == DockItemKind.Trash);
                int trashAt = dock.BenchDropPaths(trash.Left + trash.Width / 2, new[] { folder });
                Log.Write($"[teste-soltar] soltar na Lixeira: índice={trashAt} (esperado -1)");

                After(600, () =>
                {
                    dock.Shutdown();
                    app.Shutdown();
                });
            };
            timer.Start();
        });
    }

    private static string KindCode(DockItemKind k) => k switch
    {
        DockItemKind.Pinned => "F",
        DockItemKind.Launchpad => "L",
        DockItemKind.Separator => "|",
        DockItemKind.Running => "A",
        _ => "Lx",
    };

    // ---------------- utilidades ----------------

    private static void After(int ms, Action a)
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            a();
        };
        t.Start();
    }

    private static string Fmt(int? v) => v?.ToString() ?? "?";
    private static string R(RECT r) => $"{r.Left},{r.Top},{r.Right},{r.Bottom}";

    private static RECT Union(RECT a, RECT b) => new()
    {
        Left = Math.Min(a.Left, b.Left) - 8,
        Top = Math.Min(a.Top, b.Top) - 8,
        Right = Math.Max(a.Right, b.Right) + 8,
        Bottom = Math.Max(a.Bottom, b.Bottom) + 8,
    };
}
