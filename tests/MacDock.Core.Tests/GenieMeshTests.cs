using MacDock.Core.Dock;

namespace MacDock.Core.Tests;

public class GenieMeshTests
{
    private static readonly GenieRect Janela = new(400, 100, 800, 500);
    private static readonly GenieRect Icone = new(940, 1010, 48, 48);

    private static double[] Malha(double p, int rows = 10, int cols = 4)
    {
        var xy = new double[(rows + 1) * (cols + 1) * 2];
        GenieMesh.Compute(Janela, Icone, p, rows, cols, xy);
        return xy;
    }

    [Fact]
    public void Inicio_CobreAJanela_Fim_CabeNoIcone()
    {
        var a = Malha(0);
        Assert.Equal((400.0, 100.0), (a[0], a[1]));
        Assert.Equal((1200.0, 600.0), (a[^2], a[^1]));
        var b = Malha(1);
        Assert.Equal(940, b[0], 6);
        Assert.Equal(1010, b[1], 6);
        Assert.Equal(988, b[^2], 6);
        Assert.Equal(1058, b[^1], 6);
    }

    [Fact]
    public void NoMeio_FunilEstreitaEmBaixoELinhasDescem()
    {
        var m = Malha(0.5);
        int cols = 4, rows = 10;
        double LarguraDaLinha(int r) => m[(r * (cols + 1) + cols) * 2] - m[r * (cols + 1) * 2];
        Assert.True(LarguraDaLinha(rows) < LarguraDaLinha(0)); // embaixo mais estreito que em cima
        Assert.True(m[1] > Janela.Top);                       // topo já desceu
        for (int r = 1; r <= rows; r++)                         // linhas continuam em ordem (sem dobrar)
            Assert.True(m[r * (cols + 1) * 2 + 1] >= m[(r - 1) * (cols + 1) * 2 + 1]);
    }

    [Fact]
    public void Curva_ComecaETerminaNosExtremos()
    {
        Assert.Equal(0, GenieMesh.Ease(0));
        Assert.Equal(1, GenieMesh.Ease(1));
        Assert.Equal(0.5, GenieMesh.Ease(0.5), 6);
        Assert.Equal(1, GenieMesh.Ease(3));
    }
}
