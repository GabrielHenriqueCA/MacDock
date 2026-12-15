using MacDock.Core.Dock;
using MacDock.Core.Icons;
using MacDock.Core.Native;
using MacDock.Core.Settings;
using MacDock.Core.Shell;
using MacDock.Core.Windows;

namespace MacDock.Core.Tests;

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
