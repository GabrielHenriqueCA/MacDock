using System.Windows.Media;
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

    /// <summary>Compõe (thread da UI) um ícone extraído em segundo plano para o Launchpad.</summary>
    public ImageSource StoreApp(AppEntry app, IconBitmap? bmp)
    {
        string key = AppKey(app);
        if (_cache.TryGetValue(key, out var c)) return c;
        return _cache[key] = bmp != null ? IconTiles.Compose(bmp, _dark, TileMode.App, LaunchpadCanvas) : Generic(LaunchpadCanvas);
    }

    private static string AppKey(AppEntry app) => "app:" + app.ParsingName;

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
