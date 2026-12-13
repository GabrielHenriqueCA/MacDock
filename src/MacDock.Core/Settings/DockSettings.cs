using System.Text.Json.Serialization;
using MacDock.Core.Windows;

namespace MacDock.Core.Settings;

/// <summary>App fixado no Dock.</summary>
public sealed class PinnedApp
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Nome exibido no balão.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>O que é aberto no clique: .lnk, .exe ou "shell:AppsFolder\AUMID".</summary>
    public string LaunchPath { get; set; } = string.Empty;

    public string? Arguments { get; set; }

    /// <summary>Executável alvo, usado para casar com janelas abertas.</summary>
    public string? ExePath { get; set; }

    /// <summary>AppUserModelID, usado para casar com janelas abertas e resolver ícones de apps da Store.</summary>
    public string? Aumid { get; set; }

    [JsonIgnore]
    public AppIdentity Identity => new(Aumid, ExePath);
}

public sealed class DockSettings
{
    public const double MinIconSize = 24;
    public const double MaxIconSize = 128;

    public int Version { get; set; } = 1;

    public double IconSize { get; set; } = 48;

    public bool Magnification { get; set; } = true;

    public double MaxScale { get; set; } = 1.8;

    public bool AutoHide { get; set; } = false;

    /// <summary>Indica se a lista inicial já foi importada da barra de tarefas.</summary>
    public bool PinnedInitialized { get; set; } = false;

    public List<PinnedApp> Pinned { get; set; } = new();

    public void Normalize()
    {
        if (double.IsNaN(IconSize) || IconSize <= 0) IconSize = 48;
        IconSize = Math.Clamp(IconSize, MinIconSize, MaxIconSize);
        if (double.IsNaN(MaxScale)) MaxScale = 1.8;
        MaxScale = Math.Clamp(MaxScale, 1.0, 3.0);
        Pinned ??= new List<PinnedApp>();
        Pinned.RemoveAll(p => p is null || string.IsNullOrWhiteSpace(p.LaunchPath));
        foreach (var p in Pinned)
        {
            if (string.IsNullOrWhiteSpace(p.Id)) p.Id = Guid.NewGuid().ToString("N");
        }
    }
}
