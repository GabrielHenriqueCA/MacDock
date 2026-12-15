using MacDock.Core.Native;
using MacDock.Core.Settings;
using MacDock.Core.Windows;

namespace MacDock.Core.Tests;

public class MultiMonitorTests
{
    private static RECT R(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };

    private static ScreenInfo S(string name, int l, int t, int r, int b, bool primary = false, uint dpi = 96, int taskbar = 0) =>
        new(new IntPtr(name.GetHashCode()), name, R(l, t, r, b), R(l, t, r, b - taskbar), primary, dpi);

    private static readonly ScreenInfo Primary = S(@"\\.\DISPLAY1", 0, 0, 1920, 1080, primary: true);

    private static DockScreenSelector Selector(params ScreenInfo[] screens)
    {
        var sel = new DockScreenSelector();
        sel.UpdateScreens(screens);
        return sel;
    }

    /// <summary>Empurra a borda de (x, y) a cada 80 ms de <paramref name="from"/> até <paramref name="to"/>; devolve o instante da troca ou -1.</summary>
    private static long Push(DockScreenSelector sel, int x, int y, long from, long to)
    {
        for (long t = from; t <= to; t += 80)
        {
            if (sel.Tick(x, y, t)) return t;
        }
        return -1;
    }

    [Fact]
    public void Starts_on_primary_even_if_listed_second()
    {
        var right = S(@"\\.\DISPLAY2", 1920, 0, 3840, 1080);
        var sel = Selector(right, Primary);
        Assert.Equal(Primary.DeviceName, sel.Current!.Value.DeviceName);
        Assert.True(sel.NeedsPolling);
    }

    [Fact]
    public void Side_by_side_moves_after_dwell()
    {
        var right = S(@"\\.\DISPLAY2", 1920, 0, 3840, 1080);
        var sel = Selector(Primary, right);

        long at = Push(sel, 2500, 1079, 1000, 3000);
        Assert.InRange(at, 1300, 1400); // ~300 ms empurrando
        Assert.Equal(right.DeviceName, sel.Current!.Value.DeviceName);

        // E volta para o principal pelo mesmo gesto.
        Assert.True(Push(sel, 500, 1079, 5000, 6000) > 0);
        Assert.Equal(Primary.DeviceName, sel.Current!.Value.DeviceName);
    }

    [Fact]
    public void Edge_of_current_screen_or_middle_of_other_screen_does_nothing()
    {
        var right = S(@"\\.\DISPLAY2", 1920, 0, 3840, 1080);
        var sel = Selector(Primary, right);
        Assert.Equal(-1, Push(sel, 800, 1079, 0, 2000));   // borda da tela atual
        Assert.Equal(-1, Push(sel, 2500, 600, 0, 2000));   // meio da outra tela
        Assert.Equal(-1, Push(sel, 2500, 1077, 0, 2000));  // 3 px acima da borda: fora da zona
        Assert.Equal(Primary.DeviceName, sel.Current!.Value.DeviceName);
    }

    [Fact]
    public void Left_screen_with_negative_coordinates()
    {
        var left = S(@"\\.\DISPLAY2", -2560, -360, 0, 1080); // 2560x1440 à esquerda, base alinhada
        var sel = Selector(Primary, left);
        Assert.Equal(1, MonitorLayout.IndexOf(sel.Screens, -1, 1079));
        Assert.True(Push(sel, -1200, 1079, 0, 1000) > 0);
        Assert.Equal(left.DeviceName, sel.Current!.Value.DeviceName);
    }

