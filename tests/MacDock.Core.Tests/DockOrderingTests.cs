using MacDock.Core.Dock;
using MacDock.Core.Windows;

namespace MacDock.Core.Tests;

public class DockOrderingTests
{
    private static readonly AppIdentity Edge = new("MSEdge", @"C:\Edge\msedge.exe");
    private static readonly AppIdentity Explorer = new("Microsoft.Windows.Explorer", @"C:\Windows\explorer.exe");
    private static readonly AppIdentity Code = new(null, @"C:\Code\Code.exe");
    private static readonly AppIdentity Spotify = new("SpotifyAB.SpotifyMusic", @"C:\WindowsApps\Spotify.exe");

    private static KeyValuePair<string, AppIdentity> Run(AppIdentity id) => new(id.Key, id);

    [Fact]
    public void SemAbertos_FixadosSeparadorLixeira()
    {
        var slots = DockOrdering.Build(new[] { Explorer, Edge }, Array.Empty<KeyValuePair<string, AppIdentity>>());
        Assert.Equal(new[] { DockItemKind.Pinned, DockItemKind.Pinned, DockItemKind.Separator, DockItemKind.Trash },
            slots.Select(s => s.Kind));
    }

    [Fact]
    public void AbertoFixado_ViraBolinhaNoFixado()
    {
        var slots = DockOrdering.Build(new[] { Explorer, Edge }, new[] { Run(new AppIdentity(null, @"c:\edge\MSEDGE.exe")) });
        Assert.Single(slots[1].GroupKeys);
        Assert.Empty(slots[0].GroupKeys);
        Assert.DoesNotContain(slots, s => s.Kind == DockItemKind.Running);
    }

    [Fact]
    public void AbertosNaoFixados_EntreSeparadores()
    {
        var slots = DockOrdering.Build(new[] { Explorer }, new[] { Run(Code), Run(Spotify), Run(Explorer) });
        Assert.Equal(new[]
        {
            DockItemKind.Pinned, DockItemKind.Separator, DockItemKind.Running, DockItemKind.Running,
            DockItemKind.Separator, DockItemKind.Trash,
        }, slots.Select(s => s.Kind));
        Assert.Equal(Code.Key, slots[2].GroupKeys[0]);
        Assert.Equal(Spotify.Key, slots[3].GroupKeys[0]);
        Assert.Equal(0, slots[0].PinnedIndex);
    }

    [Fact]
    public void LixeiraSempreNoFim()
    {
        var slots = DockOrdering.Build(Array.Empty<AppIdentity>(), new[] { Run(Code) });
        Assert.Equal(DockItemKind.Trash, slots[^1].Kind);
    }

    [Fact]
    public void OrdemEstavel_MantemAnterioresEAcrescentaNovos()
    {
        var order = DockOrdering.StableOrder(new[] { "a", "b", "c" }, new[] { "c", "d", "a" });
        Assert.Equal(new[] { "a", "c", "d" }, order);
    }

    [Fact]
    public void OrdemEstavel_SemDuplicar()
    {
        var order = DockOrdering.StableOrder(Array.Empty<string>(), new[] { "x", "x", "y" });
        Assert.Equal(new[] { "x", "y" }, order);
    }

    [Theory]
    [InlineData(0, 2, "b,c,a")]
    [InlineData(2, 0, "c,a,b")]
    [InlineData(1, 1, "a,b,c")]
    [InlineData(0, 9, "b,c,a")]
    public void Move_Reordena(int from, int to, string expected)
    {
        var list = new List<string> { "a", "b", "c" };
        DockOrdering.Move(list, from, to);
        Assert.Equal(expected, string.Join(",", list));
    }

    [Fact]
    public void Move_IndiceInvalido_Lanca()
        => Assert.Throws<ArgumentOutOfRangeException>(() => DockOrdering.Move(new List<int> { 1 }, 3, 0));
}
