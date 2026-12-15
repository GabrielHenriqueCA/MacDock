using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using MacDock.Core.Dock;
using MacDock.Core.Settings;
using MacDock.Core.Windows;

namespace MacDock.App.Dock;

/// <summary>Um item visual do Dock (app fixado, app aberto, separador ou Lixeira) e seu estado de animação.</summary>
internal sealed class DockItem
{
    public DockItem(string key, DockItemKind kind)
    {
        Key = key;
        Kind = kind;
    }

    public string Key { get; }
    public DockItemKind Kind { get; }

    public PinnedApp? Pinned { get; set; }
    public List<AppGroup> Groups { get; set; } = new();

    public Image? Image { get; set; }
    public Ellipse? Dot { get; set; }
    public Rectangle? Line { get; set; }
    /// <summary>Posição e escala do ícone num só transform (sem passar pelo layout do WPF).</summary>
    public MatrixTransform? Placement { get; set; }
    /// <summary>Badge de notificação (criado só quando aparece; usa o mesmo Placement do ícone, ver DockWindow.Badges.cs).</summary>
    public Image? Badge { get; set; }
    public MacDock.Core.Notifications.BadgeState BadgeShown { get; set; }

    // Layout do último quadro (DIPs da janela).
    public double LayoutLeft { get; set; }
    public double LayoutWidth { get; set; }
    public double LayoutScale { get; set; } = 1;
    public double IconTop { get; set; }
    public double IconSize { get; set; }

    /// <summary>1 = ocupa espaço normal; anima até 0 quando é arrastado para fora.</summary>
    public double SlotFactor { get; set; } = 1;

    // Pulo ao abrir.
    public DateTime? BounceStart { get; set; }
    public bool BounceStopRequested { get; set; }
    public double BounceLastPhase { get; set; }

    // Efeito sumindo ao remover.
    public bool Removing { get; set; }
    public DateTime RemoveStart { get; set; }
    public System.Windows.Point RemoveCenter { get; set; }
    public double RemoveSize { get; set; }

    public bool IsSeparator => Kind == DockItemKind.Separator;
    public bool IsApp => Kind is DockItemKind.Pinned or DockItemKind.Running;

    public IEnumerable<WindowInfo> Windows => Groups.SelectMany(g => g.Windows);
    public bool IsRunning => Groups.Any(g => g.Windows.Count > 0);
    public AppGroup? PrimaryGroup => Groups.FirstOrDefault();

    public string DisplayName => Kind switch
    {
        DockItemKind.Trash => "Lixeira",
        DockItemKind.Launchpad => "Launchpad",
        DockItemKind.Pinned => Pinned?.Name ?? PrimaryGroup?.DisplayName ?? string.Empty,
        _ => PrimaryGroup?.DisplayName ?? string.Empty,
    };

    /// <summary>Caminho para "Mostrar no Explorer".</summary>
    public string? RevealPath
    {
        get
        {
            string? exe = PrimaryGroup?.Identity.ExePath ?? Pinned?.ExePath;
            if (!string.IsNullOrEmpty(exe) && !AppIdentity.IsHostExecutable(exe) && File.Exists(exe)) return exe;
            if (Pinned != null && File.Exists(Pinned.LaunchPath)) return Pinned.LaunchPath;
            return null;
        }
    }
}