    [Fact]
    public void Stacked_screens_only_the_lowest_bottom_edge_counts()
    {
        var below = S(@"\\.\DISPLAY2", 0, 1080, 1920, 2160);
        var above = S(@"\\.\DISPLAY3", 0, -1080, 1920, 0);
        var sel = Selector(above, Primary, below);

        // Base do principal tem tela logo abaixo: o cursor atravessa, não empurra.
        Assert.False(MonitorLayout.IsBottomEdgeExposed(sel.Screens, 1, 900));
        // A base da tela de cima também não conta (o principal está logo abaixo).
        Assert.Equal(-1, Push(sel, 900, -1, 0, 2000));
        // A base da tela de baixo é exposta.
        Assert.True(Push(sel, 900, 2159, 3000, 4000) > 0);
        Assert.Equal(below.DeviceName, sel.Current!.Value.DeviceName);
    }

    [Fact]
    public void Different_heights_misaligned()
    {
        // Principal 1080p; à direita uma 1280x1024 deslocada para cima; abaixo da metade direita do
        // principal, uma terceira tela.
        var right = S(@"\\.\DISPLAY2", 1920, -200, 3200, 824);
        var under = S(@"\\.\DISPLAY3", 960, 1080, 1920, 1620);
        var sel = Selector(Primary, right, under);

        // Base da tela da direita (824) é exposta em toda a largura dela.
        Assert.True(MonitorLayout.IsBottomEdgeExposed(sel.Screens, 1, 3000));
        Assert.Equal(1, MonitorLayout.BottomEdgeScreenAt(sel.Screens, 3000, 823));
        // y=900 na coluna x=3000 não pertence a nenhuma tela.
        Assert.Equal(-1, MonitorLayout.IndexOf(sel.Screens, 3000, 900));
        // No principal: x=100 é exposto; x=1500 tem tela abaixo.
        Assert.True(MonitorLayout.IsBottomEdgeExposed(sel.Screens, 0, 100));
        Assert.False(MonitorLayout.IsBottomEdgeExposed(sel.Screens, 0, 1500));

        Assert.True(Push(sel, 2600, 823, 0, 1000) > 0);
        Assert.Equal(right.DeviceName, sel.Current!.Value.DeviceName);
    }

    [Fact]
    public void Mixed_dpi_100_and_150_percent()
    {
        var hi = S(@"\\.\DISPLAY2", 1920, 0, 5760, 2160, dpi: 144); // 4K a 150%
        var sel = Selector(Primary, hi);
        Assert.True(Push(sel, 3000, 2159, 0, 1000) > 0);
        var cur = sel.Current!.Value;
        Assert.Equal(1.5, cur.Scale, 3);

        // O Dock de 704x150 DIPs vira 1056x225 px físicos na tela de 150%, centralizado na base dela.
        RECT r = MonitorLayout.BottomCenter(cur.Bounds, cur.Scale, 704, 150);
        Assert.Equal(1056, r.Width);
        Assert.Equal(225, r.Height);
        Assert.Equal(2160, r.Bottom);
        Assert.Equal(1920 + (3840 - 1056) / 2, r.Left);

        // No principal (100%) o mesmo Dock fica 704x150.
        RECT p = MonitorLayout.BottomCenter(Primary.Bounds, Primary.Scale, 704, 150);
        Assert.Equal(704, p.Width);
        Assert.Equal(150, p.Height);
    }

    [Fact]
    public void BottomCenter_never_wider_than_the_screen()
    {
        RECT r = MonitorLayout.BottomCenter(R(-1280, 0, 0, 1024), 1.25, 2000, 100);
        Assert.Equal(1280, r.Width);
        Assert.Equal(-1280, r.Left);
    }

    [Fact]
    public void Mouse_leaving_before_dwell_restarts_the_count()
    {
        var right = S(@"\\.\DISPLAY2", 1920, 0, 3840, 1080);
        var sel = Selector(Primary, right);

        Assert.False(sel.Tick(2500, 1079, 0));
        Assert.False(sel.Tick(2500, 1079, 200));
        Assert.False(sel.Tick(2500, 700, 280));   // saiu antes de 300 ms
        Assert.False(sel.Tick(2500, 1079, 400));  // recomeça a contar
        Assert.False(sel.Tick(2500, 1079, 650));
        Assert.True(sel.Tick(2500, 1079, 700));
        Assert.Equal(right.DeviceName, sel.Current!.Value.DeviceName);
    }

