using System.Net.NetworkInformation;
using MacDock.Core.MenuBar;
using MacDock.Core.Native;

namespace MacDock.Core.Tests;

public class MenuBarClockTests
{
    [Fact]
    public void Formata_data_e_hora_curtas_em_pt_BR()
    {
        Assert.Equal("seg. 14 de dez. 10:42", MenuBarClock.Format(new DateTime(2026, 12, 14, 10, 42, 37)));
    }

    [Theory]
    [InlineData(2026, 1, 4, 9, 5, "dom. 4 de jan. 09:05")]
    [InlineData(2026, 3, 3, 0, 0, "ter. 3 de mar. 00:00")]
    [InlineData(2026, 5, 6, 23, 59, "qua. 6 de mai. 23:59")]
    [InlineData(2026, 10, 1, 12, 30, "qui. 1 de out. 12:30")]
    [InlineData(2026, 2, 27, 18, 7, "sex. 27 de fev. 18:07")]
    [InlineData(2026, 8, 15, 7, 0, "sáb. 15 de ago. 07:00")]
    public void Dias_e_meses_abreviados_em_pt_BR(int y, int mo, int d, int h, int mi, string expected)
    {
        Assert.Equal(expected, MenuBarClock.Format(new DateTime(y, mo, d, h, mi, 0)));
    }

    [Fact]
    public void Formato_nao_depende_da_cultura_da_thread()
    {
        var old = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("en-US");
            Assert.Equal("seg. 14 de dez. 10:42", MenuBarClock.Format(new DateTime(2026, 12, 14, 10, 42, 0)));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = old;
        }
    }

    [Fact]
    public void Formato_longo_da_dica()
    {
        Assert.Equal("segunda-feira, 14 de dezembro de 2026", MenuBarClock.FormatLong(new DateTime(2026, 12, 14)));
        Assert.Equal("sábado, 1 de março de 2025", MenuBarClock.FormatLong(new DateTime(2025, 3, 1)));
    }

    [Fact]
    public void Proximo_minuto_alinhado_a_virada()
    {
        var now = new DateTime(2026, 12, 14, 10, 42, 37, 250);
        var delay = MenuBarClock.DelayToNextMinute(now);
        Assert.Equal(TimeSpan.FromMilliseconds(22750), delay);
        Assert.Equal(new DateTime(2026, 12, 14, 10, 43, 0), now + delay);
    }

    [Fact]
    public void Exatamente_na_virada_espera_um_minuto_inteiro()
    {
        Assert.Equal(TimeSpan.FromMinutes(1), MenuBarClock.DelayToNextMinute(new DateTime(2026, 12, 14, 10, 42, 0)));
    }

    [Fact]
    public void Virada_do_dia_muda_a_data()
    {
        var now = new DateTime(2026, 12, 14, 23, 59, 59, 900);
        var next = now + MenuBarClock.DelayToNextMinute(now);
        Assert.Equal("ter. 15 de dez. 00:00", MenuBarClock.Format(next));
    }
}

public class MenuBarLayoutTests
{
    [Theory]
    [InlineData(1.0, 26)]
    [InlineData(1.25, 33)]
    [InlineData(1.5, 39)]
    [InlineData(1.75, 46)]
    [InlineData(2.0, 52)]
    [InlineData(0, 26)]
    [InlineData(double.NaN, 26)]
    public void Altura_em_pixels_por_escala(double scale, int expected)
    {
        Assert.Equal(expected, MenuBarLayout.HeightPx(scale));
    }

    [Fact]
    public void Faixa_no_topo_do_monitor_com_largura_toda()
    {
        var mon = new RECT { Left = -1920, Top = 0, Right = 0, Bottom = 1080 };
        var r = MenuBarLayout.BarBounds(mon, 1.25);
        Assert.Equal(-1920, r.Left);
        Assert.Equal(0, r.Top);
        Assert.Equal(0, r.Right);
        Assert.Equal(33, r.Bottom);
    }

    [Fact]
    public void Bateria_so_quando_existe_e_relogio_sempre_por_ultimo()
    {
        Assert.Equal(new[] { StatusItem.Network, StatusItem.Volume, StatusItem.Clock }, MenuBarLayout.RightItems(false));
        var withBattery = MenuBarLayout.RightItems(true);
        Assert.Contains(StatusItem.Battery, withBattery);
        Assert.Equal(StatusItem.Clock, withBattery[^1]);
        Assert.Equal(StatusItem.Network, withBattery[0]);
    }

