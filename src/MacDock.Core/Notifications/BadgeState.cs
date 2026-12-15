using System.Globalization;

namespace MacDock.Core.Notifications;

/// <summary>
/// Badge de um ícone do Dock: número (contagem) ou ponto (o app só pediu atenção).
/// Valor imutável; <see cref="None"/> = sem badge.
/// </summary>
public readonly record struct BadgeState(int Count, bool Attention)
{
    /// <summary>Acima disso o badge mostra "99+".</summary>
    public const int MaxShown = 99;

    public static readonly BadgeState None = default;

    public bool IsVisible => Count > 0 || Attention;

    /// <summary>Só o ponto vermelho: pediu atenção e não há contagem.</summary>
    public bool IsDot => Count <= 0 && Attention;

    /// <summary>Texto do badge ("3", "99+") ou null quando é ponto ou não há badge.</summary>
    public string? Text => Count <= 0 ? null
        : Count > MaxShown ? "99+"
        : Count.ToString(CultureInfo.InvariantCulture);

    /// <summary>Chave do visual (mesmo texto = mesmo bitmap): "" sem badge, "•" ponto, senão o texto.</summary>
    public string VisualKey => Text ?? (Attention ? "•" : string.Empty);

    /// <summary>Junta duas fontes ou dois grupos: maior contagem; atenção se qualquer um pedir.</summary>
    public static BadgeState Combine(BadgeState a, BadgeState b) =>
        new(Math.Max(a.Count, b.Count), a.Attention || b.Attention);
}
