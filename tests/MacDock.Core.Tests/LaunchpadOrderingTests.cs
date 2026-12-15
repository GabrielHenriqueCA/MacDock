using MacDock.Core.Dock;
using MacDock.Core.Icons;
using MacDock.Core.Native;
using MacDock.Core.Settings;
using MacDock.Core.Shell;
using MacDock.Core.Windows;

namespace MacDock.Core.Tests;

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
