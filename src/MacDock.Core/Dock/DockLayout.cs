namespace MacDock.Core.Dock;

/// <summary>Item de entrada do layout: largura em repouso e se amplia (separadores não ampliam).</summary>
public readonly record struct DockLayoutItem(double Width, bool Scalable);

/// <summary>Posição calculada de um item: esquerda, largura ampliada e escala aplicada.</summary>
public readonly record struct DockLayoutSlot(double Left, double Width, double Scale);

public sealed record DockLayoutResult(IReadOnlyList<DockLayoutSlot> Slots, double Left, double Width);

/// <summary>
/// Layout horizontal do Dock. As escalas são calculadas sobre as posições de repouso
/// (sem realimentação) e a faixa é deslocada para que o ponto sob o cursor fique parado,
/// como no macOS: o painel cresce para os dois lados.
/// </summary>
public static class DockLayout
{
    public static DockLayoutResult Compute(
        IReadOnlyList<DockLayoutItem> items,
        double centerX,
        double gap,
        double? cursorX,
        double amount,
        double iconSize,
        double maxScale = MagnificationCurve.DefaultMaxScale,
        double radiusIcons = MagnificationCurve.DefaultRadiusIcons)
    {
        int n = items.Count;
        if (n == 0) return new DockLayoutResult(Array.Empty<DockLayoutSlot>(), centerX, 0);

        amount = Math.Clamp(amount, 0, 1);

        double restTotal = gap * (n - 1);
        foreach (var it in items) restTotal += it.Width;
        double restStart = centerX - restTotal / 2.0;

        var restLeft = new double[n];
        var scales = new double[n];
        double x = restStart;
        for (int i = 0; i < n; i++)
        {
            restLeft[i] = x;
            x += items[i].Width + gap;
        }

        double extraLeft = 0;
        for (int i = 0; i < n; i++)
        {
            double s = 1.0;
            var it = items[i];
            if (cursorX.HasValue && it.Scalable && amount > 0 && it.Width > 0)
            {
                double center = restLeft[i] + it.Width / 2.0;
                double raw = MagnificationCurve.Scale(cursorX.Value - center, iconSize, maxScale, radiusIcons);
                s = 1.0 + (raw - 1.0) * amount;
                double extra = it.Width * (s - 1.0);
                double fraction = Math.Clamp((cursorX.Value - restLeft[i]) / it.Width, 0, 1);
                extraLeft += extra * fraction;
            }
            scales[i] = s;
        }

        var slots = new DockLayoutSlot[n];
        double left = restStart - extraLeft;
        x = left;
        for (int i = 0; i < n; i++)
        {
            double w = items[i].Width * scales[i];
            slots[i] = new DockLayoutSlot(x, w, scales[i]);
            x += w + (i < n - 1 ? gap : 0);
        }

        return new DockLayoutResult(slots, left, x - left);
    }
}
