using MacDock.Core.Native;

namespace MacDock.Core.Windows;

public enum WindowEventKind
{
    Foreground,
    Created,
    Destroyed,
    Shown,
    Hidden,
    NameChanged,
    MinimizeStart,
    MinimizeEnd,
    Cloaked,
    Uncloaked,
    /// <summary>Janela mudou de posição/tamanho (ex.: saiu da tela cheia).</summary>
    LocationChanged,
}

/// <summary>
/// Observa eventos de janelas do sistema via SetWinEventHook (fora de contexto, sem injeção).
/// Precisa ser iniciado numa thread com loop de mensagens (a thread da UI do WPF).
/// </summary>
public sealed class WindowEventWatcher : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016;
    private const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    private const uint EVENT_OBJECT_CREATE = 0x8000;
    private const uint EVENT_OBJECT_DESTROY = 0x8001;
    private const uint EVENT_OBJECT_SHOW = 0x8002;
    private const uint EVENT_OBJECT_HIDE = 0x8003;
    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    private const uint EVENT_OBJECT_NAMECHANGE = 0x800C;
    private const uint EVENT_OBJECT_CLOAKED = 0x8017;
    private const uint EVENT_OBJECT_UNCLOAKED = 0x8018;
    private const int OBJID_WINDOW = 0;

    private readonly User32.WinEventDelegate _callback;
    private readonly List<IntPtr> _hooks = new();

    public WindowEventWatcher()
    {
        _callback = OnWinEvent;
    }

    public event Action<WindowEventKind, IntPtr>? WindowEvent;

    public void Start()
    {
        if (_hooks.Count > 0) return;
        uint flags = User32.WINEVENT_OUTOFCONTEXT | User32.WINEVENT_SKIPOWNPROCESS;
        (uint min, uint max)[] ranges =
        {
            (EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND),
            (EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND),
            (EVENT_OBJECT_CREATE, EVENT_OBJECT_HIDE),
            (EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_NAMECHANGE),
            (EVENT_OBJECT_CLOAKED, EVENT_OBJECT_UNCLOAKED),
        };
        foreach (var (min, max) in ranges)
        {
            IntPtr h = User32.SetWinEventHook(min, max, IntPtr.Zero, _callback, 0, 0, flags);
            if (h != IntPtr.Zero) _hooks.Add(h);
        }
    }

    private void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero || idObject != OBJID_WINDOW || idChild != 0) return;
        WindowEventKind? kind = eventType switch
        {
            EVENT_SYSTEM_FOREGROUND => WindowEventKind.Foreground,
            EVENT_SYSTEM_MINIMIZESTART => WindowEventKind.MinimizeStart,
            EVENT_SYSTEM_MINIMIZEEND => WindowEventKind.MinimizeEnd,
            EVENT_OBJECT_CREATE => WindowEventKind.Created,
            EVENT_OBJECT_DESTROY => WindowEventKind.Destroyed,
            EVENT_OBJECT_SHOW => WindowEventKind.Shown,
            EVENT_OBJECT_HIDE => WindowEventKind.Hidden,
            EVENT_OBJECT_NAMECHANGE => WindowEventKind.NameChanged,
            EVENT_OBJECT_LOCATIONCHANGE => WindowEventKind.LocationChanged,
            EVENT_OBJECT_CLOAKED => WindowEventKind.Cloaked,
            EVENT_OBJECT_UNCLOAKED => WindowEventKind.Uncloaked,
            _ => null,
        };
        if (kind.HasValue) WindowEvent?.Invoke(kind.Value, hwnd);
    }

    public void Dispose()
    {
        foreach (var h in _hooks) User32.UnhookWinEvent(h);
        _hooks.Clear();
    }
}
