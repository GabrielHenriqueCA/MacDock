using MacDock.Core.Native;

namespace MacDock.Core.Windows;

/// <summary>
/// Decide quando o Dock deve descer (ocultar automaticamente): a janela da frente invade a área do
/// painel. Área de trabalho, menu Iniciar e o próprio MacDock não contam.
/// </summary>
public static class DockOverlap
{
    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow", "ForegroundStaging",
        "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow",
    };

    /// <summary>Interseção estrita (bordas encostadas não contam).</summary>
    public static bool Intersects(RECT a, RECT b) =>
        a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

    /// <summary>Regra pura: janela comum que cobre parte do painel.</summary>
    public static bool Overlaps(RECT window, RECT panel, string className) =>
        !IgnoredClasses.Contains(className) && window.Width > 0 && window.Height > 0 && Intersects(window, panel);

    public static bool ForegroundOverlaps(RECT panel, uint ownProcessId)
    {
        IntPtr fg = User32.GetForegroundWindow();
        if (fg == IntPtr.Zero || !User32.IsWindowVisible(fg) || User32.IsIconic(fg)) return false;
        User32.GetWindowThreadProcessId(fg, out uint pid);
        if (pid == ownProcessId) return false;
        if (!Dwmapi.TryGetVisibleBounds(fg, out RECT r) && !User32.GetWindowRect(fg, out r)) return false;
        return Overlaps(r, panel, User32.GetClassName(fg));
    }
}
