using System.Runtime.InteropServices;
using MacDock.Core.Native;

namespace MacDock.Core.Windows;

/// <summary>
/// Uma tela, em pixels físicos (coordenadas da área de trabalho virtual; a tela à esquerda do
/// principal tem X negativo). <see cref="DeviceName"/> (ex.: \\.\DISPLAY2) identifica a tela entre
/// mudanças de configuração; o HMONITOR pode mudar quando o Windows refaz o arranjo.
/// </summary>
public readonly record struct ScreenInfo(IntPtr Handle, string DeviceName, RECT Bounds, RECT WorkArea, bool IsPrimary, uint Dpi)
{
    public double Scale => Dpi > 0 ? Dpi / 96.0 : 1.0;

    public bool Contains(int x, int y) => x >= Bounds.Left && x < Bounds.Right && y >= Bounds.Top && y < Bounds.Bottom;

    public override string ToString() =>
        $"{DeviceName} {(IsPrimary ? "(principal) " : string.Empty)}tela={Bounds.Left},{Bounds.Top},{Bounds.Right},{Bounds.Bottom} " +
        $"trabalho={WorkArea.Left},{WorkArea.Top},{WorkArea.Right},{WorkArea.Bottom} dpi={Dpi} ({Scale * 100:F0}%)";
}

/// <summary>Arranjo das telas: enumeração (Win32) e regras puras de borda e posicionamento.</summary>
public static class MonitorLayout
{
    /// <summary>Quantos pixels físicos acima da borda de baixo ainda contam como "empurrando a borda".</summary>
    public const int EdgeZonePx = 2;

    /// <summary>Índice da tela que contém o ponto, ou -1.</summary>
    public static int IndexOf(IReadOnlyList<ScreenInfo> screens, int x, int y)
    {
        for (int i = 0; i < screens.Count; i++)
        {
            if (screens[i].Contains(x, y)) return i;
        }
        return -1;
    }

    /// <summary>Índice da tela principal (ou 0 se nenhuma estiver marcada; -1 sem telas).</summary>
    public static int PrimaryIndex(IReadOnlyList<ScreenInfo> screens)
    {
        for (int i = 0; i < screens.Count; i++)
        {
            if (screens[i].IsPrimary) return i;
        }
        return screens.Count > 0 ? 0 : -1;
    }

    public static int IndexOfDevice(IReadOnlyList<ScreenInfo> screens, string? device)
    {
        if (device == null) return -1;
        for (int i = 0; i < screens.Count; i++)
        {
            if (string.Equals(screens[i].DeviceName, device, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }

    /// <summary>
    /// A borda de baixo da tela <paramref name="index"/> está "exposta" na coluna <paramref name="x"/>:
    /// nenhuma outra tela começa logo abaixo nesse ponto (o cursor pararia ali em vez de atravessar).
    /// </summary>
    public static bool IsBottomEdgeExposed(IReadOnlyList<ScreenInfo> screens, int index, int x)
    {
        int bottom = screens[index].Bounds.Bottom;
        for (int i = 0; i < screens.Count; i++)
        {
            if (i == index) continue;
            RECT b = screens[i].Bounds;
            if (x >= b.Left && x < b.Right && b.Top <= bottom && b.Bottom > bottom) return false;
        }
        return true;
    }

    /// <summary>O cursor está encostado na borda de baixo exposta da tela que o contém; devolve o índice ou -1.</summary>
    public static int BottomEdgeScreenAt(IReadOnlyList<ScreenInfo> screens, int x, int y)
    {
        int i = IndexOf(screens, x, y);
        if (i < 0) return -1;
        if (y < screens[i].Bounds.Bottom - EdgeZonePx) return -1;
        return IsBottomEdgeExposed(screens, i, x) ? i : -1;
    }

    /// <summary>
    /// Retângulo (pixels físicos) de uma janela de <paramref name="widthDip"/> x <paramref name="heightDip"/>
    /// centralizada na base de <paramref name="area"/>, convertida com o DPI da própria tela (não o do
    /// principal), limitada à largura da área.
    /// </summary>
    public static RECT BottomCenter(RECT area, double scale, double widthDip, double heightDip)
    {
        if (scale <= 0 || double.IsNaN(scale)) scale = 1.0;
        int w = Math.Min(area.Width, (int)Math.Ceiling(widthDip * scale));
        int h = (int)Math.Ceiling(heightDip * scale);
        int left = area.Left + (area.Width - w) / 2;
        return new RECT { Left = left, Top = area.Bottom - h, Right = left + w, Bottom = area.Bottom };
    }

    /// <summary>Lista as telas ativas (EnumDisplayMonitors). Chamar só na abertura e quando as telas mudam.</summary>
    public static List<ScreenInfo> Enumerate()
    {
        var list = new List<ScreenInfo>(4);
        User32.MonitorEnumProc proc = (IntPtr hMon, IntPtr _, ref RECT _, IntPtr _) =>
        {
            var mi = new User32.MONITORINFOEX { cbSize = Marshal.SizeOf<User32.MONITORINFOEX>() };
            if (!User32.GetMonitorInfoEx(hMon, ref mi)) return true;
            uint dpi = User32.GetDpiForMonitor(hMon, 0, out uint dx, out _) == 0 && dx > 0 ? dx : 96;
            string name = string.IsNullOrEmpty(mi.szDevice) ? "monitor" + list.Count : mi.szDevice;
            list.Add(new ScreenInfo(hMon, name, mi.rcMonitor, mi.rcWork, (mi.dwFlags & User32.MONITORINFOF_PRIMARY) != 0, dpi));
            return true;
        };
        User32.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, proc, IntPtr.Zero);
        GC.KeepAlive(proc);
        if (list.Count == 0)
        {
            // Sem resposta (sessão remota em transição etc.): usa o principal como única tela.
            IntPtr mon = User32.MonitorFromPoint(new POINT(), User32.MONITOR_DEFAULTTOPRIMARY);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (User32.GetMonitorInfoW(mon, ref mi))
            {
                uint dpi = User32.GetDpiForMonitor(mon, 0, out uint dx, out _) == 0 && dx > 0 ? dx : 96;
                list.Add(new ScreenInfo(mon, "principal", mi.rcMonitor, mi.rcWork, true, dpi));
            }
        }
        return list;
    }
}
