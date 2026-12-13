using System.Runtime.InteropServices;
using System.Text.Json;
using MacDock.Core.Native;

namespace MacDock.Core.Shell;

/// <summary>
/// Esconde a barra de tarefas do Windows enquanto o Dock roda, só com APIs públicas:
/// liga "ocultar automaticamente" (SHAppBarMessage ABM_SETSTATE, libera a área de trabalho) e
/// esconde as janelas Shell_TrayWnd / Shell_SecondaryTrayWnd. O estado original fica salvo em
/// disco para ser devolvido ao sair, mesmo depois de um travamento.
/// </summary>
public sealed class NativeTaskbar
{
    public const int ABS_AUTOHIDE = 1;
    public const int ABS_ALWAYSONTOP = 2;
    private const uint ABM_GETSTATE = 4;
    private const uint ABM_SETSTATE = 10;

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
    private static extern IntPtr FindWindowW(string? cls, string? title);

    private sealed record SavedState(int AbmState);

    private readonly string _statePath;

    public NativeTaskbar(string statePath)
    {
        _statePath = statePath;
    }

    public static string DefaultStatePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacDock", "native-taskbar.json");

    public bool IsHidden { get; private set; }

    /// <summary>Estado a aplicar ao esconder: liga autohide e preserva o bit "sempre no topo".</summary>
    public static int HiddenState(int original) => (original & ABS_ALWAYSONTOP) | ABS_AUTOHIDE;

    /// <summary>Estado ao desinstalar: barra sempre visível (sem autohide), preservando o resto.</summary>
    public static int VisibleState(int current) => current & ~ABS_AUTOHIDE;

    /// <summary>
    /// Desinstalação: devolve o estado salvo e garante a barra visível mesmo se o "original" salvo
    /// já era autohide (ex.: gravado depois de um desligamento com a barra oculta).
    /// </summary>
    public void RestoreVisible()
    {
        Restore();
        int state = GetState();
        if ((state & ABS_AUTOHIDE) != 0) SetState(VisibleState(state));
        SetTrayWindowsVisible(true);
    }

    public static int GetState()
    {
        var d = NewData();
        return (int)SHAppBarMessage(ABM_GETSTATE, ref d).ToUInt32();
    }

    public static void SetState(int state)
    {
        var d = NewData();
        d.lParam = new IntPtr(state);
        SHAppBarMessage(ABM_SETSTATE, ref d);
    }

    public void Hide()
    {
        // Só grava o original se ainda não houver (se houver, veio de uma execução que travou).
        if (!File.Exists(_statePath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_statePath)!);
            File.WriteAllText(_statePath, JsonSerializer.Serialize(new SavedState(GetState())));
        }
        int original = ReadSaved() ?? 0;
        SetState(HiddenState(original));
        SetTrayWindowsVisible(false);
        IsHidden = true;
    }

    /// <summary>Chamado periodicamente: o Explorer pode recriar/mostrar a barra (ex.: reinício do Explorer).</summary>
    public void EnsureHidden()
    {
        if (!IsHidden) return;
        IntPtr tray = FindWindowW("Shell_TrayWnd", null);
        if (tray != IntPtr.Zero && User32.IsWindowVisible(tray))
        {
            int original = ReadSaved() ?? 0;
            if ((GetState() & ABS_AUTOHIDE) == 0) SetState(HiddenState(original));
            SetTrayWindowsVisible(false);
        }
    }

    public void Restore()
    {
        SetTrayWindowsVisible(true);
        int? original = ReadSaved();
        if (original.HasValue) SetState(original.Value);
        try
        {
            if (File.Exists(_statePath)) File.Delete(_statePath);
        }
        catch (IOException)
        {
        }
        IsHidden = false;
    }

    /// <summary>Se uma execução anterior travou com a barra escondida, devolve o estado salvo.</summary>
    public void RecoverIfNeeded()
    {
        if (File.Exists(_statePath) && !IsHidden) Restore();
    }

    private int? ReadSaved()
    {
        try
        {
            if (!File.Exists(_statePath)) return null;
            // O arquivo fica em %APPDATA% e pode ser editado: só os bits válidos de ABM_SETSTATE passam.
            int? state = JsonSerializer.Deserialize<SavedState>(File.ReadAllText(_statePath))?.AbmState;
            return state & (ABS_AUTOHIDE | ABS_ALWAYSONTOP);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    private static void SetTrayWindowsVisible(bool visible)
    {
        int cmd = visible ? User32.SW_SHOW : 0; // SW_HIDE = 0
        User32.EnumWindowsProc proc = (h, _) =>
        {
            string cls = User32.GetClassName(h);
            if (cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") User32.ShowWindow(h, cmd);
            return true;
        };
        User32.EnumWindows(proc, IntPtr.Zero);
        GC.KeepAlive(proc);
    }

    private static APPBARDATA NewData() => new()
    {
        cbSize = Marshal.SizeOf<APPBARDATA>(),
        hWnd = FindWindowW("Shell_TrayWnd", null),
    };
}
