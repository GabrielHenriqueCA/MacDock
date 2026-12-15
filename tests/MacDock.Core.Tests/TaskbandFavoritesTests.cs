using MacDock.Core.Pinned;
using MacDock.Core.Settings;

namespace MacDock.Core.Tests;

/// <summary>Blobs Taskband\Favorites montados no teste (nada copiado de uma máquina real).</summary>
public sealed class TaskbandFavoritesTests
{
    // ---------- montagem de blobs sintéticos ----------

    /// <summary>PIDL falso: um SHITEMID com um marcador (1 byte) + terminador 0x0000.</summary>
    private static byte[] Pidl(byte marker, int extra = 0)
    {
        int cb = 2 + 1 + extra;
        var b = new byte[cb + 2];
        BitConverter.GetBytes((ushort)cb).CopyTo(b, 0);
        b[2] = marker;
        return b;
    }

    /// <summary>PIDL falso dentro do AppsFolder: raiz 0x1F com o CLSID da pasta + um item com o marcador.</summary>
    private static byte[] AppsPidl(byte marker)
    {
        var root = new List<byte> { 0x14, 0x00, 0x1F, 0x80 };
        root.AddRange(new Guid("4234D49B-0245-4DF3-B780-3893943456E1").ToByteArray());
        var child = Pidl(marker);
        return root.Concat(child).ToArray();
    }

    /// <summary>Marcador do último SHITEMID do PIDL.</summary>
    private static byte Marker(byte[] pidl)
    {
        int q = 0, last = 0;
        while (BitConverter.ToUInt16(pidl, q) is ushort cb && cb != 0)
        {
            last = q;
            q += cb;
        }
        return pidl[last + 2];
    }

    private static byte[] Blob(params byte[][] pidls)
    {
        var list = new List<byte> { 0x00 };
        for (int i = 0; i < pidls.Length; i++)
        {
            list.AddRange(BitConverter.GetBytes((uint)pidls[i].Length));
            list.AddRange(pidls[i]);
            list.Add(i == pidls.Length - 1 ? (byte)0xFF : (byte)0x00);
        }
        return list.ToArray();
    }

    private static readonly Dictionary<byte, ResolvedPidl> Fake = new()
    {
        [1] = new ResolvedPidl(@"C:\Pins\Navegador.lnk", "Navegador"),
        [2] = new ResolvedPidl(TaskbandFavorites.AppsFolderClsid + @"\Contoso.Calc_abc123!App", "Calculadora"),
        [3] = new ResolvedPidl(@"C:\Pins\Editor.lnk", "Editor"),
        [4] = new ResolvedPidl("shell:AppsFolder\\Fabrikam.Notes_xyz!App", "Notas"),
        [5] = new ResolvedPidl("Wingtip.Music_q1w2e3!App", "Música"),
        [9] = new ResolvedPidl("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", "Este Computador"),
    };

    private static ResolvedPidl? Resolve(byte[] pidl) => Fake.TryGetValue(Marker(pidl), out var r) ? r : null;

    private static PinnedApp? FakeLnk(string path) => new()
    {
        Name = Path.GetFileNameWithoutExtension(path),
        LaunchPath = path,
        ExePath = @"C:\Apps\" + Path.GetFileNameWithoutExtension(path) + ".exe",
    };

    // ---------- parser ----------

    [Fact]
    public void Parse_preserva_ordem_e_tamanhos()
    {
        var blob = Blob(Pidl(3), Pidl(1, extra: 10), Pidl(2));
        var pidls = TaskbandFavorites.ParsePidls(blob);
        Assert.NotNull(pidls);
        Assert.Equal(new byte[] { 3, 1, 2 }, pidls!.Select(p => p[2]).ToArray());
        Assert.Equal(15, pidls[1].Length);
    }

    [Fact]
    public void Build_lnk_e_aumid_na_ordem_da_barra()
    {
        var apps = TaskbandFavorites.Build(Blob(Pidl(2), Pidl(1), Pidl(4), Pidl(3)), Resolve, FakeLnk);
        Assert.NotNull(apps);
        Assert.Equal(new[]
        {
            "shell:AppsFolder\\Contoso.Calc_abc123!App",
            @"C:\Pins\Navegador.lnk",
            "shell:AppsFolder\\Fabrikam.Notes_xyz!App",
            @"C:\Pins\Editor.lnk",
        }, apps!.Select(a => a.LaunchPath));
        Assert.Equal("Contoso.Calc_abc123!App", apps[0].Aumid);
        Assert.Equal("Calculadora", apps[0].Name);
        Assert.Null(apps[0].ExePath);
    }

