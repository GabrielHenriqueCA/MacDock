using MacDock.Core.Dock;

namespace MacDock.Core.Tests;

public class MagnificationCurveTests
{
    private const double Icon = 48;

    [Fact]
    public void NoCentro_EscalaMaxima()
    {
        Assert.Equal(1.8, MagnificationCurve.Scale(0, Icon), 6);
    }

    [Theory]
    [InlineData(144)]   // exatamente 3 ícones
    [InlineData(200)]
    [InlineData(-500)]
    public void ForaDoRaio_EscalaUm(double distance)
    {
        Assert.Equal(1.0, MagnificationCurve.Scale(distance, Icon), 6);
    }

    [Fact]
    public void Simetrica()
    {
        for (double d = 0; d < 150; d += 7.3)
            Assert.Equal(MagnificationCurve.Scale(d, Icon), MagnificationCurve.Scale(-d, Icon), 9);
    }

    [Fact]
    public void DecresceComADistancia()
    {
        double previous = double.MaxValue;
        for (double d = 0; d <= 144; d += 1)
        {
            double s = MagnificationCurve.Scale(d, Icon);
            Assert.True(s <= previous + 1e-12, $"escala subiu em d={d}");
            Assert.InRange(s, 1.0, 1.8);
            previous = s;
        }
    }

    [Fact]
    public void MeioDoRaio_MetadeDoGanho()
    {
        Assert.Equal(1.4, MagnificationCurve.Scale(72, Icon), 6);
    }

    [Fact]
    public void AmpliacaoDesligada_SempreUm()
    {
        Assert.Equal(1.0, MagnificationCurve.Scale(0, Icon, maxScale: 1.0));
    }
}

public class DockLayoutTests
{
    private static DockLayoutItem[] Icons(int n) => Enumerable.Range(0, n).Select(_ => new DockLayoutItem(48, true)).ToArray();

    [Fact]
    public void SemCursor_CentralizadoSemAmpliar()
    {
        var r = DockLayout.Compute(Icons(5), centerX: 500, gap: 4, cursorX: null, amount: 1, iconSize: 48);
        Assert.Equal(5 * 48 + 4 * 4, r.Width, 6);
        Assert.Equal(500 - r.Width / 2, r.Left, 6);
        Assert.All(r.Slots, s => Assert.Equal(1.0, s.Scale));
    }

    [Fact]
    public void CursorSobreIcone_AmpliaAoMaximoEAlargaPainel()
    {
        var items = Icons(5);
        var rest = DockLayout.Compute(items, 500, 4, null, 0, 48);
        double center2 = rest.Slots[2].Left + 24;
        var r = DockLayout.Compute(items, 500, 4, center2, 1, 48);

        Assert.Equal(1.8, r.Slots[2].Scale, 6);
        Assert.True(r.Slots[1].Scale > 1 && r.Slots[1].Scale < 1.8);
        Assert.True(r.Width > rest.Width);
        // Simétrico: o ícone central continua centrado sob o cursor.
        Assert.Equal(center2, r.Slots[2].Left + r.Slots[2].Width / 2, 6);
    }

    [Fact]
    public void SeparadorNaoAmplia()
    {
        var items = new[] { new DockLayoutItem(48, true), new DockLayoutItem(14, false), new DockLayoutItem(48, true) };
        var r = DockLayout.Compute(items, 300, 4, 300, 1, 48);
        Assert.Equal(1.0, r.Slots[1].Scale);
        Assert.Equal(14, r.Slots[1].Width, 6);
    }

    [Fact]
    public void AmountZero_IgualAoRepouso()
    {
        var a = DockLayout.Compute(Icons(4), 400, 4, 380, 0, 48);
        var b = DockLayout.Compute(Icons(4), 400, 4, null, 0, 48);
        Assert.Equal(b.Width, a.Width, 6);
        Assert.Equal(b.Left, a.Left, 6);
    }

    [Fact]
    public void SlotsNaoSeSobrepoem()
    {
        var r = DockLayout.Compute(Icons(8), 600, 4, 610, 1, 48);
        for (int i = 1; i < r.Slots.Count; i++)
            Assert.True(r.Slots[i].Left >= r.Slots[i - 1].Left + r.Slots[i - 1].Width - 1e-9);
    }

    [Fact]
    public void ListaVazia()
    {
        var r = DockLayout.Compute(Array.Empty<DockLayoutItem>(), 100, 4, 100, 1, 48);
        Assert.Empty(r.Slots);
        Assert.Equal(0, r.Width);
    }
}