    [Fact]
    public void Nome_do_app_nao_invade_os_icones_da_direita()
    {
        double w = MenuBarLayout.AppNameMaxWidth(1920, 300);
        Assert.Equal(1920 - MenuBarLayout.LeftFixedDip - 300 - MenuBarLayout.MiddleGapDip, w);
        Assert.Equal(MenuBarLayout.MinAppNameDip, MenuBarLayout.AppNameMaxWidth(300, 400));
    }

    [Fact]
    public void Nome_longo_vira_reticencias()
    {
        Assert.Equal("Microsoft Edge", MenuBarLayout.FitAppName("  Microsoft Edge "));
        string cut = MenuBarLayout.FitAppName(new string('a', 60), 40);
        Assert.Equal(40, cut.Length);
        Assert.EndsWith("…", cut);
        Assert.Equal(string.Empty, MenuBarLayout.FitAppName(null));
    }
}

public class ActiveAppChooserTests
{
    private static readonly IntPtr Hwnd = new(0x1234);

    [Fact]
    public void Sem_janela_ou_do_proprio_MacDock_mantem_o_anterior()
    {
        Assert.Equal(ActiveAppKind.Keep, ActiveAppChooser.Classify(IntPtr.Zero, "Chrome_WidgetWin_1", false));
        Assert.Equal(ActiveAppKind.Keep, ActiveAppChooser.Classify(Hwnd, "HwndWrapper[MacDock;;1]", true));
    }

    [Theory]
    [InlineData("Shell_TrayWnd")]
    [InlineData("Windows.UI.Core.CoreWindow")]
    [InlineData("XamlExplorerHostIslandWindow")]
    [InlineData("ForegroundStaging")]
    [InlineData("#32768")]
    [InlineData("MultitaskingViewFrame")]
    public void Janelas_passageiras_do_shell_mantem_o_anterior(string cls)
    {
        Assert.Equal(ActiveAppKind.Keep, ActiveAppChooser.Classify(Hwnd, cls, false));
    }

    [Theory]
    [InlineData("Progman")]
    [InlineData("WorkerW")]
    public void Area_de_trabalho_vira_Explorador(string cls)
    {
        Assert.Equal(ActiveAppKind.Desktop, ActiveAppChooser.Classify(Hwnd, cls, false));
    }

    [Theory]
    [InlineData("Chrome_WidgetWin_1")]
    [InlineData("CabinetWClass")]
    [InlineData("ApplicationFrameWindow")]
    [InlineData(null)]
    public void Janela_comum_e_app(string? cls)
    {
        Assert.Equal(ActiveAppKind.App, ActiveAppChooser.Classify(Hwnd, cls, false));
    }

    [Fact]
    public void Nome_prefere_o_do_Dock_depois_descricao_depois_arquivo()
    {
        Assert.Equal("Microsoft Edge", ActiveAppChooser.ChooseName("Microsoft Edge", "Edge desc", @"C:\x\msedge.exe"));
        Assert.Equal("Bloco de Notas", ActiveAppChooser.ChooseName(" ", " Bloco de Notas ", @"C:\x\notepad.exe"));
        Assert.Equal("notepad", ActiveAppChooser.ChooseName(null, null, @"C:\x\notepad.exe"));
        Assert.Null(ActiveAppChooser.ChooseName(null, "", "  "));
    }

    [Theory]
    [InlineData("Progman", true)]
    [InlineData("WorkerW", true)]
    [InlineData("Shell_TrayWnd", true)]
    [InlineData("Chrome_WidgetWin_1", false)]
    [InlineData(null, false)]
    public void Encerrar_nunca_atinge_a_area_de_trabalho(string? cls, bool prot)
    {
        Assert.Equal(prot, ActiveAppChooser.IsProtectedShellWindow(cls));
    }
}

public class StatusRulesTests
{
    private static NetAdapter A(NetworkInterfaceType t, bool up = true, bool gw = true, string d = "Intel adapter") =>
        new(t, up ? OperationalStatus.Up : OperationalStatus.Down, gw, d);

