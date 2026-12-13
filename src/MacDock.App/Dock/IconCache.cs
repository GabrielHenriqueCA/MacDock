using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MacDock.Core.Icons;
using MacDock.Core.Settings;
using MacDock.Core.Windows;

namespace MacDock.App.Dock;

/// <summary>Converte ícones do Core em ImageSource do WPF e guarda em cache.</summary>
internal sealed class IconCache
{
    private readonly Dictionary<string, ImageSource> _cache = new(StringComparer.OrdinalIgnoreCase);
    private ImageSource? _fallback;

    public ImageSource ForPinned(PinnedApp app)
        => Get("pin:" + app.LaunchPath, () =>
            IconExtractor.FromShellPath(app.LaunchPath)
            ?? (app.Aumid != null ? IconExtractor.FromAumid(app.Aumid) : null)
            ?? (app.ExePath != null ? IconExtractor.FromShellPath(app.ExePath) : null));

    public ImageSource ForGroup(AppGroup group)
    {
        var id = group.Identity;
        return Get("grp:" + id.Key, () =>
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
        => Get(full ? "trash:full" : "trash:empty", () => IconExtractor.RecycleBin(full));

    private ImageSource Get(string key, Func<IconBitmap?> factory)
    {
        if (_cache.TryGetValue(key, out var cached)) return cached;
        ImageSource result;
        try
        {
            var bmp = factory();
            result = bmp != null ? ToBitmapSource(bmp) : Fallback();
        }
        catch (Exception ex)
        {
            Log.Write($"Falha ao extrair ícone {key}: {ex.Message}");
            result = Fallback();
        }
        _cache[key] = result;
        return result;
    }

    private static BitmapSource ToBitmapSource(IconBitmap bmp)
    {
        var src = BitmapSource.Create(bmp.Width, bmp.Height, 96, 96, PixelFormats.Pbgra32, null, bmp.Pixels, bmp.Width * 4);
        src.Freeze();
        return src;
    }

    /// <summary>Ícone genérico: quadrado arredondado cinza.</summary>
    private ImageSource Fallback()
    {
        if (_fallback != null) return _fallback;
        var geo = new RectangleGeometry(new Rect(0, 0, 100, 100), 22, 22);
        var brush = new LinearGradientBrush(Color.FromRgb(0x9A, 0x9A, 0xA0), Color.FromRgb(0x5E, 0x5E, 0x66), 90);
        var drawing = new GeometryDrawing(brush, null, geo);
        var img = new DrawingImage(drawing);
        img.Freeze();
        _fallback = img;
        return img;
    }
}
