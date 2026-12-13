using System.Numerics;
using System.Runtime.InteropServices;
using MacDock.Core.Native;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using WinRT;

namespace MacDock.App.Dock;

/// <summary>
/// Janela só do fundo do painel (vidro). Janela Win32 pura sem bitmap de redirecionamento
/// (WS_EX_NOREDIRECTIONBITMAP) cujo conteúdo é uma árvore Windows.UI.Composition:
/// HostBackdropBrush (blur do que está atrás) + camada de tinta, recortados por um
/// retângulo arredondado com antialiasing. A janela de conteúdo (ícones, WPF) é "owned" desta.
/// </summary>
/// <remarks>
/// Nesta build do Windows o blur do DWM (DWMWA_SYSTEMBACKDROP_TYPE e SetWindowCompositionAttribute)
/// ignora SetWindowRgn e sai com cantos quadrados; por isso o recorte é feito na Composition.
/// SetWindowCompositionAttribute fica como alternativa se a Composition falhar.
/// </remarks>
internal sealed class BackdropWindow : IDisposable
{
    private const string ClassName = "MacDock.Backdrop";
    private const uint WS_POPUP = 0x80000000;
    private const long WS_EX_TOPMOST = 0x00000008;
    private const long WS_EX_NOREDIRECTIONBITMAP = 0x00200000;
    private const uint WM_MOUSEACTIVATE = 0x0021;
    private const uint WM_NCHITTEST = 0x0084;
    private const int HTTRANSPARENT = -1;
    private const int MA_NOACTIVATE = 3;
    private const int SW_SHOWNOACTIVATE = 4;
    private const int BLACK_BRUSH = 4;
    private const int DWMWA_USE_HOSTBACKDROPBRUSH = 17;

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public int cbSize;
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
    private struct DispatcherQueueOptions
    {
        public int dwSize;
        public int threadType;     // DQTYPE_THREAD_CURRENT = 2
        public int apartmentType;  // DQTAT_COM_STA = 2
    }

    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICompositorDesktopInterop
    {
        void CreateDesktopWindowTarget(IntPtr hwndTarget, [MarshalAs(UnmanagedType.Bool)] bool isTopmost, out IntPtr result);
        void EnsureOnThread(uint threadId);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEX wc);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(long exStyle, string className, string windowName, uint style,
        int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("gdi32.dll")]
    private static extern IntPtr GetStockObject(int obj);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? name);

    [DllImport("CoreMessaging.dll")]
    private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out IntPtr controller);

    private static bool _classRegistered;
    private static IntPtr _dispatcherQueueController;

    private readonly WndProcDelegate _wndProc;
    private readonly bool _dark;
    private IntPtr _hwnd;
    private RECT _last;
    private int _lastRadius = -1;

    // Composition (referências fortes para não serem coletadas).
    private Compositor? _compositor;
    private DesktopWindowTarget? _target;
    private ContainerVisual? _root;
    private SpriteVisual? _blur;
    private SpriteVisual? _tint;
    private CompositionRoundedRectangleGeometry? _clipGeometry;

    public BackdropWindow(bool dark)
    {
        _dark = dark;
        _wndProc = WndProc;
    }

    public IntPtr Handle => _hwnd;

    /// <summary>Modo efetivo do fundo, para diagnóstico.</summary>
    public string BackdropMode { get; private set; } = "nenhum";

    private bool UsesComposition => _root != null;

    public IntPtr EnsureHandle()
    {
        if (_hwnd != IntPtr.Zero) return _hwnd;

        bool forceSwca = string.Equals(Environment.GetEnvironmentVariable("MACDOCK_BACKDROP"), "swca", StringComparison.OrdinalIgnoreCase);
        if (!forceSwca)
        {
            _hwnd = CreateNativeWindow(WS_EX_NOREDIRECTIONBITMAP);
            if (_hwnd != IntPtr.Zero && TrySetupComposition())
            {
                BackdropMode = "Windows.UI.Composition (HostBackdropBrush, cantos arredondados)";
                return _hwnd;
            }
            if (_hwnd != IntPtr.Zero) DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }

        // Alternativa: janela com bitmap de redirecionamento e Acrylic via SetWindowCompositionAttribute
        // (nesta build os cantos ficam quadrados).
        _hwnd = CreateNativeWindow(0);
        if (_hwnd != IntPtr.Zero && TrySwcaAcrylic()) BackdropMode = "Acrylic (SetWindowCompositionAttribute)";
        return _hwnd;
    }

    private IntPtr CreateNativeWindow(long extraExStyle)
    {
        IntPtr instance = GetModuleHandleW(null);
        if (!_classRegistered)
        {
            var wc = new WNDCLASSEX
            {
                cbSize = Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                hInstance = instance,
                hbrBackground = GetStockObject(BLACK_BRUSH),
                lpszClassName = ClassName,
            };
            RegisterClassExW(ref wc);
            _classRegistered = true;
        }

        IntPtr hwnd = CreateWindowExW(User32.WS_EX_TOOLWINDOW | User32.WS_EX_NOACTIVATE | WS_EX_TOPMOST | extraExStyle,
            ClassName, "MacDock (fundo)", WS_POPUP, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        if (hwnd == IntPtr.Zero)
        {
            Log.Write("Falha ao criar a janela de fundo: erro " + Marshal.GetLastWin32Error());
            return IntPtr.Zero;
        }

        int noRound = Dwmapi.DWMWCP_DONOTROUND;
        Dwmapi.DwmSetWindowAttribute(hwnd, Dwmapi.DWMWA_WINDOW_CORNER_PREFERENCE, ref noRound, sizeof(int));
        uint noBorder = Dwmapi.DWMWA_COLOR_NONE;
        Dwmapi.DwmSetWindowAttribute(hwnd, Dwmapi.DWMWA_BORDER_COLOR, ref noBorder, sizeof(uint));
        int dark = _dark ? 1 : 0;
        Dwmapi.DwmSetWindowAttribute(hwnd, Dwmapi.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        return hwnd;
    }

    private bool TrySetupComposition()
    {
        try
        {
            int useHostBackdrop = 1;
            Dwmapi.DwmSetWindowAttribute(_hwnd, DWMWA_USE_HOSTBACKDROPBRUSH, ref useHostBackdrop, sizeof(int));

            if (_dispatcherQueueController == IntPtr.Zero && Windows.System.DispatcherQueue.GetForCurrentThread() == null)
            {
                var options = new DispatcherQueueOptions
                {
                    dwSize = Marshal.SizeOf<DispatcherQueueOptions>(),
                    threadType = 2,
                    apartmentType = 2,
                };
                int hr = CreateDispatcherQueueController(options, out _dispatcherQueueController);
                if (hr != 0) throw new COMException("CreateDispatcherQueueController falhou", hr);
            }

            _compositor = new Compositor();
            var interop = _compositor.As<ICompositorDesktopInterop>();
            interop.CreateDesktopWindowTarget(_hwnd, true, out IntPtr rawTarget);
            _target = DesktopWindowTarget.FromAbi(rawTarget);

            _root = _compositor.CreateContainerVisual();
            _blur = _compositor.CreateSpriteVisual();
            _tint = _compositor.CreateSpriteVisual();
            RefreshMaterial();

            _clipGeometry = _compositor.CreateRoundedRectangleGeometry();
            _root.Clip = _compositor.CreateGeometricClip(_clipGeometry);
            _root.Children.InsertAtTop(_blur);
            _root.Children.InsertAtTop(_tint);
            _target.Root = _root;
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("Composition indisponível, usando alternativa: " + ex.Message);
            _root = null;
            _target = null;
            _compositor = null;
            return false;
        }
    }

    /// <summary>
    /// Aplica o material conforme "Efeitos de transparência" do Windows: ligado → blur do que está
    /// atrás + tinta leve (vidro); desligado → o Windows não fornece blur, então usa só tinta translúcida.
    /// </summary>
    public void RefreshMaterial()
    {
        if (_compositor == null || _blur == null || _tint == null) return;
        bool transparency = DockTheme.TransparencyEnabled();
        if (transparency)
        {
            _blur.Brush ??= _compositor.CreateHostBackdropBrush();
            _blur.IsVisible = true;
        }
        else
        {
            _blur.IsVisible = false;
        }

        byte alpha = transparency ? (byte)0x59 : (byte)0xA6;
        _tint.Brush = _compositor.CreateColorBrush(_dark
            ? Windows.UI.Color.FromArgb(alpha, 0x1E, 0x1E, 0x22)
            : Windows.UI.Color.FromArgb(alpha, 0xF6, 0xF6, 0xF8));
        BackdropMaterial = transparency ? "vidro com blur" : "vidro sem blur (transparência do Windows desligada)";
    }

    public string BackdropMaterial { get; private set; } = string.Empty;

    private bool TrySwcaAcrylic()
    {
        const int WCA_ACCENT_POLICY = 19;
        const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;
        uint tint = _dark ? 0x99282828u : 0x99F2F2F2u; // AABBGGRR
        var accent = new AccentPolicy { AccentState = ACCENT_ENABLE_ACRYLICBLURBEHIND, GradientColor = tint };
        int size = Marshal.SizeOf<AccentPolicy>();
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new WindowCompositionAttributeData { Attribute = WCA_ACCENT_POLICY, Data = ptr, SizeOfData = size };
            return User32.SetWindowCompositionAttribute(_hwnd, ref data) != 0;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    public void Show()
    {
        if (_hwnd != IntPtr.Zero) User32.ShowWindow(_hwnd, SW_SHOWNOACTIVATE);
    }

    /// <summary>Posiciona em pixels físicos e aplica o recorte arredondado.</summary>
    public void SetBounds(int x, int y, int width, int height, int radiusPx)
    {
        if (_hwnd == IntPtr.Zero || width <= 0 || height <= 0) return;
        var r = new RECT { Left = x, Top = y, Right = x + width, Bottom = y + height };
        bool sizeChanged = r.Width != _last.Width || r.Height != _last.Height || radiusPx != _lastRadius;
        if (r.Left == _last.Left && r.Top == _last.Top && !sizeChanged) return;

        if (sizeChanged)
        {
            if (UsesComposition)
            {
                var size = new Vector2(width, height);
                _blur!.Size = size;
                _tint!.Size = size;
                _clipGeometry!.Size = size;
                _clipGeometry.CornerRadius = new Vector2(radiusPx, radiusPx);
            }
            else
            {
                IntPtr rgn = Gdi32.CreateRoundRectRgn(0, 0, width + 1, height + 1, radiusPx * 2, radiusPx * 2);
                User32.SetWindowRgn(_hwnd, rgn, false);
            }
        }
        User32.SetWindowPos(_hwnd, IntPtr.Zero, x, y, width, height, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
        _last = r;
        _lastRadius = radiusPx;
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_MOUSEACTIVATE) return new IntPtr(MA_NOACTIVATE);
        // Cliques nos cantos transparentes passam para a janela de baixo.
        if (msg == WM_NCHITTEST) return new IntPtr(HTTRANSPARENT);
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    public void Close() => Dispose();

    public void Dispose()
    {
        _target?.Dispose();
        _target = null;
        if (_hwnd != IntPtr.Zero)
        {
            DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
    }
}
