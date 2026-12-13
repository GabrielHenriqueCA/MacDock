using System.Windows.Media;
using System.Windows.Media.Imaging;
using MacDock.Core.Icons;
using MacDock.Core.Settings;
using MacDock.Core.Shell;
using MacDock.Core.Windows;

namespace MacDock.App.Dock;

/// <summary>Extrai, uniformiza (placa squircle) e guarda em cache os ícones do Dock e do Launchpad.</summary>
internal sealed class IconCache
{
    private readonly Dictionary<string, ImageSource> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool _dark;
    private readonly int _canvas;

    /// <param name="canvas">Lado em pixels da imagem final (128 basta para 42 px × 1,8 em 100–150% de escala).</param>
    public IconCache(bool dark, int canvas)
    {
        _dark = dark;
        _canvas = canvas;
    }

    public const int LaunchpadCanvas = 128;

    public ImageSource ForPinned(PinnedApp app)
        => Get("pin:" + app.LaunchPath, TileMode.App, _canvas, () =>
            IconExtractor.FromShellPath(app.LaunchPath)
            ?? (app.Aumid != null ? IconExtractor.FromAumid(app.Aumid) : null)
            ?? (app.ExePath != null ? IconExtractor.FromShellPath(app.ExePath) : null));

    public ImageSource ForGroup(AppGroup group)
    {
        var id = group.Identity;
        return Get("grp:" + id.Key, TileMode.App, _canvas, () =>
        {
            bool preferAumid = group.IsPackaged || AppIdentity.IsHostExecutable(id.ExePath) || string.IsNullOrEmpty(id.ExePath);
            IconBitmap? bmp = null;
            if (preferAumid && id.Aumid != null) bmp = IconExtractor.FromAumid(id.Aumid);
            if (bmp == null && !string.IsNullOrEmpty(id.ExePath)) bmp = IconExtractor.FromShellPath(id.ExePath);
            if (bmp == null && id.Aumid != null) bmp = IconExtractor.FromAumid(id.Aumid);
            return bmp;
        });
    }

    public ImageSource RecycleBin(bool full)
        => Get(full ? "trash:full" : "trash:empty", TileMode.Bare, _canvas, () => IconExtractor.RecycleBin(full));

    public ImageSource Launchpad()
    {
        if (_cache.TryGetValue("launchpad", out var c)) return c;
        return _cache["launchpad"] = IconTiles.Launchpad(_dark, _canvas);
    }

    /// <summary>Ícone do Launchpad já pronto, se estiver em cache.</summary>
    public ImageSource? TryGetApp(AppEntry app) => _cache.TryGetValue(AppKey(app), out var c) ? c : null;

    private static string AppKey(AppEntry app) => "app:" + app.ParsingName;

    // ---- Ícones do Launchpad: cache em disco + várias threads ----

    private static readonly string DiskFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacDock", "icones", "launchpad");

