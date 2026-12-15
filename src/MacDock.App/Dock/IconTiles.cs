using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using MacDock.Core.Icons;

namespace MacDock.App.Dock;

internal enum TileMode
{
    /// <summary>Ícone de app: squircle cheio (se já for um bloco) ou sobre placa squircle, como no macOS.</summary>
    App,
    /// <summary>Sem placa (Lixeira): só corta a margem e centraliza num tamanho padrão.</summary>
    Bare,
}

/// <summary>
/// Compõe ícones uniformes estilo macOS: todos com o mesmo formato (squircle de cantos contínuos),
/// mesmo tamanho visual e uma sombra leve. Ícones do Windows que não são um bloco vão sobre uma placa.
/// </summary>
internal static class IconTiles
{
    private const double TileRatio = 0.86;      // lado do squircle / lado da imagem (margem do grid macOS)
    private const double GlyphOnPlate = 0.66;   // tamanho do desenho sobre a placa
    private const double BareRatio = 0.86;

    public static BitmapSource Compose(IconBitmap bmp, bool dark, TileMode mode, int canvas)
    {
        var bounds = IconNormalizer.ContentBounds(bmp);
        IconBitmap content = bounds is PixelRect b ? IconNormalizer.Crop(bmp, b) : bmp;
        bool fullTile = bounds is PixelRect b2 && IconNormalizer.IsFullTile(bmp, b2);
        var src = ToBitmapSource(content);

        return Render(canvas, dc =>
        {
            Rect tile = TileRect(canvas);
            if (mode == TileMode.Bare)
            {
                DrawFitted(dc, src, content, canvas * BareRatio, canvas);
                return;
            }

            Geometry shape = Squircle(tile);
            if (fullTile)
            {
                dc.PushClip(shape);
                dc.DrawImage(src, tile);
                dc.Pop();
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)), canvas / 128.0), shape);
            }
            else
            {
                dc.DrawGeometry(PlateBrush(dark), PlatePen(dark, canvas), shape);
                DrawFitted(dc, src, content, tile.Width * GlyphOnPlate, canvas);
            }
        });
    }

    /// <summary>Ícone do Launchpad: placa com grade 3x3 de quadradinhos coloridos.</summary>
    public static BitmapSource Launchpad(bool dark, int canvas)
    {
        return Render(canvas, dc =>
        {
            Rect tile = TileRect(canvas);
            var plate = new LinearGradientBrush(Color.FromRgb(0x6B, 0x6B, 0x74), Color.FromRgb(0x3A, 0x3A, 0x42), 90);
            dc.DrawGeometry(plate, PlatePen(true, canvas), Squircle(tile));
            Color[] colors =
            {
                Color.FromRgb(0xFF, 0x5F, 0x57), Color.FromRgb(0xFF, 0xBD, 0x2E), Color.FromRgb(0x28, 0xC8, 0x40),
                Color.FromRgb(0x0A, 0x84, 0xFF), Color.FromRgb(0xBF, 0x5A, 0xF2), Color.FromRgb(0xFF, 0x37, 0x5F),
                Color.FromRgb(0x64, 0xD2, 0xFF), Color.FromRgb(0xFF, 0x9F, 0x0A), Color.FromRgb(0x30, 0xD1, 0x58),
            };
            double cell = tile.Width * 0.19, gap = tile.Width * 0.075;
            double start = tile.X + (tile.Width - (cell * 3 + gap * 2)) / 2;
            for (int i = 0; i < 9; i++)
            {
                var r = new Rect(start + (i % 3) * (cell + gap), start - tile.X + tile.Y + (i / 3) * (cell + gap), cell, cell);
                dc.DrawRoundedRectangle(new SolidColorBrush(colors[i]), null, r, cell * 0.28, cell * 0.28);
            }
        });
    }

    /// <summary>Ícone genérico (quando o sistema não devolve nada).</summary>
    public static BitmapSource Generic(bool dark, int canvas)
        => Render(canvas, dc => dc.DrawGeometry(PlateBrush(dark), PlatePen(dark, canvas), Squircle(TileRect(canvas))));

    private static Rect TileRect(int canvas)
    {
        double side = canvas * TileRatio;
        double off = (canvas - side) / 2;
        return new Rect(off, off, side, side);
    }

    private static void DrawFitted(DrawingContext dc, BitmapSource src, IconBitmap content, double box, int canvas)
    {
        var (w, h) = IconNormalizer.Fit(content.Width, content.Height, box);
        dc.DrawImage(src, new Rect((canvas - w) / 2, (canvas - h) / 2, w, h));
    }

    private static Brush PlateBrush(bool dark) => dark
        ? new LinearGradientBrush(Color.FromRgb(0x4A, 0x4A, 0x50), Color.FromRgb(0x2A, 0x2A, 0x2F), 90)
        : new LinearGradientBrush(Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xE6, 0xE6, 0xEB), 90);

    private static Pen PlatePen(bool dark, int canvas) => new(
        new SolidColorBrush(dark ? Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1F, 0x00, 0x00, 0x00)),
        canvas / 128.0);

    private static BitmapSource Render(int canvas, Action<DrawingContext> draw)
    {
        var dv = new DrawingVisual
        {
            Effect = new DropShadowEffect
            {
                BlurRadius = canvas * 0.05,
                ShadowDepth = canvas * 0.012,
                Direction = 270,
                Opacity = 0.32,
                Color = Colors.Black,
            },
        };
        RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
        using (var dc = dv.RenderOpen()) draw(dc);
        var rtb = new RenderTargetBitmap(canvas, canvas, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>Margem transparente em volta do badge (para a sombra), em fração da altura.</summary>
    public const double BadgeMargin = 0.18;

    /// <summary>
    /// Badge vermelho estilo macOS: pílula com o número (ou círculo sem texto = ponto de atenção).
    /// Desenhado uma vez por texto e tamanho; quem chama guarda em cache e só escala pelo transform.
    /// O bitmap tem <see cref="BadgeMargin"/> × altura de margem em volta.
    /// </summary>
    public static BitmapSource Badge(string? text, int heightPx)
    {
        double h = Math.Max(4, heightPx);
        double margin = Math.Ceiling(h * BadgeMargin);
        Geometry? glyphs = null;
        double w = h;
        if (!string.IsNullOrEmpty(text))
        {
            var face = new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            var ft = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                face, h * 0.66, Brushes.White, 1.0);
            glyphs = ft.BuildGeometry(new Point(0, 0));
            w = Math.Max(h, Math.Ceiling(ft.WidthIncludingTrailingWhitespace + h * 0.62));
        }

        int pw = (int)Math.Ceiling(w + margin * 2), ph = (int)Math.Ceiling(h + margin * 2);
        var pill = new Rect(margin, margin, w, h);
        var dv = new DrawingVisual
        {
            Effect = new DropShadowEffect { BlurRadius = h * 0.16, ShadowDepth = h * 0.05, Direction = 270, Opacity = 0.35, Color = Colors.Black },
        };
        using (var dc = dv.RenderOpen())
        {
            var fill = new LinearGradientBrush(Color.FromRgb(0xFF, 0x52, 0x47), Color.FromRgb(0xE8, 0x2A, 0x20), 90);
            dc.DrawRoundedRectangle(fill, new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x00, 0x00)), Math.Max(0.6, h / 40)),
                pill, h / 2, h / 2);
            if (glyphs != null)
            {
                Rect gb = glyphs.Bounds;
                // Centra pelo desenho real dos algarismos (a caixa da fonte deixa o texto baixo).
                glyphs.Transform = new TranslateTransform(pill.X + (pill.Width - gb.Width) / 2 - gb.X,
                                                          pill.Y + (pill.Height - gb.Height) / 2 - gb.Y);
                dc.DrawGeometry(Brushes.White, null, glyphs);
            }
        }
        var rtb = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    public static BitmapSource ToBitmapSource(IconBitmap bmp)
    {
        var src = BitmapSource.Create(bmp.Width, bmp.Height, 96, 96, PixelFormats.Pbgra32, null, bmp.Pixels, bmp.Width * 4);
        src.Freeze();
        return src;
    }

    // Concorrente: ícones do Launchpad são compostos em várias threads de fundo.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Rect, Geometry> SquircleCache = new();

    /// <summary>Superelipse (n = 5), aproximação dos cantos contínuos dos ícones do macOS.</summary>
    public static Geometry Squircle(Rect r)
    {
        if (SquircleCache.TryGetValue(r, out var cached)) return cached;
        const double n = 5;
        const int steps = 160;
        double a = r.Width / 2, b = r.Height / 2, cx = r.X + a, cy = r.Y + b;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            for (int i = 0; i < steps; i++)
            {
                double t = 2 * Math.PI * i / steps;
                double c = Math.Cos(t), s = Math.Sin(t);
                var p = new Point(cx + a * Math.Sign(c) * Math.Pow(Math.Abs(c), 2 / n),
                                  cy + b * Math.Sign(s) * Math.Pow(Math.Abs(s), 2 / n));
                if (i == 0) ctx.BeginFigure(p, true, true);
                else ctx.LineTo(p, true, true);
            }
        }
        geo.Freeze();
        return SquircleCache.GetOrAdd(r, geo);
    }
}
