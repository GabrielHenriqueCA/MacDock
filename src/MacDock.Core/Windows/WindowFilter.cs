using MacDock.Core.Native;

namespace MacDock.Core.Windows;

/// <summary>Dados brutos de uma janela de nível superior, sem chamadas ao sistema (testável).</summary>
public sealed record WindowCandidate(
    IntPtr Handle,
    string Title,
    string ClassName,
    bool IsVisible,
    bool IsCloaked,
    long ExStyle,
    IntPtr Owner,
    uint ProcessId);

/// <summary>
/// Regras equivalentes às da barra de tarefas para decidir se uma janela ganha botão.
/// </summary>
public static class WindowFilter
{
    /// <summary>Classes do próprio shell que nunca aparecem na barra.</summary>
    public static readonly IReadOnlySet<string> ExcludedClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Progman",
        "WorkerW",
        "Windows.UI.Core.CoreWindow",
    };

    public static bool ShouldShow(WindowCandidate c, uint ownProcessId = 0)
    {
        if (!c.IsVisible) return false;
        if (c.IsCloaked) return false;
        if (ownProcessId != 0 && c.ProcessId == ownProcessId) return false;
        if (string.IsNullOrWhiteSpace(c.Title)) return false;
        if (ExcludedClasses.Contains(c.ClassName)) return false;

        bool appWindow = (c.ExStyle & User32.WS_EX_APPWINDOW) != 0;
        if (appWindow) return true;

        if ((c.ExStyle & User32.WS_EX_TOOLWINDOW) != 0) return false;
        if (c.Owner != IntPtr.Zero) return false;
        if ((c.ExStyle & User32.WS_EX_NOACTIVATE) != 0) return false;
        return true;
    }
}
