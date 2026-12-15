namespace MacDock.Core.Dock;

/// <summary>Retângulo simples (pixels ou DIPs) para a malha do gênio, sem depender do WPF.</summary>
public readonly record struct GenieRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
}

/// <summary>
/// Malha do efeito gênio: a imagem da janela escorre por um funil até o ícone. Em
/// <c>progress</c> = 0 a malha cobre a janela; em 1 cabe no ícone. Duas fases sobrepostas: as laterais
/// se curvam em direção ao ícone (funil) e as linhas descem, as de baixo primeiro. A largura de cada
/// linha depende da altura dela na tela, então tudo que passa pelo funil se estreita junto.
/// </summary>
public static class GenieMesh
{
    /// <summary>Pontos da malha, linha a linha: (rows+1) x (cols+1) pares x,y, de cima para baixo e da esquerda para a direita.</summary>
    public static void Compute(GenieRect window, GenieRect icon, double progress, int rows, int cols, Span<double> xy)
    {
        if (xy.Length < (rows + 1) * (cols + 1) * 2) throw new ArgumentException("buffer pequeno", nameof(xy));
        double p = Math.Clamp(progress, 0, 1);
        double squeeze = Smooth(Math.Clamp(p / 0.4, 0, 1));
        double slide = Math.Clamp((p - 0.12) / 0.88, 0, 1);
        double funnelSpan = icon.Top - window.Top;

        int k = 0;
        for (int r = 0; r <= rows; r++)
        {
            double v = (double)r / rows;
            double q = Smooth(Math.Clamp((slide - 0.4 * (1 - v)) / 0.6, 0, 1));
            double y = Lerp(window.Top + v * window.Height, icon.Top + v * icon.Height, q);

            // Quanto a linha já está "dentro" do funil: pela altura na tela; se o ícone não está abaixo da
            // janela (Dock em cima dela), pelo próprio avanço da linha.
            double f = funnelSpan > 1 ? Math.Clamp((y - window.Top) / funnelSpan, 0, 1) : q;
            double bend = Math.Max(Smooth(f) * squeeze, q * q);
            double left = Lerp(window.Left, icon.Left, bend);
            double right = Lerp(window.Right, icon.Right, bend);

            for (int c = 0; c <= cols; c++)
            {
                double u = (double)c / cols;
                xy[k++] = Lerp(left, right, u);
                xy[k++] = y;
            }
        }
    }

    /// <summary>Curva de tempo (entra e sai suave).</summary>
    public static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
    }

    private static double Smooth(double t) => t * t * (3 - 2 * t);
    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
}
