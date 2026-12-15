using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace MacDock.App.Notifications;

/// <summary>Notificação reduzida ao que o badge precisa: o app de origem. Nunca guarda título nem texto.</summary>
internal readonly record struct ToastApp(string? Aumid, string? Name);

/// <summary>
/// Lê da Central de Notificações quantas notificações cada app tem (UserNotificationListener).
/// <para>Medido nesta máquina (exe sem pacote, Windows 11 26300): <c>GetAccessStatus</c> e
/// <c>RequestAccessAsync</c> devolvem Allowed e <c>GetNotificationsAsync</c> funciona; o evento
/// <c>NotificationChanged</c> falha com 0x80070490 (exige identidade de pacote). Por isso a leitura é feita
/// sob gatilho (janela do toast aparecendo, troca de foco) e não por evento.</para>
/// </summary>
internal sealed class ToastNotificationCounter
{
    private UserNotificationListener? _listener;
    private bool _reading;

    public bool Available { get; private set; }
    public bool EventAvailable { get; private set; }
    public string Status { get; private set; } = "não iniciado";

    /// <summary>Chamado (na thread da UI) quando o evento existe e chega notificação nova.</summary>
    public event Action? Changed;

    /// <param name="requestAccess">Pede acesso se ainda não foi decidido (pode mostrar a pergunta do Windows).</param>
    public async Task<bool> InitAsync(bool requestAccess)
    {
        try
        {
            _listener = UserNotificationListener.Current;
            var status = _listener.GetAccessStatus();
            if (status == UserNotificationListenerAccessStatus.Unspecified && requestAccess)
                status = await _listener.RequestAccessAsync();
            Available = status == UserNotificationListenerAccessStatus.Allowed;
            Status = "acesso " + status;
            if (!Available) return false;

            try
            {
                _listener.NotificationChanged += OnNotificationChanged;
                EventAvailable = true;
            }
            catch (Exception ex)
            {
                EventAvailable = false;
                Status += $"; evento NotificationChanged indisponível (0x{ex.HResult:X8})";
            }
            return true;
        }
        catch (Exception ex)
        {
            Available = false;
            Status = $"indisponível: {ex.GetType().Name} 0x{ex.HResult:X8}";
            return false;
        }
    }

    private void OnNotificationChanged(UserNotificationListener sender, UserNotificationChangedEventArgs args)
    {
        var app = System.Windows.Application.Current;
        app?.Dispatcher.BeginInvoke(() => Changed?.Invoke());
    }

    /// <summary>Apps das notificações atuais (uma entrada por notificação). null = falhou ou já lendo.</summary>
    public async Task<List<ToastApp>?> ReadAsync()
    {
        if (!Available || _listener == null || _reading) return null;
        _reading = true;
        try
        {
            var list = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
            var result = new List<ToastApp>(list.Count);
            foreach (var n in list)
            {
                string? aumid = null, name = null;
                try
                {
                    aumid = n.AppInfo?.AppUserModelId;
                    name = n.AppInfo?.DisplayInfo?.DisplayName;
                }
                catch (Exception)
                {
                    // App desinstalado ou sem informação: conta só se der para identificar.
                }
                if (aumid != null || name != null) result.Add(new ToastApp(aumid, name));
            }
            return result;
        }
        catch (Exception ex)
        {
            Status = $"leitura falhou: 0x{ex.HResult:X8}";
            return null;
        }
        finally
        {
            _reading = false;
        }
    }

    public void Stop()
    {
        if (_listener != null && EventAvailable)
        {
            try { _listener.NotificationChanged -= OnNotificationChanged; } catch (Exception) { }
        }
        EventAvailable = false;
        Available = false;
        _listener = null;
    }
}
