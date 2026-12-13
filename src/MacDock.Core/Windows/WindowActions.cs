using MacDock.Core.Native;

namespace MacDock.Core.Windows;

public static class WindowActions
{
    /// <summary>Restaura (se minimizada) e traz a janela para frente.</summary>
    public static void Activate(IntPtr hwnd)
    {
        if (!User32.IsWindow(hwnd)) return;
        if (User32.IsIconic(hwnd)) User32.ShowWindow(hwnd, User32.SW_RESTORE);

        if (User32.SetForegroundWindow(hwnd) && User32.GetForegroundWindow() == hwnd) return;

        // Contorno documentado da trava de foco: uma tecla Alt sintética libera SetForegroundWindow.
        User32.keybd_event(User32.VK_MENU, 0, 0, UIntPtr.Zero);
        User32.SetForegroundWindow(hwnd);
        User32.keybd_event(User32.VK_MENU, 0, User32.KEYEVENTF_KEYUP, UIntPtr.Zero);
        User32.BringWindowToTop(hwnd);
    }

    public static void Minimize(IntPtr hwnd)
    {
        if (User32.IsWindow(hwnd)) User32.ShowWindow(hwnd, User32.SW_MINIMIZE);
    }

    /// <summary>Pede para a janela fechar (WM_CLOSE), como o "Sair" do macOS.</summary>
    public static void Close(IntPtr hwnd)
    {
        if (User32.IsWindow(hwnd)) User32.PostMessageW(hwnd, User32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }
}
