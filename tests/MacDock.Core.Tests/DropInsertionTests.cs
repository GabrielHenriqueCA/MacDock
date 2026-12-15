using MacDock.Core.Dock;
using MacDock.Core.Settings;

namespace MacDock.Core.Tests;

public class DropInsertionTests
{
    // Fixado, Launchpad, Fixado, Fixado | separador | aberto | separador | Lixeira (ícone 42, espaço 2).
    private static readonly DropSlot[] Dock =
    {
        new(DockItemKind.Pinned, 0, 42),
        new(DockItemKind.Launchpad, 44, 42),
        new(DockItemKind.Pinned, 88, 42),
        new(DockItemKind.Pinned, 132, 42),
        new(DockItemKind.Separator, 176, 13),
        new(DockItemKind.Running, 191, 42),
        new(DockItemKind.Separator, 235, 13),
        new(DockItemKind.Trash, 250, 42),
    };

    [Theory]
    [InlineData(-50, 0)]   // à esquerda do Dock: começo
    [InlineData(10, 0)]    // metade esquerda do 1º fixado
    [InlineData(30, 1)]    // metade direita do 1º fixado
    [InlineData(65, 1)]    // sobre o Launchpad: depois do 1º fixado
    [InlineData(100, 1)]
    [InlineData(120, 2)]
    [InlineData(160, 3)]   // depois do último fixado: fim
    [InlineData(182, 3)]   // sobre o separador: fim
    [InlineData(200, 3)]   // dentro da tolerância depois do separador: fim
    public void Indice_PeloCentroDosFixados(double x, int esperado)
        => Assert.Equal(esperado, DropInsertion.InsertionIndex(Dock, x, tailTolerance: 14));

    [Theory]
    [InlineData(215)]
    [InlineData(270)] // sobre a Lixeira
    [InlineData(400)]
    public void ForaDaAreaDosFixados_NaoFixa(double x)
        => Assert.Equal(-1, DropInsertion.InsertionIndex(Dock, x, tailTolerance: 14));

    [Fact]
    public void ComAmpliacao_UsaAsPosicoesAmpliadas()
    {
        // 2º fixado ampliado (largura 75): o centro dele está em 88 + 37,5.
        var ampliado = new[]
        {
            new DropSlot(DockItemKind.Pinned, 0, 50),
            new DropSlot(DockItemKind.Pinned, 52, 75),
            new DropSlot(DockItemKind.Pinned, 129, 50),
            new DropSlot(DockItemKind.Separator, 181, 13),
            new DropSlot(DockItemKind.Trash, 196, 42),
        };
        Assert.Equal(1, DropInsertion.InsertionIndex(ampliado, 85, 14));
        Assert.Equal(2, DropInsertion.InsertionIndex(ampliado, 95, 14));
    }

    [Fact]
    public void EspacoAberto_EhIgnoradoEIndiceFicaEstavel()
    {
        // Espaço aberto (largura 42) entre o 1º e o 2º fixado, como item na posição 1.
        var comEspaco = new[]
        {
            new DropSlot(DockItemKind.Pinned, 0, 42),
            new DropSlot(DockItemKind.Separator, 44, 42), // o espaço
            new DropSlot(DockItemKind.Pinned, 88, 42),
            new DropSlot(DockItemKind.Separator, 132, 13),
            new DropSlot(DockItemKind.Trash, 147, 42),
        };
        foreach (double x in new[] { 30.0, 50, 65, 85, 105 })
            Assert.Equal(1, DropInsertion.InsertionIndex(comEspaco, x, 14, gapIndex: 1));
        Assert.Equal(2, DropInsertion.InsertionIndex(comEspaco, 115, 14, gapIndex: 1));
    }

    [Fact]
    public void SemFixados_SoltarNoComecoFixaNoIndice0()
    {
        var vazio = new[] { new DropSlot(DockItemKind.Separator, 0, 13), new DropSlot(DockItemKind.Trash, 15, 42) };
        Assert.Equal(0, DropInsertion.InsertionIndex(vazio, -5, 14));
        Assert.Equal(-1, DropInsertion.InsertionIndex(vazio, 40, 14));
        Assert.Equal(-1, DropInsertion.InsertionIndex(Dock, double.NaN, 14));
    }

