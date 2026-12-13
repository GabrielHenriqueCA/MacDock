namespace MacDock.Core.Icons;

/// <summary>Retângulo em pixels dentro de um <see cref="IconBitmap"/>.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height);

/// <summary>
/// Deixa os ícones uniformes como no macOS: corta a margem transparente e decide se o ícone
/// já é um "bloco" cheio (fica recortado no formato squircle) ou se vai sobre uma placa squircle.
/// </summary>
public static class IconNormalizer
{
    public const byte DefaultAlphaThreshold = 16;

    /// <summary>Menor retângulo que contém os pixels visíveis (alfa acima do limite); null se vazio.</summary>
    public static PixelRect? ContentBounds(IconBitmap bmp, byte alphaThreshold = DefaultAlphaThreshold)
    {
        int minX = bmp.Width, minY = bmp.Height, maxX = -1, maxY = -1;
        for (int y = 0; y < bmp.Height; y++)
        {
            int row = y * bmp.Width * 4;
            for (int x = 0; x < bmp.Width; x++)
            {
                if (bmp.Pixels[row + x * 4 + 3] <= alphaThreshold) continue;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
        }
        if (maxX < 0) return null;
        return new PixelRect(minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    /// <summary>
    /// Verdadeiro se o conteúdo é quase quadrado e opaco perto das bordas (ex.: ícones que já são
    /// um quadrado arredondado). Esses ficam em tamanho cheio; os demais vão sobre uma placa.
    /// </summary>
    public static bool IsFullTile(IconBitmap bmp, PixelRect bounds)
    {
        if (bounds.Width < 8 || bounds.Height < 8) return false;
        double aspect = (double)bounds.Width / bounds.Height;
        if (aspect < 0.92 || aspect > 1.08) return false;

        // Pontos a 6% para dentro no meio de cada borda e a 11% na diagonal de cada canto
        // (dentro de um squircle, fora de um círculo).
        (double fx, double fy)[] samples =
        {
            (0.5, 0.06), (0.5, 0.94), (0.06, 0.5), (0.94, 0.5),
            (0.11, 0.11), (0.89, 0.11), (0.11, 0.89), (0.89, 0.89),
        };
        foreach (var (fx, fy) in samples)
        {
            int x = bounds.X + (int)Math.Round(fx * (bounds.Width - 1));
            int y = bounds.Y + (int)Math.Round(fy * (bounds.Height - 1));
            if (bmp.Pixels[(y * bmp.Width + x) * 4 + 3] < 200) return false;
        }
        return true;
    }

    public static IconBitmap Crop(IconBitmap bmp, PixelRect r)
    {
        var pixels = new byte[r.Width * r.Height * 4];
        for (int y = 0; y < r.Height; y++)
            Buffer.BlockCopy(bmp.Pixels, ((r.Y + y) * bmp.Width + r.X) * 4, pixels, y * r.Width * 4, r.Width * 4);
        return new IconBitmap(r.Width, r.Height, pixels);
    }

    /// <summary>Encaixa (w,h) dentro de um quadrado de lado <paramref name="box"/> mantendo a proporção.</summary>
    public static (double Width, double Height) Fit(int width, int height, double box)
    {
        if (width <= 0 || height <= 0) return (box, box);
        double s = box / Math.Max(width, height);
        return (width * s, height * s);
    }
}
