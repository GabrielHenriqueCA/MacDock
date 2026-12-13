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

    private ImageSource Get(string key, TileMode mode, int canvas, Func<IconBitmap?> factory)
    {
        if (_cache.TryGetValue(key, out var cached)) return cached;
        ImageSource result;
        try
        {
            var bmp = factory();
            result = bmp != null ? IconTiles.Compose(bmp, _dark, mode, canvas) : Generic(canvas);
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