    [Fact]
    public void Build_aumid_puro_dentro_do_AppsFolder_vira_app_da_store()
    {
        Assert.True(TaskbandFavorites.IsAppsFolderPidl(AppsPidl(5)));
        Assert.False(TaskbandFavorites.IsAppsFolderPidl(Pidl(5)));

        var apps = TaskbandFavorites.Build(Blob(Pidl(1), AppsPidl(5)), Resolve, FakeLnk);
        Assert.Equal(2, apps!.Count);
        Assert.Equal("shell:AppsFolder\\Wingtip.Music_q1w2e3!App", apps[1].LaunchPath);
        Assert.Equal("Wingtip.Music_q1w2e3!App", apps[1].Aumid);
        Assert.Equal("Música", apps[1].Name);

        // O mesmo nome fora do AppsFolder não é reconhecido.
        Assert.Single(TaskbandFavorites.Build(Blob(Pidl(1), Pidl(5)), Resolve, FakeLnk)!);
    }

    [Fact]
    public void Build_pula_itens_nao_resolvidos_pastas_virtuais_e_duplicados()
    {
        var apps = TaskbandFavorites.Build(Blob(Pidl(7), Pidl(9), Pidl(1), Pidl(1)), Resolve, FakeLnk);
        Assert.Single(apps!);
        Assert.Equal(@"C:\Pins\Navegador.lnk", apps![0].LaunchPath);
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0x00 })]
    [InlineData(new byte[] { 0xFF })]
    public void Blob_vazio_devolve_null(byte[] blob)
    {
        Assert.Null(TaskbandFavorites.ParsePidls(blob));
        Assert.Null(TaskbandFavorites.Build(blob, Resolve, FakeLnk));
        Assert.Null(TaskbandFavorites.ParsePidls(null));
    }

    [Fact]
    public void Blob_truncado_devolve_null()
    {
        var blob = Blob(Pidl(1), Pidl(2));
        for (int cut = 1; cut < blob.Length; cut++)
            Assert.Null(TaskbandFavorites.ParsePidls(blob.Take(cut).ToArray()));
    }

    [Fact]
    public void Blob_corrompido_devolve_null()
    {
        var ok = Blob(Pidl(1), Pidl(2));
        Assert.NotNull(TaskbandFavorites.ParsePidls(ok));

        var badHeader = (byte[])ok.Clone();
        badHeader[0] = 0x07;
        Assert.Null(TaskbandFavorites.ParsePidls(badHeader));

        var hugeLen = (byte[])ok.Clone();
        BitConverter.GetBytes(0x7FFFFFF0u).CopyTo(hugeLen, 1);
        Assert.Null(TaskbandFavorites.ParsePidls(hugeLen));

        var badSeparator = (byte[])ok.Clone();
        badSeparator[1 + 4 + 5] = 0x42; // separador depois do primeiro PIDL (5 bytes)
        Assert.Null(TaskbandFavorites.ParsePidls(badSeparator));

        var badIdList = (byte[])ok.Clone();
        badIdList[1 + 4] = 0x01; // SHITEMID com cb = 1
        Assert.Null(TaskbandFavorites.ParsePidls(badIdList));

        Assert.Null(TaskbandFavorites.ParsePidls(ok.Concat(new byte[] { 0x00 }).ToArray())); // lixo depois do fim

        var noise = new byte[64];
        new Random(42).NextBytes(noise);
        noise[0] = 0x00;
        Assert.Null(TaskbandFavorites.ParsePidls(noise));
    }

    [Theory]
    [InlineData(@"C:\x\App.lnk", TaskbandItemKind.Shortcut)]
    [InlineData("::{4234D49B-0245-4DF3-B780-3893943456E1}\\Foo_1!App", TaskbandItemKind.AppsFolder)]
    [InlineData("shell:AppsFolder\\Foo_1!App", TaskbandItemKind.AppsFolder)]
    [InlineData(@"C:\x\app.exe", TaskbandItemKind.File)]
    [InlineData("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", TaskbandItemKind.Unknown)]
    [InlineData("", TaskbandItemKind.Unknown)]
    public void Classifica_caminho_de_analise(string parsing, TaskbandItemKind kind)
        => Assert.Equal(kind, TaskbandFavorites.Classify(parsing, out _));

    // ---------- sincronização ----------

    private static PinnedApp Store(string aumid) => new() { Name = aumid, LaunchPath = "shell:AppsFolder\\" + aumid, Aumid = aumid };
    private static PinnedApp Lnk(string name) => FakeLnk(@"C:\Pins\" + name + ".lnk")!;

    [Fact]
    public void Diff_aplica_adicoes_no_fim_e_remocoes_so_do_que_saiu()
    {
        var dockOnly = new PinnedApp { Name = "Só no Dock", LaunchPath = @"C:\Apps\Solo.exe", ExePath = @"C:\Apps\Solo.exe" };
        var dock = new List<PinnedApp> { Lnk("A"), dockOnly, Store("S.1!App") };
        var before = new List<PinnedApp> { Lnk("A"), Store("S.1!App") };
        var after = new List<PinnedApp> { Store("S.2!App"), Lnk("A") };

        Assert.True(TaskbandFavorites.ApplyDiff(dock, before, after));
        Assert.Equal(new[] { @"C:\Pins\A.lnk", @"C:\Apps\Solo.exe", "shell:AppsFolder\\S.2!App" }, dock.Select(p => p.LaunchPath));
        Assert.False(TaskbandFavorites.ApplyDiff(dock, after, after));
    }

    [Fact]
    public void Lnk_fixado_pela_pasta_e_pelo_Taskband_juntos_nao_duplica()
    {
        // O observador da pasta já pôs o .lnk no Dock; o Taskband muda logo depois com o mesmo item.
        var dock = new List<PinnedApp> { Lnk("A"), Lnk("B") };
        var before = new List<PinnedApp> { Lnk("A") };
        var after = new List<PinnedApp> { Lnk("A"), Lnk("B") };
        Assert.False(TaskbandFavorites.ApplyDiff(dock, before, after));
        Assert.Equal(2, dock.Count);

        // Ordem inversa: o Taskband chega primeiro; a pasta acha o mesmo LaunchPath e não acrescenta.
        var dock2 = new List<PinnedApp> { Lnk("A") };
        Assert.True(TaskbandFavorites.ApplyDiff(dock2, before, after));
        Assert.Contains(dock2, p => TaskbandFavorites.SameApp(p, Lnk("B")));
        Assert.Single(dock2, p => TaskbandFavorites.SameApp(p, Lnk("B")));

        // Desafixar pelos dois caminhos: o segundo não acha nada e não mexe.
        Assert.True(TaskbandFavorites.ApplyDiff(dock2, after, before));
        Assert.False(TaskbandFavorites.ApplyDiff(dock2, after, before));
        Assert.Single(dock2);
    }

    // ---------- migração v4 para v5 ----------

    [Fact]
    public void Normalize_v4_marca_migracao_e_sobe_para_v5()
    {
        var s = new DockSettings { Version = 4, PinnedInitialized = true };
        s.Normalize();
        Assert.Equal(5, DockSettings.CurrentVersion);
        Assert.Equal(5, s.Version);
        Assert.True(s.PendingStorePinMerge);

        s.PendingStorePinMerge = false;
        s.Normalize(); // segunda carga: não repete
        Assert.False(s.PendingStorePinMerge);
    }

    [Fact]
    public void Normalize_sem_importacao_nao_migra()
    {
        var s = new DockSettings { Version = 4, PinnedInitialized = false };
        s.Normalize();
        Assert.False(s.PendingStorePinMerge);
        Assert.False(new DockSettings().PendingStorePinMerge);
    }

    [Fact]
    public void Migracao_acrescenta_store_no_fim_sem_duplicar_nem_reordenar()
    {
        var dock = new List<PinnedApp> { Lnk("B"), Store("S.1!App"), Lnk("A") };
        var bar = new List<PinnedApp> { Store("S.2!App"), Lnk("A"), Store("s.1!app"), Lnk("C"), Store("S.3!App") };

        int added = PinnedMigration.AppendMissingStorePins(dock, bar);

        Assert.Equal(2, added);
        Assert.Equal(new[]
        {
            @"C:\Pins\B.lnk", "shell:AppsFolder\\S.1!App", @"C:\Pins\A.lnk",
            "shell:AppsFolder\\S.2!App", "shell:AppsFolder\\S.3!App",
        }, dock.Select(p => p.LaunchPath));

        Assert.Equal(0, PinnedMigration.AppendMissingStorePins(dock, bar)); // idempotente
        Assert.Equal(5, dock.Count);
    }

    [Fact]
    public void Migracao_via_json_v4()
    {
        string dir = Path.Combine(Path.GetTempPath(), "MacDockTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string file = Path.Combine(dir, "settings.json");
            File.WriteAllText(file, "{\"Version\":4,\"PinnedInitialized\":true,\"Pinned\":[{\"Name\":\"A\",\"LaunchPath\":\"C:\\\\Pins\\\\A.lnk\"}]}");
            var s = new SettingsStore(file).Load();
            Assert.Equal(5, s.Version);
            Assert.True(s.PendingStorePinMerge);
            new SettingsStore(file).Save(s);
            Assert.DoesNotContain("PendingStorePinMerge", File.ReadAllText(file));
            Assert.False(new SettingsStore(file).Load().PendingStorePinMerge);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
