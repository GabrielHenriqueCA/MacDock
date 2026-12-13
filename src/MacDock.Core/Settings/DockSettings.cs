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

    public const int CurrentVersion = 4;
    public const double DefaultIconSize = 42;

    public int Version { get; set; } = CurrentVersion;

    public double IconSize { get; set; } = DefaultIconSize;

    /// <summary>Esconde a barra de tarefas do Windows enquanto o MacDock roda (devolve ao sair).</summary>
    public bool HideNativeTaskbar { get; set; } = true;

    /// <summary>
    /// Reserva a faixa do Dock na tela (janelas maximizadas param acima dele). Desligado por padrão:
    /// o Dock flutua sobre a tela, como no macOS, sem a faixa dividida do Windows.
    /// </summary>
    public bool ReserveScreenSpace { get; set; } = false;

    /// <summary>Inicia com o Windows (HKCU\...\Run), quando rodando da pasta instalada.</summary>
    public bool StartWithWindows { get; set; } = true;

    /// <summary>Mostra o ícone do Launchpad (grade de apps).</summary>
    public bool ShowLaunchpad { get; set; } = true;

    /// <summary>Adiciona ao Dock o que for fixado na barra pelo menu Iniciar (pasta User Pinned\TaskBar).</summary>
    public bool SyncTaskbarPins { get; set; } = true;

    public bool Magnification { get; set; } = true;

    public double MaxScale { get; set; } = 1.8;

    /// <summary>Limite de quadros das animações (0 = o máximo que a tela aguentar). Ex.: 120 gasta menos CPU.</summary>
    public int MaxFps { get; set; } = 0;

    /// <summary>
    /// Ocultar automaticamente (opcional): o Dock desce quando a janela da frente invade a área dele e
    /// volta ao encostar o mouse na borda de baixo. Desligado por padrão: o Dock fica sempre visível e
    /// só some em tela cheia (vídeo, jogo).
    /// </summary>
    public bool AutoHide { get; set; } = false;

    /// <summary>Indica se a lista inicial já foi importada da barra de tarefas.</summary>
    public bool PinnedInitialized { get; set; } = false;

    public List<PinnedApp> Pinned { get; set; } = new();

    public void Normalize()
    {
        if (Version < 2)
        {
            // v2: Dock um pouco menor (48 → 42) se o tamanho ainda era o padrão antigo.
            if (Math.Abs(IconSize - 48) < 0.01) IconSize = DefaultIconSize;
            Version = 2;
        }
        if (Version < 3)
        {
            // v3: Dock flutuante (sem faixa reservada) com ocultar automático.
            ReserveScreenSpace = false;
            AutoHide = true;
            Version = 3;
        }
        if (Version < 4)
        {
            // v4: pedido do Gabs: maximizar (ex.: Edge) não esconde o Dock; só tela cheia esconde.
            AutoHide = false;
            ReserveScreenSpace = false;
            Version = 4;
        }
        if (double.IsNaN(IconSize) || IconSize <= 0) IconSize = DefaultIconSize;
        IconSize = Math.Clamp(IconSize, MinIconSize, MaxIconSize);
        if (double.IsNaN(MaxScale)) MaxScale = 1.8;
        MaxScale = Math.Clamp(MaxScale, 1.0, 3.0);
        MaxFps = MaxFps <= 0 ? 0 : Math.Clamp(MaxFps, 30, 1000);
        Pinned ??= new List<PinnedApp>();
        Pinned.RemoveAll(p => p is null || string.IsNullOrWhiteSpace(p.LaunchPath));
        foreach (var p in Pinned)
        {
            if (string.IsNullOrWhiteSpace(p.Id)) p.Id = Guid.NewGuid().ToString("N");
        }
    }
}
