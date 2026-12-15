using MacDock.Core.Native;

namespace MacDock.Core.MenuBar;

/// <summary>Itens de status do lado direito da barra, da esquerda para a direita.</summary>
public enum StatusItem
{
    Network,
    Volume,
    Battery,
    Clock,
}

/// <summary>Regras de tamanho e posição da barra de menu (em DIPs e pixels físicos).</summary>
public static class MenuBarLayout
{
    /// <summary>Altura da faixa, em DIPs (a do macOS fica entre 24 e 28).</summary>
    public const double HeightDip = 26;

    /// <summary>Espaço fixo à esquerda do nome do app: logo e margens.</summary>
    public const double LeftFixedDip = 52;

    /// <summary>Folga mínima entre o nome do app e os ícones da direita.</summary>
    public const double MiddleGapDip = 24;

    /// <summary>Nome do app nunca fica mais estreito que isto (o resto vira reticências).</summary>
    public const double MinAppNameDip = 60;

    /// <summary>Altura em pixels físicos para a escala do monitor (arredonda para cima: nunca corta texto).</summary>
    public static int HeightPx(double scale)
    {
        if (double.IsNaN(scale) || scale <= 0) scale = 1;
        return (int)Math.Ceiling(HeightDip * scale);
    }

    /// <summary>Faixa no topo do monitor, com a largura toda (pixels físicos).</summary>
    public static RECT BarBounds(RECT monitor, double scale) => new()
    {
        Left = monitor.Left,
        Top = monitor.Top,
        Right = monitor.Right,
        Bottom = monitor.Top + HeightPx(scale),
    };

    /// <summary>Ordem dos ícones da direita; bateria só em máquinas que têm bateria.</summary>
    public static IReadOnlyList<StatusItem> RightItems(bool hasBattery) => hasBattery
        ? new[] { StatusItem.Network, StatusItem.Volume, StatusItem.Battery, StatusItem.Clock }
        : new[] { StatusItem.Network, StatusItem.Volume, StatusItem.Clock };

    /// <summary>Largura máxima do nome do app sem invadir os ícones da direita.</summary>
    public static double AppNameMaxWidth(double barWidthDip, double rightWidthDip)
    {
        double free = barWidthDip - LeftFixedDip - rightWidthDip - MiddleGapDip;
        return Math.Max(MinAppNameDip, free);
    }

    /// <summary>Corta nomes muito longos (alguns apps usam o título inteiro como descrição).</summary>
    public static string FitAppName(string? name, int maxChars = 40)
    {
        string n = (name ?? string.Empty).Trim();
        if (maxChars < 2) maxChars = 2;
        return n.Length <= maxChars ? n : n[..(maxChars - 1)].TrimEnd() + "…";
    }
}