    [Fact]
    public void Follow_disabled_never_moves()
    {
        var right = S(@"\\.\DISPLAY2", 1920, 0, 3840, 1080);
        var sel = Selector(Primary, right);
        for (long t = 0; t < 2000; t += 80) Assert.False(sel.Tick(2500, 1079, t, followMouse: false));
        Assert.Equal(Primary.DeviceName, sel.Current!.Value.DeviceName);
    }

    [Fact]
    public void Removed_screen_falls_back_to_primary()
    {
        var right = S(@"\\.\DISPLAY2", 1920, 0, 3840, 1080);
        var sel = Selector(Primary, right);
        Push(sel, 2500, 1079, 0, 1000);
        Assert.Equal(right.DeviceName, sel.Current!.Value.DeviceName);

        Assert.True(sel.UpdateScreens(new[] { Primary }));
        Assert.Equal(Primary.DeviceName, sel.Current!.Value.DeviceName);
        Assert.False(sel.NeedsPolling);
    }

    [Fact]
    public void Screen_change_keeps_current_screen_when_it_still_exists()
    {
        var right = S(@"\\.\DISPLAY2", 1920, 0, 3840, 1080);
        var sel = Selector(Primary, right);
        Push(sel, 2500, 1079, 0, 1000);

        // Mesmo monitor, agora à esquerda (arranjo mudou): continua nele, com o retângulo novo.
        var moved = S(@"\\.\DISPLAY2", -1920, 0, 0, 1080);
        Assert.True(sel.UpdateScreens(new[] { Primary, moved }));
        Assert.Equal(-1920, sel.Current!.Value.Bounds.Left);

        // Nada mudou: não pede reposicionamento.
        Assert.False(sel.UpdateScreens(new[] { Primary, moved }));
    }

    [Fact]
    public void Primary_disconnected_and_another_becomes_primary()
    {
        var sel = Selector(Primary);
        var newPrimary = S(@"\\.\DISPLAY2", 0, 0, 2560, 1440, primary: true);
        Assert.True(sel.UpdateScreens(new[] { newPrimary }));
        Assert.Equal(newPrimary.DeviceName, sel.Current!.Value.DeviceName);
    }

    [Fact]
    public void Single_screen_never_moves_and_needs_no_polling()
    {
        var sel = Selector(Primary);
        Assert.False(sel.NeedsPolling);
        for (long t = 0; t < 2000; t += 80) Assert.False(sel.Tick(960, 1079, t));
        Assert.Equal(Primary.DeviceName, sel.Current!.Value.DeviceName);
    }

    [Fact]
    public void No_screens_has_no_current()
    {
        var sel = new DockScreenSelector();
        Assert.Null(sel.Current);
        Assert.False(sel.Tick(0, 0, 0));
        Assert.False(sel.UpdateScreens(Array.Empty<ScreenInfo>()));
    }

    [Fact]
    public void MoveToPrimary_returns_from_secondary()
    {
        var right = S(@"\\.\DISPLAY2", 1920, 0, 3840, 1080);
        var sel = Selector(Primary, right);
        Assert.False(sel.MoveToPrimary());
        Push(sel, 2500, 1079, 0, 1000);
        Assert.True(sel.MoveToPrimary());
        Assert.Equal(Primary.DeviceName, sel.Current!.Value.DeviceName);
    }

    [Fact]
    public void FollowMouseAcrossScreens_defaults_on_and_does_not_change_version()
    {
        var s = new DockSettings();
        Assert.True(s.FollowMouseAcrossScreens);
        int v = s.Version;
        s.Normalize();
        Assert.True(s.FollowMouseAcrossScreens);
        Assert.Equal(v, s.Version);
    }
}
