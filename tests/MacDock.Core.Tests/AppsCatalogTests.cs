using MacDock.Core.Dock;
using MacDock.Core.Icons;
using MacDock.Core.Native;
using MacDock.Core.Settings;
using MacDock.Core.Shell;
using MacDock.Core.Windows;

namespace MacDock.Core.Tests;

public class AppsCatalogTests
{
    [Theory]
    [InlineData("Visual Studio Code", "Microsoft.VisualStudioCode", null, true)]
    [InlineData("Calculadora", "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", null, true)]
    [InlineData("Desinstalar Foo", "{GUID}\\Foo\\unins000.exe", null, false)]
    [InlineData("Uninstall Bar", "Bar.Uninstall", null, false)]
    [InlineData("Site da Foo", "https://foo.com", null, false)]
    [InlineData("Leia-me", "{GUID}\\Foo\\readme.txt", null, false)]
    [InlineData("Manual", "x", @"C:\Foo\manual.pdf", false)]
    [InlineData("Foo", "x", @"C:\Foo\foo.exe", true)]
    public void FiltraSoApps(string name, string parsing, string? target, bool expected)
        => Assert.Equal(expected, AppsCatalog.IsLaunchable(new AppEntry(name, parsing, null, target)));

    [Theory]
    [InlineData("Editor do Registro", @"C:\WINDOWS\regedit.exe", false)]
    [InlineData("Serviços", @"C:\WINDOWS\system32\services.msc", false)]
    [InlineData("Linha de comandos", @"C:\WINDOWS\system32\cmd.exe", false)]
    [InlineData("Executar", "::{2559A1F3-21D7-11D4-BDAF-00C04F60B9F0}", false)]
    [InlineData("Python 3.14", @"C:\Perfil\AppData\Local\Python\python.exe", false)]
    [InlineData("Node.js", @"C:\Program Files\nodejs\node.exe", false)]
    [InlineData("Check for FxSound updates", @"C:\Program Files\FxSound\updater.exe", false)]
    [InlineData("Gestor de Tarefas", @"C:\WINDOWS\system32\taskmgr.exe", true)]
    [InlineData("Discord", @"C:\Perfil\AppData\Local\Discord\Discord.exe", true)]
    [InlineData("Wallpaper Engine", "steam://rungameid/431960", true)]
    public void SoAppsInstalados_SemFerramentasDoSistema(string name, string target, bool expected)
        => Assert.Equal(expected, AppsCatalog.IsLaunchable(new AppEntry(name, "x", null, target), @"C:\Windows"));

    [Fact]
    public void AtalhoOrfao_SaiDaLista()
    {
        var gone = new AppEntry("Velho", "x", null, @"C:\Program Files\Velho\velho.exe");
        var store = new AppEntry("Calculadora", "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", null, null);
        var steam = new AppEntry("Jogo", "steam://rungameid/1", null, "steam://rungameid/1");
        Assert.False(AppsCatalog.IsInstalled(gone, _ => false));
        Assert.True(AppsCatalog.IsInstalled(gone, _ => true));
        Assert.True(AppsCatalog.IsInstalled(store, _ => false));
        Assert.True(AppsCatalog.IsInstalled(steam, _ => false));
    }

    [Fact]
    public void Ordena_SemDuplicar()
    {
        var list = AppsCatalog.Sort(new[]
        {
            new AppEntry("Zoom", "z", null, null),
            new AppEntry("árvore", "a", null, null),
            new AppEntry("Bloco de Notas", "b", null, null),
            new AppEntry("Zoom (cópia)", "z", null, null),
        });
        Assert.Equal(new[] { "árvore", "Bloco de Notas", "Zoom" }, list.Select(a => a.Name));
    }

    [Fact]
    public void ParaFixado_UsaAppsFolder()
    {
        var p = new AppEntry("Foo", "{GUID}\\foo.exe", null, @"C:\Foo\foo.exe").ToPinned();
        Assert.Equal("shell:AppsFolder\\{GUID}\\foo.exe", p.LaunchPath);
        Assert.Equal(@"C:\Foo\foo.exe", p.ExePath);
    }
}