    [Fact]
    public void EspacoAberto_EntraAntesDoFixadoOuAntesDoSeparador()
    {
        var kinds = Dock.Select(s => s.Kind).ToList();
        Assert.Equal(0, DropInsertion.VisualIndexForPinned(kinds, 0));
        Assert.Equal(2, DropInsertion.VisualIndexForPinned(kinds, 1)); // depois do Launchpad
        Assert.Equal(3, DropInsertion.VisualIndexForPinned(kinds, 2));
        Assert.Equal(4, DropInsertion.VisualIndexForPinned(kinds, 3)); // antes do separador
    }

    [Theory]
    [InlineData(@"C:\Apps\app.exe", DropPathKind.Executable)]
    [InlineData(@"C:\Apps\App.EXE", DropPathKind.Executable)]
    [InlineData(@"C:\Users\u\Desktop\Atalho.lnk", DropPathKind.Shortcut)]
    [InlineData(@"C:\Users\u\Desktop\Site.url", DropPathKind.InternetShortcut)]
    [InlineData(@"C:\Pasta", DropPathKind.Folder)]
    [InlineData(@"C:\Docs\nota.txt", DropPathKind.Unsupported)]
    [InlineData(@"C:\Apps\sumiu.exe", DropPathKind.Unsupported)]
    [InlineData("", DropPathKind.Unsupported)]
    [InlineData(null, DropPathKind.Unsupported)]
    public void Classificacao_SoExeLnkUrlEPastaFixam(string? path, DropPathKind esperado)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"C:\Apps\app.exe", @"C:\Apps\App.EXE", @"C:\Users\u\Desktop\Atalho.lnk", @"C:\Users\u\Desktop\Site.url", @"C:\Docs\nota.txt",
        };
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\Pasta" };
        Assert.Equal(esperado, DropInsertion.Classify(path, files.Contains, dirs.Contains));
    }

    private static PinnedApp Pin(string path, string? exe = null, string? aumid = null) => new() { Name = Path.GetFileName(path), LaunchPath = path, ExePath = exe, Aumid = aumid };

    [Fact]
    public void Duplicado_MesmoCaminhoOuMesmoApp()
    {
        var fixados = new List<PinnedApp>
        {
            Pin(@"C:\Pins\Code.lnk", @"C:\Code\Code.exe"),
            Pin(@"C:\Projetos\", null),
            Pin(@"shell:AppsFolder\Spotify!App", null, "Spotify!App"),
        };
        Assert.True(DropInsertion.IsDuplicate(fixados, Pin(@"c:\pins\CODE.lnk")));
        Assert.True(DropInsertion.IsDuplicate(fixados, Pin(@"C:\Code\Code.exe", @"C:\Code\Code.exe"))); // exe de app fixado por atalho
        Assert.True(DropInsertion.IsDuplicate(fixados, Pin(@"C:\Projetos", null)));                     // barra no fim não importa
        Assert.True(DropInsertion.IsDuplicate(fixados, Pin(@"C:\Desk\Spotify.lnk", null, "spotify!app")));
        Assert.False(DropInsertion.IsDuplicate(fixados, Pin(@"C:\Outra", null)));
        Assert.False(DropInsertion.IsDuplicate(fixados, Pin(@"C:\Edge\msedge.exe", @"C:\Edge\msedge.exe")));
    }

    [Fact]
    public void InsertAll_NaPosicaoSemDuplicar()
    {
        var fixados = new List<PinnedApp> { Pin(@"C:\a.exe", @"C:\a.exe"), Pin(@"C:\b.exe", @"C:\b.exe") };
        int n = DropInsertion.InsertAll(fixados, new[]
        {
            Pin(@"C:\x.exe", @"C:\x.exe"),
            Pin(@"C:\a.exe", @"C:\a.exe"),   // já fixado
            Pin(@"C:\y", null),
            Pin(@"C:\Y\", null),             // repetido no mesmo arraste
        }, 1);
        Assert.Equal(2, n);
        Assert.Equal(new[] { @"C:\a.exe", @"C:\x.exe", @"C:\y", @"C:\b.exe" }, fixados.Select(p => p.LaunchPath));
    }

    [Fact]
    public void InsertAll_IndiceForaDaListaVaiParaAPonta()
    {
        var fixados = new List<PinnedApp> { Pin(@"C:\a.exe", @"C:\a.exe") };
        DropInsertion.InsertAll(fixados, new[] { Pin(@"C:\z.exe", @"C:\z.exe") }, 99);
        DropInsertion.InsertAll(fixados, new[] { Pin(@"C:\w.exe", @"C:\w.exe") }, -3);
        Assert.Equal(new[] { @"C:\w.exe", @"C:\a.exe", @"C:\z.exe" }, fixados.Select(p => p.LaunchPath));
    }
}
