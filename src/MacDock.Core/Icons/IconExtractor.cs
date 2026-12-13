using System.Runtime.InteropServices;
using MacDock.Core.Native;

namespace MacDock.Core.Icons;

/// <summary>Imagem de ícone em BGRA pré-multiplicado (PBGRA32), linha de cima primeiro.</summary>
public sealed record IconBitmap(int Width, int Height, byte[] Pixels);

/// <summary>Extrai ícones em alta resolução pelas APIs públicas do shell.</summary>
public static class IconExtractor
{
    public const int DefaultSize = 256;

    /// <summary>
    /// Ícone de qualquer item do shell: .exe, .lnk, pasta ou "shell:AppsFolder\AUMID" (apps da Store).
    /// Usa IShellItemImageFactory; cai para SHGetFileInfo (32px) se falhar.
    /// </summary>
    public static IconBitmap? FromShellPath(string parsingName, int size = DefaultSize)
    {
        if (string.IsNullOrWhiteSpace(parsingName)) return null;
        var bmp = FromImageFactory(parsingName, size);
        if (bmp != null) return bmp;
        return File.Exists(parsingName) || Directory.Exists(parsingName) ? FromFileInfo(parsingName) : null;
    }

    public static IconBitmap? FromAumid(string aumid, int size = DefaultSize)
        => string.IsNullOrWhiteSpace(aumid) ? null : FromImageFactory("shell:AppsFolder\\" + aumid, size);

    /// <summary>Ícone da Lixeira cheia ou vazia (ícones de estoque do sistema).</summary>
    public static IconBitmap? RecycleBin(bool full, int size = DefaultSize)
    {
        var info = new SHSTOCKICONINFO { cbSize = (uint)Marshal.SizeOf<SHSTOCKICONINFO>() };
        int siid = full ? Shell32.SIID_RECYCLERFULL : Shell32.SIID_RECYCLER;
        if (Shell32.SHGetStockIconInfo(siid, Shell32.SHGSI_ICONLOCATION, ref info) != 0 || string.IsNullOrEmpty(info.szPath))
            return null;

        uint packedSize = (uint)((16 << 16) | (size & 0xFFFF));
        if (Shell32.SHDefExtractIconW(info.szPath, info.iIcon, 0, out IntPtr hIcon, IntPtr.Zero, packedSize) != 0 || hIcon == IntPtr.Zero)
            return null;
        try
        {
            return FromHIcon(hIcon, size);
        }
        finally
        {
            User32.DestroyIcon(hIcon);
        }
    }

    private static IconBitmap? FromImageFactory(string parsingName, int size)
    {
        Guid iid = Shell32.IID_IShellItemImageFactory;
        if (Shell32.SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out object? obj) != 0 ||
            obj is not IShellItemImageFactory factory)
            return null;
        try
        {
            var sz = new SIZE { cx = size, cy = size };
            int hr = factory.GetImage(sz, Shell32.SIIGBF_RESIZETOFIT | Shell32.SIIGBF_ICONONLY, out IntPtr hbm);
            if (hr != 0 || hbm == IntPtr.Zero) return null;
            try
            {
                return FromHBitmap(hbm);
            }
            finally
            {
                Gdi32.DeleteObject(hbm);
            }
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            Marshal.ReleaseComObject(factory);
        }
    }

    public static IconBitmap? FromFileInfo(string path)
    {
        var info = new SHFILEINFO();
        IntPtr ok = Shell32.SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(),
            Shell32.SHGFI_ICON | Shell32.SHGFI_LARGEICON);
        if (ok == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;
        try
        {
            return FromHIcon(info.hIcon, 32);
        }
        finally
        {
            User32.DestroyIcon(info.hIcon);
        }
    }

    /// <summary>Converte um HBITMAP de 32 bits em pixels (lidos de cima para baixo).</summary>
    public static IconBitmap? FromHBitmap(IntPtr hbm)
    {
        if (Gdi32.GetObjectW(hbm, Marshal.SizeOf<BITMAP>(), out BITMAP bm) == 0) return null;
        int w = bm.bmWidth, h = Math.Abs(bm.bmHeight);
        if (w <= 0 || h <= 0) return null;

        var bi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = w,
            biHeight = -h, // top-down
            biPlanes = 1,
            biBitCount = 32,
            biCompression = Gdi32.BI_RGB,
        };
        var pixels = new byte[w * h * 4];
        IntPtr hdc = User32.GetDC(IntPtr.Zero);
        try
        {
            if (Gdi32.GetDIBits(hdc, hbm, 0, (uint)h, pixels, ref bi, Gdi32.DIB_RGB_COLORS) == 0) return null;
        }
        finally
        {
            User32.ReleaseDC(IntPtr.Zero, hdc);
        }

        FixAlpha(pixels);
        return new IconBitmap(w, h, pixels);
    }

    /// <summary>Desenha um HICON num DIB de 32 bits (resultado já pré-multiplicado).</summary>
    public static IconBitmap? FromHIcon(IntPtr hIcon, int size)
    {
        var bi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = size,
            biHeight = -size,
            biPlanes = 1,
            biBitCount = 32,
            biCompression = Gdi32.BI_RGB,
        };
        IntPtr screen = User32.GetDC(IntPtr.Zero);
        IntPtr memDc = Gdi32.CreateCompatibleDC(screen);
        IntPtr dib = Gdi32.CreateDIBSection(screen, ref bi, Gdi32.DIB_RGB_COLORS, out IntPtr bits, IntPtr.Zero, 0);
        User32.ReleaseDC(IntPtr.Zero, screen);
        if (dib == IntPtr.Zero || bits == IntPtr.Zero)
        {
            Gdi32.DeleteDC(memDc);
            return null;
        }

        IntPtr old = Gdi32.SelectObject(memDc, dib);
        try
        {
            if (!User32.DrawIconEx(memDc, 0, 0, hIcon, size, size, 0, IntPtr.Zero, User32.DI_NORMAL)) return null;
            var pixels = new byte[size * size * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            FixAlpha(pixels);
            return new IconBitmap(size, size, pixels);
        }
        finally
        {
            Gdi32.SelectObject(memDc, old);
            Gdi32.DeleteObject(dib);
            Gdi32.DeleteDC(memDc);
        }
    }

    /// <summary>Ícones antigos sem canal alfa vêm com alfa zerado: nesse caso torna tudo opaco.</summary>
    internal static void FixAlpha(byte[] pixels)
    {
        for (int i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0) return;
        }
        for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
    }
}
