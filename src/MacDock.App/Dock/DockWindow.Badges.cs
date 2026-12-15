using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MacDock.App.Notifications;
using MacDock.Core.Native;
using MacDock.Core.Notifications;
using MacDock.Core.Windows;

namespace MacDock.App.Dock;

/// <summary>
/// Badges de notificação estilo macOS (número ou ponto vermelho no canto superior direito do ícone).
/// Fontes, todas por evento (sem polling de títulos):
/// <list type="number">
/// <item>Central de Notificações (UserNotificationListener): leitura sob gatilho (toast aparecendo, troca de
/// foco) e rede de segurança de 30 s; o evento NotificationChanged não existe sem pacote.</item>
/// <item>Pedido de atenção: HSHELL_FLASH na janela de shell hook (ponto vermelho).</item>
/// <item>Contagem no título: EVENT_OBJECT_NAMECHANGE do observador que já existe + títulos da enumeração.</item>
/// </list>
/// Desenho: um Image por ícone com bitmap pronto (cache por texto) e o MESMO MatrixTransform do ícone,
/// então ampliação, pulo e arrasto movem o badge sem nenhum trabalho por quadro.
/// Privacidade: só nome do app e número vão para o log; títulos não são guardados (só um hash).
/// </summary>
public partial class DockWindow
{
    // Geometria em frações da caixa do ícone (IconBoxDip), que o Placement escala junto com o ícone.
    private const double BadgeHeightRatio = 0.38;
    private const double BadgeDotRatio = 0.24;
    private const double BadgeCenterX = 0.88, BadgeCenterY = 0.12;

    private readonly BadgeTracker _badgeTracker = new();
    private readonly Dictionary<IntPtr, string> _badgeHwndKey = new();
    private readonly Dictionary<IntPtr, string> _badgeHwndName = new();
    private readonly Dictionary<uint, string> _badgePidKey = new();
    private readonly Dictionary<IntPtr, int> _badgeTitleHash = new();
    private readonly HashSet<IntPtr> _badgePendingAttention = new();
    private readonly Dictionary<string, BitmapSource> _badgeBitmaps = new();
    private readonly Dictionary<uint, bool> _shellExperiencePids = new();
    private List<ToastApp> _toastApps = new();
    private ShellHookWindow? _shellHook;
    private ToastNotificationCounter? _toasts;
    private DispatcherTimer? _toastDebounce;
    private DispatcherTimer? _toastSafety;
    private bool _badgesActive;
    private bool _badgeEventsHooked;

    /// <summary>Badges falsos por índice de item de app (diagnóstico e --teste-fluidez com MACDOCK_BENCH=badges).</summary>
    internal Dictionary<int, BadgeState>? BenchFakeBadges;

    internal bool BadgesActive => _badgesActive;
    internal string BadgeSourcesSummary =>
        $"notificações={(_toasts == null ? "desligada" : _toasts.Status + (_toasts.Available ? (_toasts.EventAvailable ? " (evento)" : " (leitura sob gatilho)") : ""))}; " +
        $"atenção={(_shellHook == null ? "desligada" : _shellHook.IsRegistered ? "ok (shell hook)" : _shellHook.Error)}; " +
        $"título={(_badgesActive ? "ok (EVENT_OBJECT_NAMECHANGE)" : "desligada")}";

    /// <summary>Chamado em Start(): liga o observador e aplica ShowBadges.</summary>
    private void StartBadges()
    {
        if (!_badgeEventsHooked)
        {
            _watcher.WindowEvent += OnBadgeWindowEvent;
            _badgeEventsHooked = true;
        }
        if (BenchMode && Environment.GetEnvironmentVariable("MACDOCK_BENCH") == "badges")
        {
            BenchFakeBadges = new Dictionary<int, BadgeState>();
            for (int i = 0; i < 64; i++) BenchFakeBadges[i] = i % 3 == 0 ? new BadgeState(0, true) : new BadgeState(i * 7 % 140, false);
        }
        ApplyBadgesSetting();
    }

