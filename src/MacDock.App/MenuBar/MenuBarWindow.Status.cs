using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Threading;
using MacDock.Core.MenuBar;
using Forms = System.Windows.Forms;

namespace MacDock.App.MenuBar;

/// <summary>
/// Itens da direita, todos por evento: relógio por um timer de uma vez só agendado para a próxima
/// virada de minuto; rede por NetworkChange; volume por IAudioEndpointVolumeCallback; bateria por
/// PowerModeChanged (o Windows avisa quando a carga ou a tomada mudam).
/// </summary>
internal sealed partial class MenuBarWindow
{
    private DispatcherTimer? _clockTimer;
    private DispatcherTimer? _netDebounce;
    private VolumeMonitor? _volume;
    private int _netVersion;

    private void StartStatus()
    {
        // Relógio
        _clockTimer = new DispatcherTimer(DispatcherPriority.Normal);
        _clockTimer.Tick += (_, _) => UpdateClock();
        UpdateClock();
        Microsoft.Win32.SystemEvents.TimeChanged += OnTimeChanged;
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;

        // Rede (eventos em thread do sistema; junta rajadas de mudanças de endereço)
        _netDebounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
        _netDebounce.Tick += (_, _) =>
        {
            _netDebounce.Stop();
            RefreshNetwork();
        };
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
        RefreshNetwork();

        // Volume
        _volume = new VolumeMonitor();
        _volume.Changed += OnVolumeChanged;
        _volume.DefaultDeviceChanged += OnDefaultAudioDeviceChanged;
        _volume.Start();
        var (level, muted, has) = _volume.Read();
        ApplyVolume(level, muted, has);

        // Bateria (só aparece se existir)
        RefreshBattery();
        RebuildRight();
    }

    private void StopStatus()
    {
        _clockTimer?.Stop();
        _netDebounce?.Stop();
        Microsoft.Win32.SystemEvents.TimeChanged -= OnTimeChanged;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
        if (_volume != null)
        {
            _volume.Changed -= OnVolumeChanged;
            _volume.DefaultDeviceChanged -= OnDefaultAudioDeviceChanged;
            _volume.Dispose();
            _volume = null;
        }
    }

    private bool _hasBattery;

    /// <summary>Monta a direita na ordem de <see cref="MenuBarLayout.RightItems"/>.</summary>
    private void RebuildRight()
    {
        _right.Children.Clear();
        foreach (var item in MenuBarLayout.RightItems(_hasBattery))
        {
            _right.Children.Add(item switch
            {
                StatusItem.Network => _netItem,
                StatusItem.Volume => _volItem,
                StatusItem.Battery => _batItem,
                _ => _clockItem,
            });
        }
        FitAppName();
    }

    // ---- Relógio ----

    private void UpdateClock()
    {
        if (_closed || _clockTimer == null) return;
        DateTime now = DateTime.Now;
        _clockText.Text = MenuBarClock.Format(now);
        _clockItem.ToolTip = MenuBarClock.FormatLong(now);
        _clockTimer.Stop();
        // 30 ms depois da virada: o timer nunca acorda antes do minuto mudar.
        _clockTimer.Interval = MenuBarClock.DelayToNextMinute(now) + TimeSpan.FromMilliseconds(30);
        _clockTimer.Start();
    }

    private void OnTimeChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(UpdateClock);

