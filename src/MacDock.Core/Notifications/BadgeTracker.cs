namespace MacDock.Core.Notifications;

/// <summary>De onde veio a informação de um badge.</summary>
public enum BadgeSource
{
    /// <summary>Contagem no título da janela ("(3) Nome").</summary>
    Title,
    /// <summary>Pedido de atenção (FlashWindowEx, HSHELL_FLASH).</summary>
    Attention,
    /// <summary>Notificações da Central (UserNotificationListener).</summary>
    Notifications,
}

/// <summary>
/// Agrega as fontes de badge por app (chave = identidade do app no Dock, ex.: <c>AppIdentity.Key</c>).
/// Lógica pura, sem Win32: quem chama traduz eventos em chamadas.
/// <para>Regras:</para>
/// <list type="bullet">
/// <item>Várias janelas do mesmo app: vale a MAIOR contagem de título (duas janelas do mesmo e-mail mostram
/// o mesmo "(12)"; somar daria 24).</item>
/// <item>Fontes diferentes também não somam: contagem = max(título, notificações não vistas).</item>
/// <item>Focar o app apaga o ponto de atenção de todas as janelas dele e marca as notificações atuais como
/// vistas (o badge só volta com notificação nova). A contagem do título segue o título: some quando zera.</item>
/// </list>
/// Todos os métodos que mudam estado devolvem true quando algum badge pode ter mudado.
/// </summary>
public sealed class BadgeTracker
{
    private sealed class WindowEntry
    {
        public string AppKey = string.Empty;
        public int TitleCount;
        public bool Attention;
    }

    private readonly Dictionary<IntPtr, WindowEntry> _windows = new();
    private readonly Dictionary<string, int> _notifications = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _notificationsSeen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Número de janelas acompanhadas (diagnóstico).</summary>
    public int WindowCount => _windows.Count;

    /// <summary>Contagem lida do título de uma janela (0 apaga).</summary>
    public bool SetTitleCount(IntPtr hwnd, string appKey, int count)
    {
        count = Math.Max(0, count);
        var e = Entry(hwnd, appKey, create: count > 0);
        if (e == null || e.TitleCount == count) return false;
        e.TitleCount = count;
        Prune(hwnd, e);
        return true;
    }

    /// <summary>Janela pediu (ou deixou de pedir) atenção.</summary>
    public bool SetAttention(IntPtr hwnd, string appKey, bool on)
    {
        var e = Entry(hwnd, appKey, create: on);
        if (e == null || e.Attention == on) return false;
        e.Attention = on;
        Prune(hwnd, e);
        return true;
    }

    /// <summary>
    /// Troca as contagens de notificações por app (o que não vier fica zerado). Se a contagem cai abaixo
    /// do que já foi visto (notificação dispensada), o "visto" acompanha.
    /// </summary>
    public bool SetNotificationCounts(IReadOnlyDictionary<string, int> countsByApp)
    {
        bool changed = false;
        foreach (var key in _notifications.Keys.ToList())
        {
            if (countsByApp.ContainsKey(key)) continue;
            _notifications.Remove(key);
            _notificationsSeen.Remove(key);
            changed = true;
        }
        foreach (var (key, raw) in countsByApp)
        {
            int count = Math.Max(0, raw);
            int old = _notifications.TryGetValue(key, out int o) ? o : 0;
            if (count == 0)
            {
                if (_notifications.Remove(key)) changed = true;
                _notificationsSeen.Remove(key);
                continue;
            }
            if (old != count)
            {
                _notifications[key] = count;
                changed = true;
            }
            if (_notificationsSeen.TryGetValue(key, out int seen) && seen > count) _notificationsSeen[key] = count;
        }
        return changed;
    }

    /// <summary>O usuário focou o app: apaga atenção e marca as notificações como vistas.</summary>
    public bool Focus(string appKey)
    {
        bool changed = false;
        foreach (var (hwnd, e) in _windows.ToList())
        {
            if (!e.Attention || !string.Equals(e.AppKey, appKey, StringComparison.OrdinalIgnoreCase)) continue;
            e.Attention = false;
            Prune(hwnd, e);
            changed = true;
        }
        if (_notifications.TryGetValue(appKey, out int n))
        {
            int seen = _notificationsSeen.TryGetValue(appKey, out int s) ? s : 0;
            if (seen != n)
            {
                _notificationsSeen[appKey] = n;
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>Janela fechou.</summary>
    public bool RemoveWindow(IntPtr hwnd) => _windows.Remove(hwnd);

    /// <summary>Esquece janelas que não existem mais (chamado a cada nova enumeração).</summary>
    public bool RetainWindows(ICollection<IntPtr> alive)
    {
        bool changed = false;
        foreach (var hwnd in _windows.Keys.ToList())
        {
            if (alive.Contains(hwnd)) continue;
            _windows.Remove(hwnd);
            changed = true;
        }
        return changed;
    }

    /// <summary>Esquece tudo (badges desligados).</summary>
    public void Clear()
    {
        _windows.Clear();
        _notifications.Clear();
        _notificationsSeen.Clear();
    }

    /// <summary>Badge de um app juntando as janelas dele e as notificações.</summary>
    public BadgeState Get(string appKey)
    {
        int title = 0;
        bool attention = false;
        foreach (var e in _windows.Values)
        {
            if (!string.Equals(e.AppKey, appKey, StringComparison.OrdinalIgnoreCase)) continue;
            title = Math.Max(title, e.TitleCount);
            attention |= e.Attention;
        }
        int unseen = 0;
        if (_notifications.TryGetValue(appKey, out int n))
            unseen = Math.Max(0, n - (_notificationsSeen.TryGetValue(appKey, out int s) ? s : 0));
        return new BadgeState(Math.Max(title, unseen), attention);
    }

    /// <summary>Badge de um ícone que junta vários apps (ex.: fixado + grupo aberto).</summary>
    public BadgeState Get(IEnumerable<string> appKeys)
    {
        var state = BadgeState.None;
        foreach (var k in appKeys) state = BadgeState.Combine(state, Get(k));
        return state;
    }

    /// <summary>Contagem de uma fonte só, para o diagnóstico.</summary>
    public int CountFrom(BadgeSource source, string appKey) => source switch
    {
        BadgeSource.Title => _windows.Values.Where(e => Same(e, appKey)).Select(e => e.TitleCount).DefaultIfEmpty(0).Max(),
        BadgeSource.Attention => _windows.Values.Count(e => Same(e, appKey) && e.Attention),
        _ => _notifications.TryGetValue(appKey, out int n) ? n : 0,
    };

    private static bool Same(WindowEntry e, string key) => string.Equals(e.AppKey, key, StringComparison.OrdinalIgnoreCase);

    private WindowEntry? Entry(IntPtr hwnd, string appKey, bool create)
    {
        if (_windows.TryGetValue(hwnd, out var e))
        {
            e.AppKey = appKey; // a janela pode ter sido reagrupada
            return e;
        }
        if (!create) return null;
        e = new WindowEntry { AppKey = appKey };
        _windows[hwnd] = e;
        return e;
    }

    private void Prune(IntPtr hwnd, WindowEntry e)
    {
        if (e.TitleCount == 0 && !e.Attention) _windows.Remove(hwnd);
    }
}
