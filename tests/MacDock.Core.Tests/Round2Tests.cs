using MacDock.Core.Dock;
using MacDock.Core.Icons;
using MacDock.Core.Native;
using MacDock.Core.Settings;
using MacDock.Core.Shell;
using MacDock.Core.Windows;

namespace MacDock.Core.Tests;

public class IconNormalizerTests
{
    /// <summary>Bitmap falso 100x100 com um retângulo opaco (ou círculo) desenhado.</summary>
    private static IconBitmap Draw(Func<int, int, bool> opaque, int size = 100)
    {
        var px = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                if (opaque(x, y)) px[(y * size + x) * 4 + 3] = 255;
        return new IconBitmap(size, size, px);
    }

    [Fact]
    public void Limites_CortaMargemTransparente()
    {
        var bmp = Draw((x, y) => x >= 20 && x < 70 && y >= 10 && y < 90);
        Assert.Equal(new PixelRect(20, 10, 50, 80), IconNormalizer.ContentBounds(bmp));
    }

    [Fact]
    public void Limites_ImagemVazia_Null() => Assert.Null(IconNormalizer.ContentBounds(Draw((_, _) => false)));

    [Fact]
    public void QuadradoCheio_EhBloco()
    {
        var bmp = Draw((x, y) => x >= 10 && x < 90 && y >= 10 && y < 90);
        Assert.True(IconNormalizer.IsFullTile(bmp, IconNormalizer.ContentBounds(bmp)!.Value));
    }

    [Fact]
    public void Circulo_NaoEhBloco_VaiParaPlaca()
    {
        var bmp = Draw((x, y) => (x - 50) * (x - 50) + (y - 50) * (y - 50) <= 40 * 40);
        Assert.False(IconNormalizer.IsFullTile(bmp, IconNormalizer.ContentBounds(bmp)!.Value));
    }

    [Fact]
    public void Retangulo_NaoEhBloco()
    {
        var bmp = Draw((x, y) => y >= 30 && y < 70);
        Assert.False(IconNormalizer.IsFullTile(bmp, IconNormalizer.ContentBounds(bmp)!.Value));
    }

    [Fact]
    public void Crop_CopiaRegiao()
    {
        var bmp = Draw((x, y) => x == 5 && y == 7);
        var c = IconNormalizer.Crop(bmp, new PixelRect(5, 7, 2, 2));
        Assert.Equal(2, c.Width);
        Assert.Equal(255, c.Pixels[3]);
        Assert.Equal(0, c.Pixels[7]);
    }

    [Theory]
    [InlineData(200, 100, 64, 64, 32)]
    [InlineData(50, 100, 64, 32, 64)]
    public void Fit_MantemProporcao(int w, int h, double box, double ew, double eh)
    {
        var (fw, fh) = IconNormalizer.Fit(w, h, box);
        Assert.Equal(ew, fw, 6);
        Assert.Equal(eh, fh, 6);
    }
}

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

public class LaunchpadOrderingTests
{
    private static readonly AppIdentity A = new(null, @"C:\a.exe");
    private static readonly AppIdentity B = new(null, @"C:\b.exe");

    [Fact]
    public void Launchpad_DepoisDoPrimeiroFixado()
    {
        var slots = DockOrdering.Build(new[] { A, B }, Array.Empty<KeyValuePair<string, AppIdentity>>(), launchpad: true);
        Assert.Equal(new[] { DockItemKind.Pinned, DockItemKind.Launchpad, DockItemKind.Pinned, DockItemKind.Separator, DockItemKind.Trash },
            slots.Select(s => s.Kind));
    }

    [Fact]
    public void Launchpad_SemFixados_FicaNoInicio()
    {
        var slots = DockOrdering.Build(Array.Empty<AppIdentity>(), Array.Empty<KeyValuePair<string, AppIdentity>>(), launchpad: true);
        Assert.Equal(DockItemKind.Launchpad, slots[0].Kind);
    }

    [Fact]
    public void SemLaunchpad_ComoAntes()
    {
        var slots = DockOrdering.Build(new[] { A }, Array.Empty<KeyValuePair<string, AppIdentity>>());
        Assert.DoesNotContain(slots, s => s.Kind == DockItemKind.Launchpad);
    }
}

