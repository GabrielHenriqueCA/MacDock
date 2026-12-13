using System.Runtime.InteropServices;
using MacDock.Core.Native;

namespace MacDock.Core.Shell;

/// <summary>
/// Registra o Dock como "app bar" (SHAppBarMessage) na borda de baixo para reservar a faixa dele:
/// janelas maximizadas param acima do Dock, como no macOS. O sistema avisa por mensagem quando um
/// app entra em tela cheia (ABN_FULLSCREENAPP).
/// </summary>
public sealed class AppBar
{
    private const uint ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3;
    private const uint ABE_BOTTOM = 3;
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

    public AppBar(IntPtr hwnd)
    {
        _hwnd = hwnd;
        CallbackMessage = RegisterWindowMessageW("MacDock.AppBarMessage");
    }

    public uint CallbackMessage { get; }
    public bool IsRegistered { get; private set; }

    /// <summary>Reserva <paramref name="heightPx"/> pixels na base do monitor (retângulo em pixels físicos).</summary>
    public void ReserveBottom(RECT monitor, int heightPx)
    {
        var d = New();
        if (!IsRegistered)
        {
            d.uCallbackMessage = CallbackMessage;
            IsRegistered = SHAppBarMessage(ABM_NEW, ref d) != UIntPtr.Zero;
            if (!IsRegistered) return;
        }

        d = New();
        d.uEdge = ABE_BOTTOM;
        d.rc = new RECT { Left = monitor.Left, Right = monitor.Right, Top = monitor.Bottom - heightPx, Bottom = monitor.Bottom };
        SHAppBarMessage(ABM_QUERYPOS, ref d);
        d.rc.Top = d.rc.Bottom - heightPx;
        SHAppBarMessage(ABM_SETPOS, ref d);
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
