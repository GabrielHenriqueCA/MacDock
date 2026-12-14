using MacDock.Core.Setup;

namespace MacDock.Core.Tests;

public class InstallPlanTests
{
    private const string Install = @"C:\Perfil\AppData\Local\Programs\MacDock";

    [Theory]
    [InlineData(@"C:\Perfil\Downloads\MacDock-Setup-1.0.0-win-x64.exe")]
    [InlineData(@"D:\repo\dist\MacDock-Setup-1.0.0-win-x64.exe")]
    [InlineData(@"C:\Perfil\Desktop\pacote\MacDock.exe")]
    public void Exe_baixado_oferece_instalar(string exe) =>
        Assert.Equal(StartupAction.OfferInstall, InstallPlan.Decide(exe, Array.Empty<string>(), Install));

    [Theory]
    [InlineData(@"C:\Perfil\AppData\Local\Programs\MacDock\MacDock.exe")]
    [InlineData(@"c:\perfil\appdata\local\programs\macdock\MACDOCK.EXE")]
    [InlineData(@"C:/Perfil/AppData/Local/Programs/MacDock/MacDock.exe")]
    public void Copia_instalada_abre_o_dock(string exe) =>
        Assert.Equal(StartupAction.RunDock, InstallPlan.Decide(exe, Array.Empty<string>(), Install + @"\"));

    [Theory]
    [InlineData(@"D:\repo\src\MacDock.App\bin\Release\net8.0-windows10.0.22621.0\MacDock.exe")]
    [InlineData(@"D:\repo\src\MacDock.App\obj\Release\MacDock.exe")]
    public void Build_de_desenvolvimento_nao_instala(string exe) =>
        Assert.Equal(StartupAction.RunDock, InstallPlan.Decide(exe, Array.Empty<string>(), Install));

    [Theory]
    [InlineData("--teste-launchpad")]
    [InlineData("--teste-fluidez")]
    [InlineData("--teste-seletor")]
    [InlineData("--teste-instalador")]
    [InlineData("--listar-apps")]
    public void Flags_de_teste_nao_instalam(string flag) =>
        Assert.Equal(StartupAction.RunDock, InstallPlan.Decide(@"C:\Perfil\Downloads\MacDock.exe", new[] { flag }, Install));

    [Fact]
    public void Desinstalar_tem_prioridade()
    {
        Assert.Equal(StartupAction.Uninstall, InstallPlan.Decide(Install + @"\MacDock.exe", new[] { "--desinstalar" }, Install));
        Assert.Equal(StartupAction.Uninstall, InstallPlan.Decide(@"C:\Perfil\Downloads\MacDock.exe", new[] { "--DESINSTALAR" }, Install));
    }

    [Fact]
    public void Sem_caminho_abre_o_dock() =>
        Assert.Equal(StartupAction.RunDock, InstallPlan.Decide(null, Array.Empty<string>(), Install));

    [Theory]
    [InlineData(1, 0)]
    [InlineData(3, 2)]
    [InlineData(2, 2)]
    [InlineData(0, 0)]
    public void Desinstalar_deixa_a_barra_sem_autohide(int current, int expected) =>
        Assert.Equal(expected, MacDock.Core.Shell.NativeTaskbar.VisibleState(current));

    [Fact]
    public void UninstallString_tem_aspas_e_flag() =>
        Assert.Equal("\"C:\\A B\\MacDock.exe\" --desinstalar", InstallPlan.UninstallString(@"C:\A B\MacDock.exe"));

    [Fact]
    public void DisplayVersion_sem_revisao_nem_hash()
    {
        Assert.Equal("1.0.0", InstallPlan.DisplayVersion("1.0.0+abc123", null));
        Assert.Equal("1.0.0", InstallPlan.DisplayVersion(null, new Version(1, 0, 0, 0)));
        Assert.Equal("2.1", InstallPlan.DisplayVersion("", new Version(2, 1)));
    }

    [Fact]
    public void EstimatedSize_em_KB_arredonda_para_cima()
    {
        Assert.Equal(1, InstallPlan.EstimatedSizeKb(0));
        Assert.Equal(1, InstallPlan.EstimatedSizeKb(1024));
        Assert.Equal(2, InstallPlan.EstimatedSizeKb(1025));
        Assert.Equal(90 * 1024, InstallPlan.EstimatedSizeKb(90L * 1024 * 1024));
    }

    [Theory]
    [InlineData("MacDock.dll", true)]
    [InlineData("MacDock.Core.pdb", true)]
    [InlineData("MacDock.deps.json", true)]
    [InlineData("MacDock.runtimeconfig.json", true)]
    [InlineData("MacDock.exe", false)]
    [InlineData("Uninstall-MacDock.ps1", false)]
    [InlineData("settings.json", false)]
    public void Restos_de_instalacao_antiga(string name, bool leftover) =>
        Assert.Equal(leftover, InstallPlan.IsLegacyLeftover(name));

    [Theory]
    [InlineData(Install, true)]
    [InlineData(Install + @"\", true)]
    [InlineData(@"C:\Perfil\AppData\Local\Programs", false)]
    [InlineData(@"C:\Perfil\AppData\Local\Programs\MacDock\..", false)]
    [InlineData(@"C:\Perfil\AppData\Local\Programs\MacDock\sub", false)]
    [InlineData(@"C:\Perfil", false)]
    [InlineData(@"C:\", false)]
    [InlineData("", false)]
    [InlineData(@"Programs\MacDock", false)]
    [InlineData("C:\\Perfil\\AppData\\Local\\Programs\\MacDock\" & del x", false)]
    public void So_apaga_a_pasta_de_instalacao(string folder, bool ok) =>
        Assert.Equal(ok, InstallPlan.IsSafeFolderToRemove(folder, Install));

    [Fact]
    public void Pasta_de_instalacao_errada_nao_passa_mesmo_se_igual()
    {
        // Se a "pasta de instalação" calculada vier errada (ex.: raiz do perfil), nada é apagado.
        Assert.False(InstallPlan.IsSafeFolderToRemove(@"C:\Perfil", @"C:\Perfil"));
    }

    [Fact]
    public void Comando_de_remocao_tem_caminho_entre_aspas()
    {
        string cmd = InstallPlan.RemoveFolderCommand(Install + @"\", Install);
        Assert.EndsWith("rmdir /s /q \"" + Install + "\"", cmd);
        Assert.Throws<ArgumentException>(() => InstallPlan.RemoveFolderCommand(@"C:\Perfil", Install));
    }
}
