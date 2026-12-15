using MacDock.Core.Native;
using Microsoft.Win32;

namespace MacDock.Core.Pinned;

/// <summary>
/// Observa HKCU\...\Explorer\Taskband (só leitura) com RegNotifyChangeKeyValue numa thread de fundo,
/// sem polling: a thread dorme até o Windows sinalizar uma mudança ou até o Dispose.
/// </summary>
public sealed class TaskbandWatcher : IDisposable
{
    private readonly ManualResetEvent _stop = new(false);
    private Thread? _thread;

    /// <summary>Disparado na thread de fundo quando algum valor da chave muda.</summary>
    public event Action? Changed;

    /// <summary>Erro que encerrou a observação (para o log).</summary>
    public event Action<string>? Failed;

    public void Start()
    {
        if (_thread != null) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "MacDock.TaskbandWatcher" };
        _thread.Start();
    }

    private void Run()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(TaskbandFavorites.RegistryKeyPath, writable: false);
            if (key is null)
            {
                Failed?.Invoke("chave Taskband não existe");
                return;
            }
            using var changed = new AutoResetEvent(false);
            var handles = new WaitHandle[] { _stop, changed };
            while (true)
            {
                int rc = Advapi32Notify.RegNotifyChangeKeyValue(key.Handle, false,
                    Advapi32Notify.REG_NOTIFY_CHANGE_LAST_SET | Advapi32Notify.REG_NOTIFY_CHANGE_NAME | Advapi32Notify.REG_NOTIFY_THREAD_AGNOSTIC,
                    changed.SafeWaitHandle, true);
                if (rc != 0)
                {
                    Failed?.Invoke("RegNotifyChangeKeyValue falhou: " + rc);
                    return;
                }
                if (WaitHandle.WaitAny(handles) == 0) return;
                Changed?.Invoke();
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException or ObjectDisposedException)
        {
            Failed?.Invoke(ex.Message);
        }
    }

    public void Dispose()
    {
        _stop.Set();
        _thread?.Join(TimeSpan.FromSeconds(1));
        _thread = null;
    }
}