    private void StopBadges()
    {
        DisableBadges();
        if (_badgeEventsHooked) _watcher.WindowEvent -= OnBadgeWindowEvent;
        _badgeEventsHooked = false;
    }

    /// <summary>
    /// Liga ou desliga os badges na hora conforme <c>ShowBadges</c> (a janela de Configurações chama depois de
    /// mudar a opção). Desligado: nenhuma janela de hook, nenhum timer, nenhum badge desenhado.
    /// </summary>
    internal void ApplyBadgesSetting()
    {
        if (_shuttingDown) return;
        if (_settings.ShowBadges) EnableBadges();
        else DisableBadges();
        // Redesenha todos (o tamanho do ícone pode ter mudado junto na tela de Configurações).
        foreach (var item in _items) item.BadgeShown = BadgeState.None;
        foreach (var item in _items) item.Badge?.SetCurrentValue(VisibilityProperty, Visibility.Collapsed);
        UpdateBadgeVisuals();
    }

    private void EnableBadges()
    {
        if (_badgesActive) return;
        _badgesActive = true;

        _shellHook = new ShellHookWindow();
        _shellHook.Event += OnShellHook;
        if (!_shellHook.IsRegistered) Log.Write("Badges: shell hook indisponível (" + _shellHook.Error + ")");

        _toastDebounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(700) };
        _toastDebounce.Tick += (_, _) =>
        {
            _toastDebounce.Stop();
            _ = RefreshToastsAsync();
        };
        _toasts = new ToastNotificationCounter();
        _toasts.Changed += QueueToastRefresh;
        _ = InitToastsAsync(_toasts);

