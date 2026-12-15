using MacDock.Core.Dock;
using MacDock.Core.Icons;
using MacDock.Core.Native;
using MacDock.Core.Settings;
using MacDock.Core.Shell;
using MacDock.Core.Windows;

namespace MacDock.Core.Tests;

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
