using MacDock.Core.Settings;

namespace MacDock.Core.Tests;

public sealed class SettingsRulesTests
{
    [Theory]
    [InlineData(10, 24)]
    [InlineData(24, 24)]
    [InlineData(42.4, 42)]
    [InlineData(42.6, 43)]
    [InlineData(128, 128)]
    [InlineData(500, 128)]
    public void TamanhoDoIcone_FicaEntre24E128EmInteiros(double input, double expected)
    {
        Assert.Equal(expected, SettingsRules.ClampIconSize(input));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void TamanhoDoIcone_ValorInvalido_VoltaAoPadrao(double input)
    {
        Assert.Equal(DockSettings.DefaultIconSize, SettingsRules.ClampIconSize(input));
    }

    [Theory]
    [InlineData(0.5, 1.0)]
    [InlineData(1.0, 1.0)]
    [InlineData(1.8, 1.8)]
    [InlineData(2.123, 2.12)]
    [InlineData(3.0, 3.0)]
    [InlineData(7.0, 3.0)]
    public void EscalaMaxima_FicaEntre1E3ComDuasCasas(double input, double expected)
    {
        Assert.Equal(expected, SettingsRules.ClampMaxScale(input), 3);
    }

    [Fact]
    public void EscalaMaxima_NaN_VoltaAoPadrao()
    {
        Assert.Equal(new DockSettings().MaxScale, SettingsRules.ClampMaxScale(double.NaN));
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(1, 30)]
    [InlineData(29, 30)]
    [InlineData(30, 30)]
    [InlineData(144, 144)]
    [InlineData(1000, 1000)]
    [InlineData(5000, 1000)]
    public void LimiteDeQuadros_ZeroESemLimite_SenaoEntre30E1000(int input, int expected)
    {
        Assert.Equal(expected, SettingsRules.NormalizeFps(input));
    }

    [Fact]
    public void LimiteDeQuadros_TextoDaInterface()
    {
        Assert.Equal("Máximo da tela", SettingsRules.DescribeFps(0));
        Assert.Equal("120 fps", SettingsRules.DescribeFps(120));
        Assert.Equal("30 fps", SettingsRules.DescribeFps(10));
    }

    [Fact]
    public void LimitesDaRegra_BatemComONormalizeDasSettings()
    {
        var s = new DockSettings { IconSize = 999, MaxScale = 9, MaxFps = 9999 };
        s.Normalize();
        Assert.Equal(SettingsRules.ClampIconSize(999), s.IconSize);
        Assert.Equal(SettingsRules.ClampMaxScale(9), s.MaxScale);
        Assert.Equal(SettingsRules.NormalizeFps(9999), s.MaxFps);
    }

    [Fact]
    public void RestaurarPadroes_MantemFixadosEImportacaoFeita()
    {
        var pinned = new List<PinnedApp>
        {
            new() { Name = "Terminal", LaunchPath = @"C:\a\Terminal.lnk" },
            new() { Name = "Edge", LaunchPath = @"C:\a\Edge.lnk" },
        };
        var s = new DockSettings { Pinned = pinned, PinnedInitialized = true, IconSize = 80, ShowBadges = false };

        SettingsRules.RestoreDefaults(s);

        Assert.Same(pinned, s.Pinned);
        Assert.Equal(2, s.Pinned.Count);
        Assert.Equal("Terminal", s.Pinned[0].Name);
        Assert.True(s.PinnedInitialized);
        Assert.Equal(DockSettings.CurrentVersion, s.Version);
    }

    [Fact]
    public void RestaurarPadroes_VoltaTodasAsOpcoesAoValorDeUmaSettingsNova()
    {
        var s = new DockSettings
        {
            IconSize = 100,
            Magnification = false,
            MaxScale = 2.5,
            ShowLaunchpad = false,
            AutoHide = true,
            ReserveScreenSpace = true,
            FollowMouseAcrossScreens = false,
            MaxFps = 144,
            ShowBadges = false,
            GenieEffect = false,
            HideNativeTaskbar = false,
            StartWithWindows = false,
            SyncTaskbarPins = false,
            ShowMenuBar = true,
        };

        SettingsRules.RestoreDefaults(s);

        var d = new DockSettings();
        foreach (var p in SettingsRules.EditableProperties)
            Assert.Equal(p.GetValue(d), p.GetValue(s));
    }

    [Fact]
    public void RestaurarPadroes_DevolveSoOQueMudou()
    {
        var s = new DockSettings { IconSize = 64, ShowMenuBar = true };

        var changed = SettingsRules.RestoreDefaults(s);

        Assert.Equal(new[] { nameof(DockSettings.IconSize), nameof(DockSettings.ShowMenuBar) }, changed.OrderBy(x => x));
    }

    [Fact]
    public void RestaurarPadroes_JaNoPadrao_NaoMudaNada()
    {
        Assert.Empty(SettingsRules.RestoreDefaults(new DockSettings()));
    }

    [Fact]
    public void OpcoesEditaveis_IncluemBadgesEGenioENaoIncluemFixadosNemVersao()
    {
        var names = SettingsRules.EditableProperties.Select(p => p.Name).ToHashSet();
        Assert.Contains(nameof(DockSettings.ShowBadges), names);
        Assert.Contains(nameof(DockSettings.GenieEffect), names);
        Assert.Contains(nameof(DockSettings.IconSize), names);
        Assert.DoesNotContain(nameof(DockSettings.Pinned), names);
        Assert.DoesNotContain(nameof(DockSettings.PinnedInitialized), names);
        Assert.DoesNotContain(nameof(DockSettings.Version), names);
        Assert.DoesNotContain(nameof(DockSettings.PendingStorePinMerge), names);
    }

    [Fact]
    public void BadgesEGenio_LigadosPorPadrao_SemMudarAVersao()
    {
        var s = new DockSettings();
        Assert.True(s.ShowBadges);
        Assert.True(s.GenieEffect);
        Assert.Equal(5, DockSettings.CurrentVersion);
    }

    [Fact]
    public void ArquivoAntigoSemBadgesEGenio_CarregaComAmbosLigados()
    {
        string dir = Path.Combine(Path.GetTempPath(), "MacDockTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, "{ \"Version\": 5, \"IconSize\": 50, \"PinnedInitialized\": true }");
            var s = new SettingsStore(path).Load();
            Assert.True(s.ShowBadges);
            Assert.True(s.GenieEffect);
            Assert.Equal(50, s.IconSize);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
