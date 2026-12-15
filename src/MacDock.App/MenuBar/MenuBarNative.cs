using System.Runtime.InteropServices;
using MacDock.Core.Native;

namespace MacDock.App.MenuBar;

/// <summary>Declarações Win32 próprias da barra de menu (não mexe em User32.cs, que é compartilhado).</summary>
internal static class MenuBarNative
{
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const ushort VK_LWIN = 0x5B;
    public const ushort VK_A = 0x41;
    public const ushort VK_N = 0x4E;
    public const uint GA_ROOTOWNER = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk, wScan;
        public uint dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi; // maior membro: define o tamanho certo da união
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion u;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool LockWorkStation();

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    /// <summary>Win + tecla (Win+A abre as Configurações rápidas, Win+N a central de notificações).</summary>
    public static bool SendWinShortcut(ushort vk)
    {
        INPUT Key(ushort k, bool up) => new()
        {
            type = INPUT_KEYBOARD,
            u = new InputUnion { ki = new KEYBDINPUT { wVk = k, dwFlags = up ? KEYEVENTF_KEYUP : 0 } },
        };
        var inputs = new[] { Key(VK_LWIN, false), Key(vk, false), Key(vk, true), Key(VK_LWIN, true) };
        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) == inputs.Length;
    }

    public static IntPtr PrimaryMonitor() =>
        User32.MonitorFromPoint(new POINT { X = 0, Y = 0 }, User32.MONITOR_DEFAULTTOPRIMARY);

    public static double ScaleFor(IntPtr monitor) =>
        GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1.0;
}

/// <summary>
/// Reserva a faixa do topo como "app bar" (ABE_TOP): janelas maximizadas param abaixo da barra.
/// Classe própria (não usa Core/Shell/AppBar.cs). Sempre liberar com <see cref="Remove"/> ao desligar
/// a barra, ao sair e em erro fatal; senão a área de trabalho fica encolhida até o Explorer reiniciar.
/// </summary>
internal sealed class MenuBarAppBar
{
    private const uint ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3;
    private const uint ABE_TOP = 1;
    public const int ABN_POSCHANGED = 1;
    public const int ABN_FULLSCREENAPP = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string name);

    private readonly IntPtr _hwnd;

    public MenuBarAppBar(IntPtr hwnd)
    {
        _hwnd = hwnd;
        CallbackMessage = RegisterWindowMessageW("MacDock.MenuBarAppBarMessage");
    }

    public uint CallbackMessage { get; }
    public bool IsRegistered { get; private set; }

    /// <summary>Reserva <paramref name="heightPx"/> no topo do monitor e devolve o retângulo concedido.</summary>
    public RECT ReserveTop(RECT monitor, int heightPx)
    {
        var d = New();
        if (!IsRegistered)
        {
            d.uCallbackMessage = CallbackMessage;
            IsRegistered = SHAppBarMessage(ABM_NEW, ref d) != UIntPtr.Zero;
        }
        var wanted = new RECT { Left = monitor.Left, Right = monitor.Right, Top = monitor.Top, Bottom = monitor.Top + heightPx };
        if (!IsRegistered) return wanted;

        d = New();
        d.uEdge = ABE_TOP;
        d.rc = wanted;
        SHAppBarMessage(ABM_QUERYPOS, ref d);
        d.rc.Bottom = d.rc.Top + heightPx;
        SHAppBarMessage(ABM_SETPOS, ref d);
        return d.rc;
    }

    public void Remove()
    {
        if (!IsRegistered) return;
        var d = New();
        SHAppBarMessage(ABM_REMOVE, ref d);
        IsRegistered = false;
    }

    private APPBARDATA New() => new() { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = _hwnd };
}
