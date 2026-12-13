using MacDock.Core.Native;
using MacDock.Core.Windows;

namespace MacDock.Core.Tests;

public class WindowFilterTests
{
    private static WindowCandidate Normal(
        string title = "Documento - Bloco de Notas",
        string cls = "Notepad",
        bool visible = true,
        bool cloaked = false,
        long ex = 0,
        long owner = 0,
        uint pid = 100)
        => new(new IntPtr(0x1234), title, cls, visible, cloaked, ex, new IntPtr(owner), pid);

    [Fact]
    public void JanelaNormal_Aparece() => Assert.True(WindowFilter.ShouldShow(Normal()));

    [Fact]
    public void Invisivel_NaoAparece() => Assert.False(WindowFilter.ShouldShow(Normal(visible: false)));

    [Fact]
    public void Cloaked_NaoAparece() => Assert.False(WindowFilter.ShouldShow(Normal(cloaked: true)));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void SemTitulo_NaoAparece(string title) => Assert.False(WindowFilter.ShouldShow(Normal(title: title)));

    [Fact]
    public void ToolWindow_NaoAparece() => Assert.False(WindowFilter.ShouldShow(Normal(ex: User32.WS_EX_TOOLWINDOW)));

    [Fact]
    public void ToolWindowComAppWindow_Aparece()
        => Assert.True(WindowFilter.ShouldShow(Normal(ex: User32.WS_EX_TOOLWINDOW | User32.WS_EX_APPWINDOW)));

    [Fact]
    public void ComDono_NaoAparece() => Assert.False(WindowFilter.ShouldShow(Normal(owner: 0x999)));

    [Fact]
    public void ComDonoMasAppWindow_Aparece()
        => Assert.True(WindowFilter.ShouldShow(Normal(owner: 0x999, ex: User32.WS_EX_APPWINDOW)));

    [Fact]
    public void NoActivate_NaoAparece() => Assert.False(WindowFilter.ShouldShow(Normal(ex: User32.WS_EX_NOACTIVATE)));

    [Theory]
    [InlineData("Shell_TrayWnd")]
    [InlineData("Progman")]
    [InlineData("WorkerW")]
    public void ClassesDoShell_NaoAparecem(string cls) => Assert.False(WindowFilter.ShouldShow(Normal(cls: cls)));

    [Fact]
    public void ProprioProcesso_NaoAparece() => Assert.False(WindowFilter.ShouldShow(Normal(pid: 42), ownProcessId: 42));

    [Fact]
    public void FiltraListaFalsa()
    {
        var all = new[]
        {
            Normal(title: "Edge"),
            Normal(title: "Dica", ex: User32.WS_EX_TOOLWINDOW),
            Normal(title: "Program Manager", cls: "Progman"),
            Normal(title: "Configurações", cloaked: true),
            Normal(title: "Salvar como", owner: 0x55),
            Normal(title: "Explorador de Arquivos", cls: "CabinetWClass"),
        };
        var shown = all.Where(c => WindowFilter.ShouldShow(c)).Select(c => c.Title).ToArray();
        Assert.Equal(new[] { "Edge", "Explorador de Arquivos" }, shown);
    }
}

public class AppIdentityTests
{
    [Fact]
    public void MesmoAumid_Casa()
        => Assert.True(new AppIdentity("MSEdge", null).Matches(new AppIdentity("msedge", @"C:\x\msedge.exe")));

    [Fact]
    public void MesmoExe_Casa()
        => Assert.True(new AppIdentity(null, @"C:\App\a.exe").Matches(new AppIdentity("Outro", @"c:\app\A.EXE")));

    [Fact]
    public void ExeHospedeiro_NaoCasaPorCaminho()
    {
        const string host = @"C:\Windows\System32\ApplicationFrameHost.exe";
        Assert.False(new AppIdentity("App.A", host).Matches(new AppIdentity("App.B", host)));
    }

    [Fact]
    public void SemDados_NaoCasa() => Assert.False(new AppIdentity(null, null).Matches(new AppIdentity(null, null)));

    [Fact]
    public void Chave_PrefereAumid()
    {
        Assert.Equal("aumid:msedge", new AppIdentity("MSEdge", @"C:\e.exe").Key);
        Assert.Equal(@"exe:c:\e.exe", new AppIdentity(null, @"C:\E.exe").Key);
    }
}