    /// <summary>
    /// Carrega os ícones dos apps em até 4 threads STA, na ordem dada (página 1 primeiro). Cada ícone
    /// vem do PNG em disco (~1 ms) ou é extraído e composto uma vez e salvo. <paramref name="ready"/>
    /// roda na thread da UI conforme cada um fica pronto.
    /// </summary>
    public void LoadAppsInBackground(IReadOnlyList<AppEntry> apps, Action<AppEntry, ImageSource> ready, Action done)
    {
        var pending = apps.Where(a => !_cache.ContainsKey(AppKey(a))).ToList();
        if (pending.Count == 0)
        {
            done();
            return;
        }
        var queue = new System.Collections.Concurrent.ConcurrentQueue<AppEntry>(pending);
        var used = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        bool dark = _dark;
        int workers = Math.Clamp(Environment.ProcessorCount / 2, 2, 4);
        int remaining = workers;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int fromDisk = 0;

        for (int i = 0; i < workers; i++)
        {
            var t = new Thread(() =>
            {
                while (queue.TryDequeue(out var app))
                {
                    string path = DiskPath(app, dark);
                    used[Path.GetFileName(path)] = true;
                    var img = LoadOrBuild(app, dark, path, out bool disk);
                    if (disk) Interlocked.Increment(ref fromDisk);
                    dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
                    {
                        ImageSource src = img ?? Generic(LaunchpadCanvas);
                        _cache[AppKey(app)] = src;
                        ready(app, src);
                    });
                }
                if (Interlocked.Decrement(ref remaining) != 0) return;
                Log.Write($"Ícones do Launchpad: {pending.Count} em {sw.ElapsedMilliseconds} ms ({fromDisk} do cache em disco, {workers} threads)");
                if (pending.Count == apps.Count) PruneDisk(used.Keys);
                dispatcher.BeginInvoke(done);
            })
            { IsBackground = true, Name = "MacDock ícones do Launchpad", Priority = ThreadPriority.BelowNormal };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }
    }

    private static BitmapSource? LoadOrBuild(AppEntry app, bool dark, string path, out bool fromDisk)
    {
        fromDisk = false;
        try
        {
            if (File.Exists(path))
            {
                using var fs = File.OpenRead(path);
                var frame = new PngBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                frame.Freeze();
                fromDisk = true;
                return frame;
            }
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException)
        {
        }

        IconBitmap? bmp = null;
        try
        {
            bmp = IconExtractor.FromShellPath(app.LaunchPath, LaunchpadCanvas);
        }
        catch (Exception)
        {
        }
        if (bmp == null) return null;

        var composed = IconTiles.Compose(bmp, dark, TileMode.App, LaunchpadCanvas);
        try
        {
            Directory.CreateDirectory(DiskFolder);
            string tmp = path + "." + Environment.CurrentManagedThreadId + ".tmp";
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(composed));
            using (var fs = File.Create(tmp)) enc.Save(fs);
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return composed;
    }

    /// <summary>Nome do PNG: muda quando o app é atualizado (data do .exe) ou o tema muda.</summary>
    private static string DiskPath(AppEntry app, bool dark)
    {
        string stamp = string.Empty;
        string? t = app.TargetPath;
        if (t != null && t.Length > 2 && t[1] == ':')
        {
            try
            {
                stamp = File.GetLastWriteTimeUtc(t).Ticks.ToString();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
            }
        }
        string raw = $"v1|{app.ParsingName}|{t}|{stamp}|{(dark ? "d" : "l")}|{LaunchpadCanvas}";
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(raw)));
        return Path.Combine(DiskFolder, hash + ".png");
    }

    /// <summary>Apaga PNGs de apps desinstalados ou de versões antigas (só quando a lista inteira foi carregada).</summary>
    private static void PruneDisk(IEnumerable<string> keep)
    {
        try
        {
            var set = new HashSet<string>(keep, StringComparer.OrdinalIgnoreCase);
            if (!Directory.Exists(DiskFolder)) return;
            foreach (var f in Directory.EnumerateFiles(DiskFolder, "*.png"))
                if (!set.Contains(Path.GetFileName(f))) File.Delete(f);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    // ---- Extração em segundo plano (não trava a animação quando um app abre) ----

    private readonly Dictionary<string, List<Action<ImageSource>>> _waiting = new(StringComparer.OrdinalIgnoreCase);
    private static readonly System.Collections.Concurrent.BlockingCollection<Action> Queue = new();
    private static Thread? _worker;

    /// <summary>Ícone do fixado: devolve do cache ou null e chama <paramref name="ready"/> quando pronto.</summary>
    public ImageSource? ForPinnedAsync(PinnedApp app, Action<ImageSource> ready)
        => GetAsync("pin:" + app.LaunchPath, TileMode.App, () =>
            IconExtractor.FromShellPath(app.LaunchPath)
            ?? (app.Aumid != null ? IconExtractor.FromAumid(app.Aumid) : null)
            ?? (app.ExePath != null ? IconExtractor.FromShellPath(app.ExePath) : null), ready);

    public ImageSource? ForGroupAsync(AppGroup group, Action<ImageSource> ready)
    {
        var id = group.Identity;
        bool packaged = group.IsPackaged;
        return GetAsync("grp:" + id.Key, TileMode.App, () =>
        {
            bool preferAumid = packaged || AppIdentity.IsHostExecutable(id.ExePath) || string.IsNullOrEmpty(id.ExePath);
            IconBitmap? bmp = null;
            if (preferAumid && id.Aumid != null) bmp = IconExtractor.FromAumid(id.Aumid);
            if (bmp == null && !string.IsNullOrEmpty(id.ExePath)) bmp = IconExtractor.FromShellPath(id.ExePath);
            if (bmp == null && id.Aumid != null) bmp = IconExtractor.FromAumid(id.Aumid);
            return bmp;
        }, ready);
    }

    private ImageSource? GetAsync(string key, TileMode mode, Func<IconBitmap?> factory, Action<ImageSource> ready)
    {
        if (_cache.TryGetValue(key, out var cached)) return cached;
        if (_waiting.TryGetValue(key, out var list))
        {
            list.Add(ready);
            return null;
        }
        _waiting[key] = new List<Action<ImageSource>> { ready };
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        EnsureWorker();
        Queue.Add(() =>
        {
            IconBitmap? bmp = null;
            try
            {
                bmp = factory(); // COM/Shell: thread STA própria
            }
            catch (Exception ex)
            {
                Log.Write($"Falha ao extrair ícone {key}: {ex.Message}");
            }
            dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
            {
                ImageSource img;
                try
                {
                    img = bmp != null ? IconTiles.Compose(bmp, _dark, mode, _canvas) : Generic(_canvas);
                }
                catch (Exception ex)
                {
                    Log.Write($"Falha ao compor ícone {key}: {ex.Message}");
                    img = Generic(_canvas);
                }
                _cache[key] = img;
                if (_waiting.Remove(key, out var waiters))
                    foreach (var w in waiters) w(img);
            });
        });
        return null;
    }

    private static void EnsureWorker()
    {
        if (_worker != null) return;
        _worker = new Thread(() =>
        {
            foreach (var job in Queue.GetConsumingEnumerable()) job();
        })
        { IsBackground = true, Name = "MacDock ícones", Priority = ThreadPriority.BelowNormal };
        _worker.SetApartmentState(ApartmentState.STA);
        _worker.Start();
    }

    private ImageSource Get(string key, TileMode mode, int canvas, Func<IconBitmap?> factory)
    {
        if (_cache.TryGetValue(key, out var cached)) return cached;
        ImageSource result;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var bmp = factory();
            long tExtract = sw.ElapsedMilliseconds;
            result = bmp != null ? IconTiles.Compose(bmp, _dark, mode, canvas) : Generic(canvas);
            if (sw.ElapsedMilliseconds > 15) Log.Write($"[icone] {key}: extrair {tExtract} ms, compor {sw.ElapsedMilliseconds - tExtract} ms");
        }
        catch (Exception ex)
        {
            Log.Write($"Falha ao extrair ícone {key}: {ex.Message}");
            result = Generic(canvas);
        }
        _cache[key] = result;
        return result;
    }

    private ImageSource Generic(int canvas)
    {
        string key = "generic:" + canvas;
        if (_cache.TryGetValue(key, out var c)) return c;
        return _cache[key] = IconTiles.Generic(_dark, canvas);
    }
}
