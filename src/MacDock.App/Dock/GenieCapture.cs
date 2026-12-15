using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MacDock.Core.Native;

namespace MacDock.App.Dock;

/// <summary>Imagem de uma janela para o efeito gênio, com o retângulo visível (pixels físicos).</summary>
internal sealed record GenieShot(BitmapSource Image, RECT Visible, RECT Window, DateTime At);

/// <summary>
/// Captura a janela antes de minimizar: PrintWindow com PW_RENDERFULLCONTENT (pega a janela mesmo
/// coberta pelo Dock ou por outra janela topmost), recortada ao retângulo visível do DWM; se falhar,
/// BitBlt do retângulo visível da tela.
/// </summary>
internal static class GenieCapture
{
    private const uint PW_RENDERFULLCONTENT = 0x2;

    public static GenieShot? Capture(IntPtr hwnd)
    {
        if (!User32.IsWindow(hwnd) || User32.IsIconic(hwnd) || !User32.GetWindowRect(hwnd, out RECT wr)) return null;
        if (!Dwmapi.TryGetVisibleBounds(hwnd, out RECT vis) || vis.Width <= 0) vis = wr;
        int w = wr.Width, h = wr.Height;
        if (w <= 0 || h <= 0 || w > 16384 || h > 16384) return null;

        IntPtr screen = User32.GetDC(IntPtr.Zero);
        IntPtr mem = GenieNative.CreateCompatibleDC(screen);
        var bmi = new GenieNative.BITMAPINFO
        {
            biSize = Marshal.SizeOf<GenieNative.BITMAPINFO>(),
            biWidth = w,
            biHeight = -h, // de cima para baixo
            biPlanes = 1,
            biBitCount = 32,
        };
        IntPtr dib = GenieNative.CreateDIBSection(screen, ref bmi, 0, out IntPtr bits, IntPtr.Zero, 0);
        IntPtr old = GenieNative.SelectObject(mem, dib);
        try
        {
            bool ok = GenieNative.PrintWindow(hwnd, mem, PW_RENDERFULLCONTENT);
            if (!ok)
            {
                // Recurso: cópia da tela (pode incluir o que estiver por cima).
                GenieNative.BitBlt(mem, 0, 0, w, h, screen, wr.Left, wr.Top, 0x00CC0020 /* SRCCOPY */);
            }

            // Recorte ao retângulo visível (sem as bordas invisíveis de redimensionar).
            int ox = Math.Clamp(vis.Left - wr.Left, 0, w - 1), oy = Math.Clamp(vis.Top - wr.Top, 0, h - 1);
            int cw = Math.Clamp(vis.Width, 1, w - ox), ch = Math.Clamp(vis.Height, 1, h - oy);
            var pixels = new int[cw * ch];
            for (int y = 0; y < ch; y++)
                Marshal.Copy(bits + ((oy + y) * w + ox) * 4, pixels, y * cw, cw);

            // Janela é opaca: alfa 255 (PrintWindow devolve alfa indefinido). Cantos arredondados do
            // Windows 11 ficam transparentes, exceto em janela maximizada.
            for (int i = 0; i < pixels.Length; i++) pixels[i] |= unchecked((int)0xFF000000);
            if (!User32.IsZoomed(hwnd)) RoundCorners(pixels, cw, ch, (int)Math.Round(8 * DpiScale(hwnd)));

            var img = BitmapSource.Create(cw, ch, 96, 96, PixelFormats.Bgra32, null, pixels, cw * 4);
            img.Freeze();
            var visRect = new RECT { Left = wr.Left + ox, Top = wr.Top + oy, Right = wr.Left + ox + cw, Bottom = wr.Top + oy + ch };
            return new GenieShot(img, visRect, wr, DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException or ExternalException)
        {
            Log.Write("Gênio: falha ao capturar a janela: " + ex.Message);
            return null;
        }
        finally
        {
            GenieNative.SelectObject(mem, old);
            GenieNative.DeleteObject(dib);
            GenieNative.DeleteDC(mem);
            User32.ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>Cópia reduzida (lado maior até <paramref name="maxSide"/>) para guardar até a janela voltar.</summary>
    public static GenieShot Shrink(GenieShot shot, int maxSide = 1280)
    {
        int w = shot.Image.PixelWidth, h = shot.Image.PixelHeight;
        if (Math.Max(w, h) <= maxSide) return shot;
        double k = (double)maxSide / Math.Max(w, h);
        var scaled = new TransformedBitmap(shot.Image, new ScaleTransform(k, k));
        var copy = new WriteableBitmap(scaled); // materializa (não guarda o original)
        copy.Freeze();
        return shot with { Image = copy };
    }

    private static double DpiScale(IntPtr hwnd)
    {
        uint dpi = GenieNative.GetDpiForWindow(hwnd);
        return dpi > 0 ? dpi / 96.0 : 1.0;
    }

    private static void RoundCorners(int[] px, int w, int h, int r)
    {
        if (r <= 0 || w < r * 2 || h < r * 2) return;
        for (int y = 0; y < r; y++)
        {
            for (int x = 0; x < r; x++)
            {
                double dx = r - x - 0.5, dy = r - y - 0.5;
                double d = Math.Sqrt(dx * dx + dy * dy);
                if (d <= r - 1) continue;
                double a = Math.Clamp(r - d, 0, 1); // borda suave de 1 px
                Fade(px, x + y * w, a);
                Fade(px, (w - 1 - x) + y * w, a);
                Fade(px, x + (h - 1 - y) * w, a);
                Fade(px, (w - 1 - x) + (h - 1 - y) * w, a);
            }
        }

        static void Fade(int[] px, int i, double a)
        {
            // Bgra32 não pré-multiplicado: só o alfa muda.
            uint c = (uint)px[i];
            px[i] = (int)((c & 0x00FFFFFF) | ((uint)(a * 255) << 24));
        }
    }
}

/// <summary>P/Invokes do efeito gênio (separados de User32.cs).</summary>
internal static class GenieNative
{
    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFO
    {
        public int biSize;
        public int biWidth;
        public int biHeight;
        public short biPlanes;
        public short biBitCount;
        public int biCompression;
        public int biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public int biClrUsed;
        public int biClrImportant;
        public int bmiColors;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPLACEMENT
    {
        public int length;
        public int flags;
        public int showCmd;
        public POINT ptMinPosition;
        public POINT ptMaxPosition;
        public RECT rcNormalPosition;
    }

    public const int WPF_RESTORETOMAXIMIZED = 0x2;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT placement);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromRect(ref RECT rect, uint flags);

    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [DllImport("gdi32.dll")]
    public static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool BitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);

    /// <summary>
    /// Retângulo de restauração em coordenadas de tela: rcNormalPosition vem em coordenadas da área de
    /// trabalho (janelas sem WS_EX_TOOLWINDOW); maximizada volta para a área de trabalho do monitor.
    /// </summary>
    public static RECT? RestoreRect(IntPtr hwnd, out bool maximized)
    {
        maximized = false;
        var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(hwnd, ref wp)) return null;
        RECT r = wp.rcNormalPosition;
        IntPtr mon = MonitorFromRect(ref r, User32.MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (mon == IntPtr.Zero || !User32.GetMonitorInfoW(mon, ref mi)) return r;
        maximized = (wp.flags & WPF_RESTORETOMAXIMIZED) != 0;
        if (maximized) return mi.rcWork;
        if ((User32.GetExStyle(hwnd) & User32.WS_EX_TOOLWINDOW) != 0) return r;
        int dx = mi.rcWork.Left - mi.rcMonitor.Left, dy = mi.rcWork.Top - mi.rcMonitor.Top;
        return new RECT { Left = r.Left + dx, Top = r.Top + dy, Right = r.Right + dx, Bottom = r.Bottom + dy };
    }
}