    [Fact]
    public void Rede_sem_adaptador_ativo_e_sem_rede()
    {
        Assert.Equal(NetworkKind.None, StatusRules.ClassifyNetwork(Array.Empty<NetAdapter>()));
        Assert.Equal(NetworkKind.None, StatusRules.ClassifyNetwork(new[]
        {
            A(NetworkInterfaceType.Wireless80211, up: false),
            A(NetworkInterfaceType.Ethernet, gw: false),
            A(NetworkInterfaceType.Loopback),
        }));
    }

    [Fact]
    public void WiFi_e_cabo()
    {
        Assert.Equal(NetworkKind.WiFi, StatusRules.ClassifyNetwork(new[] { A(NetworkInterfaceType.Wireless80211) }));
        Assert.Equal(NetworkKind.Ethernet, StatusRules.ClassifyNetwork(new[] { A(NetworkInterfaceType.Ethernet) }));
        Assert.Equal(NetworkKind.Ethernet, StatusRules.ClassifyNetwork(new[]
        {
            A(NetworkInterfaceType.Wireless80211), A(NetworkInterfaceType.GigabitEthernet),
        }));
    }

    [Fact]
    public void Adaptador_virtual_nao_vira_cabo()
    {
        Assert.Equal(NetworkKind.WiFi, StatusRules.ClassifyNetwork(new[]
        {
            A(NetworkInterfaceType.Ethernet, d: "Hyper-V Virtual Ethernet Adapter"),
            A(NetworkInterfaceType.Ethernet, d: "TAP-Windows Adapter V9 (VPN)"),
            A(NetworkInterfaceType.Wireless80211),
        }));
    }

    [Fact]
    public void Outros_meios_contam_como_conectado()
    {
        Assert.Equal(NetworkKind.Other, StatusRules.ClassifyNetwork(new[] { A(NetworkInterfaceType.Wwanpp) }));
        Assert.Equal("Sem rede", StatusRules.NetworkTooltip(NetworkKind.None));
        Assert.Equal("Conectado por Wi-Fi", StatusRules.NetworkTooltip(NetworkKind.WiFi));
    }

    [Theory]
    [InlineData(0.5f, true, 0)]
    [InlineData(0f, false, 0)]
    [InlineData(0.004f, false, 0)]
    [InlineData(0.2f, false, 1)]
    [InlineData(0.5f, false, 2)]
    [InlineData(0.67f, false, 3)]
    [InlineData(1f, false, 3)]
    [InlineData(float.NaN, false, 0)]
    public void Nivel_do_icone_de_volume(float v, bool muted, int expected)
    {
        Assert.Equal(expected, StatusRules.VolumeLevel(v, muted));
    }

    [Fact]
    public void Dicas_de_volume()
    {
        Assert.Equal("Volume: 45%", StatusRules.VolumeTooltip(0.449f, false, true));
        Assert.Equal("Volume: mudo", StatusRules.VolumeTooltip(0.8f, true, true));
        Assert.Equal("Sem saída de áudio", StatusRules.VolumeTooltip(0f, false, false));
    }

    [Theory]
    [InlineData(0f, 0)]
    [InlineData(0.09f, 0)]
    [InlineData(0.1f, 1)]
    [InlineData(0.55f, 5)]
    [InlineData(1f, 10)]
    [InlineData(1.5f, 10)]
    public void Degrau_da_bateria(float f, int step)
    {
        Assert.Equal(step, StatusRules.BatteryStep(f));
    }

    [Fact]
    public void Dicas_de_bateria()
    {
        Assert.Equal("Bateria: 80% (carregando)", StatusRules.BatteryTooltip(0.8f, true, true));
        Assert.Equal("Bateria: 100% (na tomada)", StatusRules.BatteryTooltip(1f, false, true));
        Assert.Equal("Bateria: 37%", StatusRules.BatteryTooltip(0.37f, false, false));
    }
}

public class MenuBarSettingsTests
{
    [Fact]
    public void Barra_de_menu_desligada_por_padrao_e_em_configuracoes_antigas()
    {
        Assert.False(new MacDock.Core.Settings.DockSettings().ShowMenuBar);
        var old = System.Text.Json.JsonSerializer.Deserialize<MacDock.Core.Settings.DockSettings>("{\"Version\":4,\"IconSize\":42}")!;
        old.Normalize();
        Assert.False(old.ShowMenuBar);
        var on = System.Text.Json.JsonSerializer.Deserialize<MacDock.Core.Settings.DockSettings>("{\"Version\":4,\"ShowMenuBar\":true}")!;
        on.Normalize();
        Assert.True(on.ShowMenuBar);
    }
}
