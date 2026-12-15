using System.Reflection;
using System.Text.Json.Serialization;

namespace MacDock.Core.Settings;

/// <summary>
/// Limites e padrões das opções editáveis na tela de Configurações. Lógica pura: a interface só
/// chama estes métodos antes de gravar em <see cref="DockSettings"/>.
/// </summary>
public static class SettingsRules
{
    public const double MinMaxScale = 1.0;
    public const double MaxMaxScale = 3.0;
    public const int MinFps = 30;
    public const int MaxFpsLimit = 1000;

    /// <summary>Limite sugerido quando o usuário liga "Limitar quadros" pela primeira vez.</summary>
    public const int SuggestedFps = 120;

    /// <summary>Campos que "Restaurar padrões" não toca: a lista de fixados e o controle de versão.</summary>
    private static readonly HashSet<string> Preserved = new(StringComparer.Ordinal)
    {
        nameof(DockSettings.Pinned),
        nameof(DockSettings.PinnedInitialized),
        nameof(DockSettings.Version),
    };

    /// <summary>Tamanho dos ícones em DIPs inteiros, entre 24 e 128. NaN ou infinito volta ao padrão.</summary>
    public static double ClampIconSize(double value)
    {
        if (!double.IsFinite(value)) return DockSettings.DefaultIconSize;
        return Math.Clamp(Math.Round(value), DockSettings.MinIconSize, DockSettings.MaxIconSize);
    }

    /// <summary>Escala máxima da ampliação entre 1 e 3, com duas casas (passo de 0,05 no controle).</summary>
    public static double ClampMaxScale(double value)
    {
        if (!double.IsFinite(value)) return new DockSettings().MaxScale;
        return Math.Clamp(Math.Round(value, 2), MinMaxScale, MaxMaxScale);
    }

    /// <summary>0 ou negativo = sem limite (o máximo da tela); senão entre 30 e 1000 quadros por segundo.</summary>
    public static int NormalizeFps(int value) => value <= 0 ? 0 : Math.Clamp(value, MinFps, MaxFpsLimit);

    /// <summary>Texto do limite de quadros para a interface.</summary>
    public static string DescribeFps(int value)
    {
        int fps = NormalizeFps(value);
        return fps == 0 ? "Máximo da tela" : fps + " fps";
    }

    /// <summary>Propriedades gravadas no settings.json que a tela de Configurações pode alterar.</summary>
    public static IReadOnlyList<PropertyInfo> EditableProperties { get; } = typeof(DockSettings)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0)
        .Where(p => p.GetCustomAttribute<JsonIgnoreAttribute>() is null)
        .Where(p => !Preserved.Contains(p.Name))
        .ToArray();

    /// <summary>
    /// Volta todas as opções ao padrão no próprio objeto (quem já tem a referência vê a mudança),
    /// mantendo a lista de fixados, <see cref="DockSettings.PinnedInitialized"/> e a versão.
    /// Devolve os nomes das propriedades que mudaram, para aplicar só o necessário.
    /// </summary>
    public static IReadOnlyList<string> RestoreDefaults(DockSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var defaults = new DockSettings();
        var changed = new List<string>();
        foreach (var p in EditableProperties)
        {
            object? now = p.GetValue(settings);
            object? def = p.GetValue(defaults);
            if (Equals(now, def)) continue;
            p.SetValue(settings, def);
            changed.Add(p.Name);
        }
        return changed;
    }
}
