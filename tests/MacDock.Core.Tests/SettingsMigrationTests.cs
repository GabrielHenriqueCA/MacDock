using MacDock.Core.Dock;
using MacDock.Core.Icons;
using MacDock.Core.Native;
using MacDock.Core.Settings;
using MacDock.Core.Shell;
using MacDock.Core.Windows;

namespace MacDock.Core.Tests;

public class SettingsMigrationTests
{
    [Fact]
    public void V1ComTamanhoPadrao_DiminuiPara42()
    {
        var s = new DockSettings { Version = 1, IconSize = 48 };
        s.Normalize();
        Assert.Equal(42, s.IconSize);
        Assert.Equal(DockSettings.CurrentVersion, s.Version);
    }

    [Fact]
    public void V1ComTamanhoPersonalizado_Mantem()
    {
        var s = new DockSettings { Version = 1, IconSize = 64 };
        s.Normalize();
        Assert.Equal(64, s.IconSize);
    }

    [Fact]
    public void PadroesNovos()
    {
        var s = new DockSettings();
        Assert.True(s.HideNativeTaskbar);
        Assert.True(s.StartWithWindows);
        Assert.True(s.ShowLaunchpad);
        Assert.True(s.SyncTaskbarPins);
        Assert.False(s.ReserveScreenSpace);
        Assert.False(s.AutoHide);
    }

    [Fact]
    public void V2_ViraDockFlutuanteSemOcultar()
    {
        var s = new DockSettings { Version = 2, ReserveScreenSpace = true, AutoHide = true };
        s.Normalize();
        Assert.False(s.ReserveScreenSpace);
        Assert.False(s.AutoHide);
        Assert.Equal(DockSettings.CurrentVersion, s.Version);
    }

    [Fact]
    public void V3_MaximizarNaoEscondeMais()
    {
        var s = new DockSettings { Version = 3, ReserveScreenSpace = false, AutoHide = true };
        s.Normalize();
        Assert.False(s.AutoHide);
        Assert.Equal(DockSettings.CurrentVersion, s.Version);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-5, 0)]
    [InlineData(10, 30)]
    [InlineData(120, 120)]
    [InlineData(5000, 1000)]
    public void LimiteDeQuadros_Normaliza(int given, int expected)
    {
        var s = new DockSettings { MaxFps = given };
        s.Normalize();
        Assert.Equal(expected, s.MaxFps);
    }

    [Fact]
    public void V4_RespeitaEscolhaDoUsuario()
    {
        var s = new DockSettings { Version = 4, ReserveScreenSpace = true, AutoHide = true };
        s.Normalize();
        Assert.True(s.ReserveScreenSpace);
        Assert.True(s.AutoHide);
    }
}