public class FullscreenDetectorTests
{
    private static RECT R(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };
    private static readonly RECT Monitor = R(0, 0, 1920, 1080);

    [Fact]
    public void JanelaCobrindoMonitor_EhTelaCheia() => Assert.True(FullscreenDetector.IsFullscreen(R(0, 0, 1920, 1080), Monitor, "Chrome_WidgetWin_1"));

    [Fact]
    public void EdgeMaximizado_NaoEhTelaCheia()
        => Assert.False(FullscreenDetector.IsFullscreen(R(-8, -8, 1928, 1088), Monitor, "Chrome_WidgetWin_1", hasCaption: true, maximized: true));

    [Fact]
    public void VideoEmTelaCheia_SemBarraDeTitulo_EhTelaCheia()
        => Assert.True(FullscreenDetector.IsFullscreen(R(0, 0, 1920, 1080), Monitor, "Chrome_WidgetWin_1", hasCaption: false, maximized: true));

    [Fact]
    public void JogoSemBorda_EhTelaCheia()
        => Assert.True(FullscreenDetector.IsFullscreen(R(0, 0, 1920, 1080), Monitor, "UnrealWindow", hasCaption: false, maximized: false));

    [Fact]
    public void JanelaMaiorQueMonitor_EhTelaCheia() => Assert.True(FullscreenDetector.IsFullscreen(R(-8, -8, 1928, 1088), Monitor, "VideoPlayer"));

    [Fact]
    public void JanelaMaximizadaNormal_NaoEh() => Assert.False(FullscreenDetector.IsFullscreen(R(0, 0, 1920, 1020), Monitor, "Notepad"));

    [Theory]
    [InlineData("Progman")]
    [InlineData("WorkerW")]
    public void AreaDeTrabalho_NaoEh(string cls) => Assert.False(FullscreenDetector.IsFullscreen(R(0, 0, 1920, 1080), Monitor, cls));
}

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

public class DockOverlapTests
{
    private static RECT R(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };
    private static readonly RECT Panel = R(800, 1020, 1120, 1075);

    [Fact]
    public void JanelaMaximizada_CobreODock() => Assert.True(DockOverlap.Overlaps(R(0, 0, 1920, 1080), Panel, "Chrome_WidgetWin_1"));

    [Fact]
    public void JanelaAcima_NaoCobre() => Assert.False(DockOverlap.Overlaps(R(100, 100, 900, 1020), Panel, "Notepad"));

    [Fact]
    public void JanelaAoLado_NaoCobre() => Assert.False(DockOverlap.Overlaps(R(0, 500, 800, 1080), Panel, "Notepad"));

    [Fact]
    public void AreaDeTrabalho_NaoConta() => Assert.False(DockOverlap.Overlaps(R(0, 0, 1920, 1080), Panel, "Progman"));
}

public class NativeTaskbarAndStartupTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 3)]
    [InlineData(3, 3)]
    public void EstadoEscondido_LigaAutohideEPreservaTopo(int original, int expected)
        => Assert.Equal(expected, NativeTaskbar.HiddenState(original));

    [Theory]
    [InlineData(@"C:\Perfil\AppData\Local\Programs\MacDock\MacDock.exe", true)]
    [InlineData(@"C:\proj\src\MacDock.App\bin\Release\net8.0-windows10.0.22621.0\MacDock.exe", false)]
    [InlineData("", false)]
    public void SoRegistraPastaInstalada(string path, bool expected)
        => Assert.Equal(expected, StartupRegistration.IsInstalledPath(path));

    [Fact]
    public void ComandoComAspas() => Assert.Equal("\"C:\\a b\\MacDock.exe\"", StartupRegistration.CommandFor(@"C:\a b\MacDock.exe"));
}

public class RecycleBinStateTests
{
    private const string Full = @"%SystemRoot%\System32\imageres.dll,-54";
    private const string Empty = @"%SystemRoot%\System32\imageres.dll,-55";

    [Fact]
    public void IconeCheio_NaoVazia() => Assert.False(RecycleBinService.IsEmptyFromIcons(Full, Full));

    [Fact]
    public void IconeVazio_Vazia() => Assert.True(RecycleBinService.IsEmptyFromIcons(Empty, Full));

    [Fact]
    public void SemDados_Null() => Assert.Null(RecycleBinService.IsEmptyFromIcons(null, Full));
}
