using MacDock.Core.Native;

namespace MacDock.Core.Windows;

/// <summary>Detecta app em tela cheia (vídeo, jogo, apresentação) para o Dock sumir.</summary>
public static class FullscreenDetector
{
    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow", // menu Iniciar, central de ações etc.
        "XamlExplorerHostIslandWindow", "ForegroundStaging",
    };

    /// <summary>
    /// Regra pura: a janela cobre o monitor inteiro, não é do shell e não é só uma janela maximizada.
    /// Sem a faixa reservada, maximizar (ex.: Edge) também cobre o monitor; a diferença é que a janela
    /// maximizada tem barra de título, e vídeo em tela cheia, F11 e jogos não têm.
    /// </summary>
    public static bool IsFullscreen(RECT window, RECT monitor, string className, bool hasCaption = false, bool maximized = false)
    {
        if (ShellClasses.Contains(className)) return false;
        if (monitor.Width <= 0 || monitor.Height <= 0) return false;
        if (maximized && hasCaption) return false;
        return window.Left <= monitor.Left && window.Top <= monitor.Top
            && window.Right >= monitor.Right && window.Bottom >= monitor.Bottom;
    }

    /// <summary>Tela cheia no monitor principal (compatibilidade; o Dock usa a sobrecarga com o monitor dele).</summary>
    public static bool IsForegroundFullscreen(uint ownProcessId) =>
        IsForegroundFullscreen(ownProcessId, User32.MonitorFromPoint(new POINT { X = 0, Y = 0 }, User32.MONITOR_DEFAULTTOPRIMARY));

    /// <param name="dockMonitor">HMONITOR da tela onde o Dock está; tela cheia em outra tela não conta.</param>
    public static bool IsForegroundFullscreen(uint ownProcessId, IntPtr dockMonitor)
    {
        IntPtr fg = User32.GetForegroundWindow();
        if (fg == IntPtr.Zero || !User32.IsWindowVisible(fg) || User32.IsIconic(fg)) return false;
        User32.GetWindowThreadProcessId(fg, out uint pid);
        if (pid == ownProcessId) return false; // o Launchpad do próprio MacDock não esconde o Dock
        if (!User32.GetWindowRect(fg, out RECT wr)) return false;

        IntPtr mon = User32.MonitorFromWindow(fg, User32.MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (!User32.GetMonitorInfoW(mon, ref mi)) return false;

        // Só importa o monitor onde o Dock está.
        if (mon != dockMonitor) return false;
        bool hasCaption = (User32.GetStyle(fg) & User32.WS_CAPTION) == User32.WS_CAPTION;
        return IsFullscreen(wr, mi.rcMonitor, User32.GetClassName(fg), hasCaption, User32.IsZoomed(fg));
    }
}