    private void OnPowerModeChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_closed) return;
            if (e.Mode == Microsoft.Win32.PowerModes.Resume) UpdateClock(); // o timer não conta o tempo suspenso
            RefreshBattery();
        });
    }

    // ---- Rede ----

    private void OnNetworkChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(RestartNetDebounce);

    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e) =>
        Dispatcher.BeginInvoke(RestartNetDebounce);

    private void RestartNetDebounce()
    {
        if (_closed || _netDebounce == null) return;
        _netDebounce.Stop();
        _netDebounce.Start();
    }

    /// <summary>Lê os adaptadores fora da UI (GetIPProperties pode levar alguns ms) e aplica na UI.</summary>
    private void RefreshNetwork()
    {
        int version = ++_netVersion;
        Task.Run(() =>
        {
            NetworkKind kind;
            try
            {
                var list = new List<NetAdapter>();
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    bool gw = false;
                    if (ni.OperationalStatus == OperationalStatus.Up)
                    {
                        foreach (var g in ni.GetIPProperties().GatewayAddresses)
                        {
                            if (g.Address is { } a && !a.Equals(System.Net.IPAddress.Any) && !a.Equals(System.Net.IPAddress.IPv6Any))
                            {
                                gw = true;
                                break;
                            }
                        }
                    }
                    list.Add(new NetAdapter(ni.NetworkInterfaceType, ni.OperationalStatus, gw, ni.Description));
                }
                kind = StatusRules.ClassifyNetwork(list);
            }
            catch (NetworkInformationException)
            {
                kind = NetworkKind.None;
            }
            Dispatcher.BeginInvoke(() =>
            {
                if (_closed || version != _netVersion) return;
                _netGlyph.Text = kind switch
                {
                    NetworkKind.WiFi => "",
                    NetworkKind.Ethernet => "",
                    NetworkKind.Other => "",
                    _ => "",
                };
                _netGlyph.Opacity = kind == NetworkKind.None ? 0.6 : 1;
                _netItem.ToolTip = StatusRules.NetworkTooltip(kind);
                NetworkKindShown = kind;
            });
        });
    }

    internal NetworkKind NetworkKindShown { get; private set; }

    // ---- Volume ----

    private void OnVolumeChanged(float level, bool muted, bool has) =>
        Dispatcher.BeginInvoke(() => ApplyVolume(level, muted, has));

    private void OnDefaultAudioDeviceChanged() => Dispatcher.BeginInvoke(() =>
    {
        if (_closed || _volume == null) return;
        _volume.Rebind();
        var (level, muted, has) = _volume.Read();
        ApplyVolume(level, muted, has);
    });

    private void ApplyVolume(float level, bool muted, bool has)
    {
        if (_closed) return;
        _volGlyph.Text = !has ? "" : StatusRules.VolumeLevel(level, muted) switch
        {
            0 => "",
            1 => "",
            2 => "",
            _ => "",
        };
        _volGlyph.Opacity = has ? 1 : 0.6;
        _volItem.ToolTip = StatusRules.VolumeTooltip(level, muted, has);
    }

    // ---- Bateria ----

    private void RefreshBattery()
    {
        var ps = Forms.SystemInformation.PowerStatus;
        bool has = !ps.BatteryChargeStatus.HasFlag(Forms.BatteryChargeStatus.NoSystemBattery)
                   && ps.BatteryChargeStatus != Forms.BatteryChargeStatus.Unknown;
        if (has)
        {
            float f = ps.BatteryLifePercent;
            bool charging = ps.BatteryChargeStatus.HasFlag(Forms.BatteryChargeStatus.Charging);
            bool onAc = ps.PowerLineStatus == Forms.PowerLineStatus.Online;
            int step = StatusRules.BatteryStep(f);
            _batGlyph.Text = charging || onAc
                ? (step >= 10 ? "" : step == 9 ? "" : ((char)(0xE85A + step)).ToString())
                : (step >= 10 ? "" : ((char)(0xE850 + step)).ToString());
            _batText.Text = StatusRules.Percent(f) + "%";
            _batItem.ToolTip = StatusRules.BatteryTooltip(f, charging, onAc);
        }
        if (has != _hasBattery)
        {
            _hasBattery = has;
            RebuildRight();
        }
    }

    // ---- Cliques ----

    /// <summary>Rede, volume e bateria: Configurações rápidas do Windows (Win+A).</summary>
    private void OpenQuickSettings()
    {
        CloseOpenMenu();
        if (!MenuBarNative.SendWinShortcut(MenuBarNative.VK_A)) Log.Write("Barra de menu: SendInput (Win+A) falhou.");
    }

    /// <summary>Relógio: central de notificações e calendário (Win+N).</summary>
    private void OpenNotificationCenter()
    {
        CloseOpenMenu();
        if (!MenuBarNative.SendWinShortcut(MenuBarNative.VK_N)) Log.Write("Barra de menu: SendInput (Win+N) falhou.");
    }
}
