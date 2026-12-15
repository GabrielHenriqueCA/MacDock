using System.Runtime.InteropServices;

namespace MacDock.Core.Native;

public enum ShellHookEvent
{
    /// <summary>HSHELL_FLASH: a janela piscou na barra (FlashWindowEx), pedido de atenção.</summary>
    Flash,
    /// <summary>HSHELL_WINDOWACTIVATED / HSHELL_RUDEAPPACTIVATED: a janela foi para a frente.</summary>
    Activated,
    /// <summary>HSHELL_WINDOWDESTROYED.</summary>
    Destroyed,
}

/// <summary>
/// Janela oculta registrada com RegisterShellHookWindow: recebe do Explorer os avisos que iriam para a barra
/// de tarefas (piscar, ativar, fechar). Sem polling e sem injeção. Precisa ser criada numa thread com loop de
/// mensagens (a da UI do WPF). Os P/Invokes ficam aqui para não mexer em <c>User32.cs</c>.
/// </summary>
public sealed class ShellHookWindow : IDisposable
{
    private const int HSHELL_WINDOWDESTROYED = 2;
    private const int HSHELL_WINDOWACTIVATED = 4;
    private const int HSHELL_REDRAW = 6;
    private const int HSHELL_HIGHBIT = 0x8000;
    private const int HSHELL_FLASH = HSHELL_REDRAW | HSHELL_HIGHBIT;
    private const int HSHELL_RUDEAPPACTIVATED = HSHELL_WINDOWACTIVATED | HSHELL_HIGHBIT;

    private const string ClassName = "MacDock.ShellHook";
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_EX_TOOLWINDOW = 0x00000080;
    private const int ERROR_CLASS_ALREADY_EXISTS = 1410;

    // Delegate estático: a classe é registrada uma vez por processo e o ponteiro precisa viver para sempre.
    private static readonly WndProcDelegate s_wndProc = StaticWndProc;
    private static readonly Dictionary<IntPtr, ShellHookWindow> s_byHandle = new();
    private static bool s_classRegistered;

    private readonly uint _shellMessage;
    private IntPtr _hwnd;

    public ShellHookWindow()
    {
        _shellMessage = RegisterWindowMessageW("SHELLHOOK");
        IntPtr hInstance = GetModuleHandleW(null);
        if (!s_classRegistered)
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(s_wndProc),
                hInstance = hInstance,
                lpszClassName = ClassName,
            };
            if (RegisterClassExW(ref wc) == 0 && Marshal.GetLastWin32Error() != ERROR_CLASS_ALREADY_EXISTS)
            {
                Error = "RegisterClassEx falhou: " + Marshal.GetLastWin32Error();
                return;
            }
            s_classRegistered = true;
        }

        // Nível superior (não pode ser HWND_MESSAGE: o shell hook só vale para janelas de nível superior), nunca mostrada.
        _hwnd = CreateWindowExW(WS_EX_TOOLWINDOW, ClassName, "MacDock shell hook", WS_POPUP, 0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            Error = "CreateWindowEx falhou: " + Marshal.GetLastWin32Error();
            return;
        }
        s_byHandle[_hwnd] = this;
        IsRegistered = _shellMessage != 0 && RegisterShellHookWindow(_hwnd);
        if (!IsRegistered) Error = "RegisterShellHookWindow falhou: " + Marshal.GetLastWin32Error();
    }

    /// <summary>Evento + HWND da janela de destino. Chamado na thread que criou esta janela.</summary>
    public event Action<ShellHookEvent, IntPtr>? Event;

    public bool IsRegistered { get; }
    public string? Error { get; }
    public IntPtr Handle => _hwnd;

    private static IntPtr StaticWndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (s_byHandle.TryGetValue(hwnd, out var self) && msg == self._shellMessage && msg != 0)
        {
            ShellHookEvent? kind = (wParam.ToInt64() & 0xFFFF) switch
            {
                HSHELL_FLASH => ShellHookEvent.Flash,
                HSHELL_WINDOWACTIVATED or HSHELL_RUDEAPPACTIVATED => ShellHookEvent.Activated,
                HSHELL_WINDOWDESTROYED => ShellHookEvent.Destroyed,
                _ => null,
            };
            if (kind.HasValue && lParam != IntPtr.Zero)
            {
                try
                {
                    self.Event?.Invoke(kind.Value, lParam);
                }
                catch (Exception)
                {
                    // Nunca deixa exceção atravessar o WndProc nativo.
                }
            }
            return IntPtr.Zero;
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_hwnd == IntPtr.Zero) return;
        if (IsRegistered) DeregisterShellHookWindow(_hwnd);
        s_byHandle.Remove(_hwnd);
        DestroyWindow(_hwnd);
        _hwnd = IntPtr.Zero;
    }

    // ---- Teste: pedir atenção numa janela do próprio processo ----

    private const uint FLASHW_TRAY = 0x2;
    private const uint FLASHW_TIMERNOFG = 0xC;

    /// <summary>Faz a janela piscar (pedido de atenção) até ir para a frente. Usado só em testes.</summary>
    public static bool Flash(IntPtr hwnd, uint count = 3)
    {
        var fi = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = hwnd,
            dwFlags = FLASHW_TRAY | FLASHW_TIMERNOFG,
            uCount = count,
            dwTimeout = 0,
        };
        FlashWindowEx(ref fi);
        return true;
    }

    // ---- P/Invokes ----

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW wc);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string className, string windowName, uint style,
        int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr hInstance, IntPtr param);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string name);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterShellHookWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeregisterShellHookWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FLASHWINFO fi);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? name);
}
