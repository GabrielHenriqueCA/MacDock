using System.Net.NetworkInformation;

namespace MacDock.Core.MenuBar;

public enum NetworkKind
{
    None,
    WiFi,
    Ethernet,
    /// <summary>Conectado por outro meio (celular, PPP).</summary>
    Other,
}

/// <summary>Adaptador de rede resumido (só o que importa para o ícone).</summary>
public sealed record NetAdapter(NetworkInterfaceType Type, OperationalStatus Status, bool HasGateway, string Description);

/// <summary>Regras puras dos ícones de rede, volume e bateria.</summary>
public static class StatusRules
{
    private static readonly string[] VirtualHints =
    {
        "virtual", "hyper-v", "vmware", "virtualbox", "vpn", "tap-", "tunnel", "loopback", "wsl", "pseudo",
        "bluetooth",
    };

    /// <summary>
    /// Cabo tem prioridade sobre Wi-Fi (como o Windows). Só conta adaptador ativo com gateway (internet ou
    /// rede local roteada); adaptadores virtuais (Hyper-V, VPN, WSL) não viram "cabo".
    /// </summary>
    public static NetworkKind ClassifyNetwork(IEnumerable<NetAdapter> adapters)
    {
        bool wifi = false, ethernet = false, other = false;
        foreach (var a in adapters)
        {
            if (a.Status != OperationalStatus.Up || !a.HasGateway) continue;
            if (a.Type is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            string d = (a.Description ?? string.Empty).ToLowerInvariant();
            if (VirtualHints.Any(d.Contains)) continue;
            switch (a.Type)
            {
                case NetworkInterfaceType.Wireless80211:
                    wifi = true;
                    break;
                case NetworkInterfaceType.Ethernet:
                case NetworkInterfaceType.GigabitEthernet:
                case NetworkInterfaceType.FastEthernetT:
                case NetworkInterfaceType.FastEthernetFx:
                case NetworkInterfaceType.Ethernet3Megabit:
                    ethernet = true;
                    break;
                default:
                    other = true;
                    break;
            }
        }
        return ethernet ? NetworkKind.Ethernet : wifi ? NetworkKind.WiFi : other ? NetworkKind.Other : NetworkKind.None;
    }

    public static string NetworkTooltip(NetworkKind kind) => kind switch
    {
        NetworkKind.WiFi => "Conectado por Wi-Fi",
        NetworkKind.Ethernet => "Conectado por cabo",
        NetworkKind.Other => "Conectado",
        _ => "Sem rede",
    };

    /// <summary>Nível do ícone de volume: 0 = mudo, 1 a 3 = ondas.</summary>
    public static int VolumeLevel(float scalar, bool muted)
    {
        if (muted || float.IsNaN(scalar) || scalar <= 0.005f) return 0;
        if (scalar < 0.34f) return 1;
        if (scalar < 0.67f) return 2;
        return 3;
    }

    public static int Percent(float scalar)
    {
        if (float.IsNaN(scalar)) return 0;
        return (int)Math.Round(Math.Clamp(scalar, 0f, 1f) * 100, MidpointRounding.AwayFromZero);
    }

    public static string VolumeTooltip(float scalar, bool muted, bool hasDevice) =>
        !hasDevice ? "Sem saída de áudio" : muted ? "Volume: mudo" : $"Volume: {Percent(scalar)}%";

    /// <summary>Degrau do ícone de bateria (0 a 10), arredondado para baixo como o Windows.</summary>
    public static int BatteryStep(float fraction)
    {
        if (float.IsNaN(fraction)) return 0;
        return (int)Math.Floor(Math.Clamp(fraction, 0f, 1f) * 10 + 0.0001f);
    }

    public static string BatteryTooltip(float fraction, bool charging, bool onAc)
    {
        int p = Percent(fraction);
        if (charging) return $"Bateria: {p}% (carregando)";
        return onAc ? $"Bateria: {p}% (na tomada)" : $"Bateria: {p}%";
    }
}
