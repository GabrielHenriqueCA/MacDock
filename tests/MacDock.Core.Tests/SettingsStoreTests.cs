using MacDock.Core.Settings;

namespace MacDock.Core.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "MacDockTests_" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "settings.json");

    [Fact]
    public void ArquivoInexistente_DevolvePadroes()
    {
        var s = new SettingsStore(FilePath).Load();
        Assert.Equal(DockSettings.DefaultIconSize, s.IconSize);
        Assert.True(s.Magnification);
        Assert.False(s.AutoHide);
        Assert.Equal(1.8, s.MaxScale);
        Assert.Empty(s.Pinned);
        Assert.False(s.PinnedInitialized);
    }

    [Fact]
    public void GravaELe_IdaEVolta()
    {
        var store = new SettingsStore(FilePath);
        var s = new DockSettings
        {
            IconSize = 56,
            Magnification = false,
            AutoHide = true,
            PinnedInitialized = true,
            Pinned =
            {
                new PinnedApp { Name = "Edge", LaunchPath = @"C:\x\Microsoft Edge.lnk", ExePath = @"C:\e\msedge.exe", Aumid = "MSEdge" },
                new PinnedApp { Name = "Spotify", LaunchPath = @"shell:AppsFolder\SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify" },
            },
        };
        store.Save(s);

        Assert.True(File.Exists(FilePath));
        var back = store.Load();
        Assert.Equal(56, back.IconSize);
        Assert.False(back.Magnification);
        Assert.True(back.AutoHide);
        Assert.True(back.PinnedInitialized);
        Assert.Equal(new[] { "Edge", "Spotify" }, back.Pinned.Select(p => p.Name));
        Assert.Equal(s.Pinned[0].Id, back.Pinned[0].Id);
        Assert.Equal("MSEdge", back.Pinned[0].Aumid);
        Assert.Equal(@"C:\e\msedge.exe", back.Pinned[0].Identity.ExePath);
    }

    [Fact]
    public void JsonCorrompido_DevolvePadroes()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ isso não é json");
        var s = new SettingsStore(FilePath).Load();
        Assert.Equal(DockSettings.DefaultIconSize, s.IconSize);
    }

    [Fact]
    public void ValoresForaDaFaixa_SaoCorrigidos()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """
            { "IconSize": 999, "MaxScale": 0.2,
              "Pinned": [ { "Name": "sem caminho", "LaunchPath": "" }, { "Name": "ok", "LaunchPath": "C:\\a.exe", "Id": "" } ] }
            """);
        var s = new SettingsStore(FilePath).Load();
        Assert.Equal(DockSettings.MaxIconSize, s.IconSize);
        Assert.Equal(1.0, s.MaxScale);
        Assert.Single(s.Pinned);
        Assert.False(string.IsNullOrEmpty(s.Pinned[0].Id));
    }

    [Fact]
    public void Gravar_NaoDeixaArquivoTemporario()
    {
        var store = new SettingsStore(FilePath);
        store.Save(new DockSettings());
        store.Save(new DockSettings { IconSize = 64 });
        Assert.False(File.Exists(FilePath + ".tmp"));
        Assert.Equal(64, store.Load().IconSize);
    }

    [Fact]
    public void CaminhoPadrao_FicaEmAppDataMacDock()
    {
        string expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacDock", "settings.json");
        Assert.Equal(expected, SettingsStore.DefaultPath);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }
}
