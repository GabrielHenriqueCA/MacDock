using MacDock.Core.Dock;
using MacDock.Core.Icons;
using MacDock.Core.Native;
using MacDock.Core.Settings;
using MacDock.Core.Shell;
using MacDock.Core.Windows;

namespace MacDock.Core.Tests;

public class IconNormalizerTests
{
    /// <summary>Bitmap falso 100x100 com um retângulo opaco (ou círculo) desenhado.</summary>
    private static IconBitmap Draw(Func<int, int, bool> opaque, int size = 100)
    {
        var px = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                if (opaque(x, y)) px[(y * size + x) * 4 + 3] = 255;
        return new IconBitmap(size, size, px);
    }

    [Fact]
    public void Limites_CortaMargemTransparente()
    {
        var bmp = Draw((x, y) => x >= 20 && x < 70 && y >= 10 && y < 90);
        Assert.Equal(new PixelRect(20, 10, 50, 80), IconNormalizer.ContentBounds(bmp));
    }

    [Fact]
    public void Limites_ImagemVazia_Null() => Assert.Null(IconNormalizer.ContentBounds(Draw((_, _) => false)));

    [Fact]
    public void QuadradoCheio_EhBloco()
    {
        var bmp = Draw((x, y) => x >= 10 && x < 90 && y >= 10 && y < 90);
        Assert.True(IconNormalizer.IsFullTile(bmp, IconNormalizer.ContentBounds(bmp)!.Value));
    }

    [Fact]
    public void Circulo_NaoEhBloco_VaiParaPlaca()
    {
        var bmp = Draw((x, y) => (x - 50) * (x - 50) + (y - 50) * (y - 50) <= 40 * 40);
        Assert.False(IconNormalizer.IsFullTile(bmp, IconNormalizer.ContentBounds(bmp)!.Value));
    }

    [Fact]
    public void Retangulo_NaoEhBloco()
    {
        var bmp = Draw((x, y) => y >= 30 && y < 70);
        Assert.False(IconNormalizer.IsFullTile(bmp, IconNormalizer.ContentBounds(bmp)!.Value));
    }

    [Fact]
    public void Crop_CopiaRegiao()
    {
        var bmp = Draw((x, y) => x == 5 && y == 7);
        var c = IconNormalizer.Crop(bmp, new PixelRect(5, 7, 2, 2));
        Assert.Equal(2, c.Width);
        Assert.Equal(255, c.Pixels[3]);
        Assert.Equal(0, c.Pixels[7]);
    }

    [Theory]
    [InlineData(200, 100, 64, 64, 32)]
    [InlineData(50, 100, 64, 32, 64)]
    public void Fit_MantemProporcao(int w, int h, double box, double ew, double eh)
    {
        var (fw, fh) = IconNormalizer.Fit(w, h, box);
        Assert.Equal(ew, fw, 6);
        Assert.Equal(eh, fh, 6);
    }
}
