namespace MacDock.Core.Dock;

/// <summary>
/// Curva de ampliação estilo macOS: cosseno elevado (aproxima uma gaussiana com suporte finito).
/// Escala máxima no centro do cursor, cai suavemente até 1 a uma distância de <c>radiusIcons</c> ícones.
/// </summary>
public static class MagnificationCurve
{
    public const double DefaultMaxScale = 1.8;
    public const double DefaultRadiusIcons = 3.0;

    public static double Scale(double distance, double iconSize, double maxScale = DefaultMaxScale,
        double radiusIcons = DefaultRadiusIcons)
    {
        if (maxScale <= 1.0 || iconSize <= 0 || radiusIcons <= 0) return 1.0;
        double radius = iconSize * radiusIcons;
        double d = Math.Abs(distance);
        if (d >= radius) return 1.0;
        double t = d / radius;
        double falloff = (1.0 + Math.Cos(Math.PI * t)) / 2.0;
        return 1.0 + (maxScale - 1.0) * falloff;
    }
}