        SyncBadges(_items.SelectMany(i => i.Groups).Distinct().ToList());
    }

    private async Task InitToastsAsync(ToastNotificationCounter toasts)
    {
        bool ok = await toasts.InitAsync(requestAccess: true);
        if (toasts != _toasts || !_badgesActive) return; // desligado enquanto esperava
        Log.Write("Badges: " + BadgeSourcesSummary);
        if (!ok) return;
        // Rede de segurança: notificação dispensada na Central não gera evento visível para nós.
        _toastSafety = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
        _toastSafety.Tick += (_, _) => _ = RefreshToastsAsync();
        _toastSafety.Start();
        await RefreshToastsAsync();
    }

    private void DisableBadges()
    {
        if (!_badgesActive) return;
        _badgesActive = false;
        if (_shellHook != null)
        {
            _shellHook.Event -= OnShellHook;
            _shellHook.Dispose();
            _shellHook = null;
        }
        _toastDebounce?.Stop();
        _toastSafety?.Stop();
        _toastDebounce = _toastSafety = null;
        if (_toasts != null)
        {
            _toasts.Changed -= QueueToastRefresh;
            _toasts.Stop();
            _toasts = null;
        }
        _toastApps = new List<ToastApp>();
        _badgeTracker.Clear();
        _badgeHwndKey.Clear();
        _badgeHwndName.Clear();
        _badgePidKey.Clear();
        _badgeTitleHash.Clear();
        _badgePendingAttention.Clear();
        UpdateBadgeVisuals();
    }

    // ---------------- Eventos ----------------

    private void QueueToastRefresh()
    {
        if (_toastDebounce == null || _toasts is not { Available: true }) return;
        _toastDebounce.Stop();
        _toastDebounce.Start();
    }

    private async Task RefreshToastsAsync()
    {
        var toasts = _toasts;
        if (toasts == null || !_badgesActive) return;
        var apps = await toasts.ReadAsync();
        if (apps == null || toasts != _toasts || !_badgesActive) return;
        _toastApps = apps;
        if (ApplyToastCounts()) UpdateBadgeVisuals();
    }

    private void OnBadgeWindowEvent(WindowEventKind kind, IntPtr hwnd)
    {
        if (!_badgesActive || _shuttingDown) return;
        switch (kind)
        {
            case WindowEventKind.NameChanged:
                if (_badgeHwndKey.TryGetValue(hwnd, out string? key) && UpdateTitleCount(hwnd, key, User32.GetWindowText(hwnd)))
                    UpdateBadgeVisuals();
                break;
            case WindowEventKind.Foreground:
                if (FocusBadge(hwnd)) UpdateBadgeVisuals();
                QueueToastRefresh(); // pode ter vindo da Central (notificação aberta ou dispensada)
                break;
            case WindowEventKind.Destroyed:
                _badgePendingAttention.Remove(hwnd);
                if (_badgeTracker.RemoveWindow(hwnd)) UpdateBadgeVisuals();
                break;
            case WindowEventKind.Shown or WindowEventKind.Hidden:
                if (_toasts is { Available: true } && IsToastWindow(hwnd)) QueueToastRefresh();
                break;
        }
    }

    private void OnShellHook(ShellHookEvent ev, IntPtr hwnd)
    {
        if (!_badgesActive || _shuttingDown) return;
        switch (ev)
        {
            case ShellHookEvent.Flash:
                if (hwnd == User32.GetForegroundWindow()) return; // já está na frente
                if (KeyForWindow(hwnd) is string key)
                {
                    if (_badgeTracker.SetAttention(hwnd, key, true)) UpdateBadgeVisuals();
                }
                else
                {
                    // Janela nova que a enumeração ainda não viu: aplica no próximo Refresh.
                    _badgePendingAttention.Add(hwnd);
                    _refreshDebounce.Stop();
                    _refreshDebounce.Start();
                }
                break;
            case ShellHookEvent.Activated:
                if (FocusBadge(hwnd)) UpdateBadgeVisuals();
                break;
            case ShellHookEvent.Destroyed:
                _badgePendingAttention.Remove(hwnd);
                if (_badgeTracker.RemoveWindow(hwnd)) UpdateBadgeVisuals();
                break;
        }
    }

    /// <summary>A janela do toast do Windows 11 é uma CoreWindow do ShellExperienceHost.</summary>
    private bool IsToastWindow(IntPtr hwnd)
    {
        if (User32.GetClassName(hwnd) != "Windows.UI.Core.CoreWindow") return false;
        User32.GetWindowThreadProcessId(hwnd, out uint pid);
        if (!_shellExperiencePids.TryGetValue(pid, out bool isShell))
        {
            string? exe = Kernel32.GetProcessPath(pid);
            isShell = exe != null && Path.GetFileName(exe).Equals("ShellExperienceHost.exe", StringComparison.OrdinalIgnoreCase);
            if (_shellExperiencePids.Count > 32) _shellExperiencePids.Clear();
            _shellExperiencePids[pid] = isShell;
        }
        return isShell;
    }

    private string? KeyForWindow(IntPtr hwnd)
    {
        if (_badgeHwndKey.TryGetValue(hwnd, out string? key)) return key;
        User32.GetWindowThreadProcessId(hwnd, out uint pid);
        return pid != 0 && _badgePidKey.TryGetValue(pid, out key) ? key : null;
    }

    /// <summary>Focar qualquer janela do app limpa o badge do ícone inteiro (todas as chaves dele).</summary>
    private bool FocusBadge(IntPtr hwnd)
    {
        _badgePendingAttention.Remove(hwnd);
        string? key = KeyForWindow(hwnd);
        if (key == null) return false;
        bool changed = false;
        var item = _items.FirstOrDefault(i => i.IsApp && BadgeKeys(i).Contains(key, StringComparer.OrdinalIgnoreCase));
        if (item == null) return _badgeTracker.Focus(key);
        foreach (string k in BadgeKeys(item)) changed |= _badgeTracker.Focus(k);
        return changed;
    }

    // ---------------- Sincronização com a enumeração ----------------

    /// <summary>Chamado no fim de cada Refresh: janelas novas/fechadas, títulos e notificações por ícone.</summary>
    private void SyncBadges(List<AppGroup> groups)
    {
        if (!_badgesActive)
        {
            if (BenchFakeBadges != null) UpdateBadgeVisuals();
            return;
        }
        _badgeHwndKey.Clear();
        _badgeHwndName.Clear();
        _badgePidKey.Clear();
        foreach (var g in groups)
        {
            foreach (var w in g.Windows)
            {
                _badgeHwndKey[w.Handle] = g.Key;
                _badgeHwndName[w.Handle] = g.DisplayName;
                _badgePidKey.TryAdd(w.ProcessId, g.Key);
            }
        }
        _badgeTracker.RetainWindows(_badgeHwndKey.Keys);
        foreach (var h in _badgeTitleHash.Keys.Where(h => !_badgeHwndKey.ContainsKey(h)).ToList()) _badgeTitleHash.Remove(h);

        foreach (var g in groups)
            foreach (var w in g.Windows)
                UpdateTitleCount(w.Handle, g.Key, w.Title);

        if (_badgePendingAttention.Count > 0)
        {
            IntPtr fg = User32.GetForegroundWindow();
            foreach (var h in _badgePendingAttention.ToList())
            {
                if (!_badgeHwndKey.TryGetValue(h, out string? key)) continue;
                if (h != fg) _badgeTracker.SetAttention(h, key, true);
                _badgePendingAttention.Remove(h);
            }
        }

        ApplyToastCounts();
        UpdateBadgeVisuals();
    }

    /// <summary>Lê a contagem do título (só reprocessa quando o título mudou; guarda o hash, não o texto).</summary>
    private bool UpdateTitleCount(IntPtr hwnd, string key, string? title)
    {
        int hash = (title ?? string.Empty).GetHashCode();
        if (_badgeTitleHash.TryGetValue(hwnd, out int old) && old == hash) return false;
        _badgeTitleHash[hwnd] = hash;
        _badgeHwndName.TryGetValue(hwnd, out string? name);
        return _badgeTracker.SetTitleCount(hwnd, key, TitleBadgeParser.Parse(title, name));
    }

    /// <summary>Distribui as notificações lidas pelos ícones do Dock (apps fora do Dock são ignorados).</summary>
    private bool ApplyToastCounts()
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in _toastApps)
        {
            foreach (var item in _items)
            {
                if (!item.IsApp || !ToastMatches(t, item)) continue;
                string key = item.Pinned?.Identity.Key ?? item.PrimaryGroup?.Key ?? item.Key;
                counts[key] = counts.TryGetValue(key, out int n) ? n + 1 : 1;
                break;
            }
        }
        return _badgeTracker.SetNotificationCounts(counts);
    }

    private static bool ToastMatches(ToastApp t, DockItem item)
    {
        if (item.Pinned != null && NotificationAppMatcher.Matches(t.Aumid, t.Name, item.Pinned.Identity, item.Pinned.Name)) return true;
        foreach (var g in item.Groups)
            if (NotificationAppMatcher.Matches(t.Aumid, t.Name, g.Identity, g.DisplayName)) return true;
        return false;
    }

    private static IEnumerable<string> BadgeKeys(DockItem item)
    {
        if (item.Pinned != null) yield return item.Pinned.Identity.Key;
        foreach (var g in item.Groups) yield return g.Key;
        yield return item.Key;
    }

    // ---------------- Desenho ----------------

    /// <summary>
    /// Aplica o estado de cada ícone. Só mexe no visual quando o badge muda (troca de bitmap); posição e
    /// escala vêm do Placement do ícone, então nada é feito por quadro.
    /// </summary>
    private void UpdateBadgeVisuals()
    {
        int appIndex = -1;
        foreach (var item in _items)
        {
            if (!item.IsApp || item.Placement == null || item.Image == null) continue;
            appIndex++;
            BadgeState state = BadgeState.None;
            if (!_settings.ShowBadges) state = BadgeState.None;
            else if (BenchFakeBadges != null && BenchFakeBadges.TryGetValue(appIndex, out var fake)) state = fake;
            else if (_badgesActive) state = _badgeTracker.Get(BadgeKeys(item));
            if (state.VisualKey == item.BadgeShown.VisualKey && (item.Badge != null || !state.IsVisible))
            {
                item.BadgeShown = state;
                continue;
            }
            item.BadgeShown = state;
            ApplyBadge(item, state);
        }
    }

    private void ApplyBadge(DockItem item, BadgeState state)
    {
        if (!state.IsVisible)
        {
            if (item.Badge != null) item.Badge.Visibility = Visibility.Collapsed;
            return;
        }

        double box = IconBoxDip;
        double dpi = Math.Max(1, VisualTreeHelper.GetDpi(this).DpiScaleX);
        double h = box * (state.IsDot ? BadgeDotRatio : BadgeHeightRatio);
        int hPx = Math.Max(6, (int)Math.Round(h * dpi));
        string cacheKey = state.VisualKey + "|" + hPx;
        if (!_badgeBitmaps.TryGetValue(cacheKey, out var bmp))
        {
            bmp = IconTiles.Badge(state.Text, hPx);
            if (_badgeBitmaps.Count > 128) _badgeBitmaps.Clear();
            _badgeBitmaps[cacheKey] = bmp;
        }

        // Bitmap em pixels físicos → DIPs da caixa do ícone; a borda direita fica fixa, a pílula cresce para a esquerda.
        double scaleToDip = h / hPx;
        double margin = Math.Ceiling(hPx * IconTiles.BadgeMargin) * scaleToDip;
        double w = bmp.PixelWidth * scaleToDip, fullH = bmp.PixelHeight * scaleToDip;
        double pillW = w - margin * 2;
        double right = box * BadgeCenterX + h / 2;
        double left = right - pillW - margin;
        double top = box * BadgeCenterY - h / 2 - margin;

        if (item.Badge == null)
        {
            item.Badge = new Image
            {
                IsHitTestVisible = false,
                Stretch = Stretch.Fill,
                RenderTransformOrigin = new Point(0, 0),
            };
            RenderOptions.SetBitmapScalingMode(item.Badge, BitmapScalingMode.Linear); // bitmap já no tamanho ampliado; Linear custa menos por quadro
            Panel.SetZIndex(item.Badge, 1); // por cima de qualquer ícone vizinho ampliado
            // Some junto quando o ícone escurece, é arrastado ou faz o efeito sumindo.
            item.Badge.SetBinding(OpacityProperty, new Binding(nameof(Image.Opacity)) { Source = item.Image });
            ItemsLayer.Children.Add(item.Badge);
        }

        var offset = new TranslateTransform(left, top);
        var group = new TransformGroup();
        group.Children.Add(offset);
        group.Children.Add(item.Placement!); // mesmo transform do ícone: escala e posição sem trabalho por quadro
        item.Badge.RenderTransform = group;
        item.Badge.Source = bmp;
        item.Badge.Width = w;
        item.Badge.Height = fullH;
        item.Badge.Visibility = Visibility.Visible;
    }

    /// <summary>Tira o badge do Canvas (chamado em RemoveVisuals).</summary>
    private void RemoveBadgeVisual(DockItem item)
    {
        if (item.Badge == null) return;
        BindingOperations.ClearAllBindings(item.Badge);
        ItemsLayer.Children.Remove(item.Badge);
        item.Badge = null;
        item.BadgeShown = BadgeState.None;
    }

    // ---------------- Diagnóstico ----------------

    /// <summary>Badges por app agora (só nome e números), para o --teste-badges.</summary>
    internal List<string> DescribeBadges()
    {
        var lines = new List<string>();
        foreach (var item in _items.Where(i => i.IsApp))
        {
            var s = _badgeTracker.Get(BadgeKeys(item));
            if (!s.IsVisible) continue;
            int title = BadgeKeys(item).Max(k => _badgeTracker.CountFrom(BadgeSource.Title, k));
            int notif = BadgeKeys(item).Max(k => _badgeTracker.CountFrom(BadgeSource.Notifications, k));
            lines.Add($"{item.DisplayName}: badge={(s.IsDot ? "ponto" : s.Text)} (título={title}, notificações={notif}, atenção={(s.Attention ? "sim" : "não")})");
        }
        return lines;
    }

    internal void BenchSetFakeBadges(Dictionary<int, BadgeState> fake)
    {
        BenchFakeBadges = fake;
        UpdateBadgeVisuals();
    }

    internal void BenchHover(Point? cursor)
    {
        BenchCursor = cursor;
        EnsureAnimating();
    }
}
