using MacDock.Core.Settings;

namespace MacDock.Core.Pinned;

/// <summary>Tipo de um item fixado na barra, conforme o caminho de análise do PIDL.</summary>
public enum TaskbandItemKind
{
    /// <summary>Atalho .lnk (normalmente em User Pinned\TaskBar).</summary>
    Shortcut,

    /// <summary>App empacotado/da Store, aberto por shell:AppsFolder\AUMID.</summary>
    AppsFolder,

    /// <summary>Outro item do sistema de arquivos (ex.: .exe).</summary>
    File,

    /// <summary>Não reconhecido (pasta virtual etc.): ignorado.</summary>
    Unknown,
}

/// <summary>
/// Um PIDL resolvido pelo shell: caminho de análise absoluto e nome de exibição. Para itens de
/// shell:AppsFolder o shell devolve o AUMID puro (sem prefixo), por isso <paramref name="InAppsFolder"/>
/// vem dos bytes do PIDL (<see cref="TaskbandFavorites.IsAppsFolderPidl"/>).
/// </summary>
public sealed record ResolvedPidl(string ParsingName, string? DisplayName, bool InAppsFolder = false);

/// <summary>
/// Formato do valor binário HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband\Favorites
/// (não documentado; conferido por engenharia reversa):
/// <code>
/// [byte 0x00]                                   cabeçalho
/// repetido para cada item, na ordem da barra (esquerda para a direita):
///   [UInt32 LE cb]                              tamanho do ITEMIDLIST que vem a seguir
///   [cb bytes]                                  ITEMIDLIST absoluto: SHITEMIDs [UInt16 cb][dados], terminado por 0x0000
///   [byte]                                      0x00 = vem outro item; 0xFF = fim da lista
/// </code>
/// O parser é puro (sem shell) e rejeita tudo que fuja disso: quem chama cai no método antigo (pasta).
/// </summary>
public static class TaskbandFavorites
{
    public const string RegistryKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband";
    public const string ValueName = "Favorites";

    /// <summary>CLSID da pasta virtual shell:AppsFolder.</summary>
    public const string AppsFolderClsid = "::{4234D49B-0245-4DF3-B780-3893943456E1}";

    private const byte MoreItems = 0x00;
    private const byte EndOfList = 0xFF;

    /// <summary>Limite de sanidade (a barra não tem centenas de fixados).</summary>
    private const int MaxItems = 512;

    /// <summary>
    /// Devolve os PIDLs (cada um com o terminador 0x0000) na ordem da barra, ou null se o blob estiver
    /// vazio, truncado, corrompido ou sem itens.
    /// </summary>
    public static List<byte[]>? ParsePidls(byte[]? blob)
    {
        if (blob is null || blob.Length < 1 + 4 + 2 + 1) return null;
        if (blob[0] != 0x00) return null;

        var result = new List<byte[]>();
        int p = 1;
        while (true)
        {
            if (p + 4 > blob.Length) return null;
            uint cb = BitConverter.ToUInt32(blob, p);
            p += 4;
            if (cb < 2 || cb > (uint)(blob.Length - p - 1)) return null; // cabe o PIDL e o separador?
            int len = (int)cb;
            if (!IsWellFormedIdList(blob, p, len)) return null;

            var pidl = new byte[len];
            Buffer.BlockCopy(blob, p, pidl, 0, len);
            result.Add(pidl);
            if (result.Count > MaxItems) return null;
            p += len;

            byte sep = blob[p++];
            if (sep == EndOfList)
                return p == blob.Length ? result : null; // lixo depois do fim = corrompido
            if (sep != MoreItems) return null;
        }
    }

    /// <summary>
    /// O trecho é um ITEMIDLIST válido: SHITEMIDs com cb &gt;= 3 (2 do tamanho + dados) que terminam
    /// exatamente no 0x0000 final do trecho, sem lista vazia.
    /// </summary>
    public static bool IsWellFormedIdList(byte[] buf, int offset, int length)
    {
        if (length < 2 || offset < 0 || offset + length > buf.Length) return false;
        int end = offset + length;
        int q = offset;
        int ids = 0;
        while (true)
        {
            if (q + 2 > end) return false;
            ushort cb = BitConverter.ToUInt16(buf, q);
            if (cb == 0) return q + 2 == end && ids > 0;
            if (cb < 3 || q + cb > end - 2) return false;
            q += cb;
            ids++;
        }
    }

    /// <summary>GUID da pasta AppsFolder como aparece no SHITEMID raiz (little-endian).</summary>
    private static readonly byte[] AppsFolderGuidBytes = new Guid("4234D49B-0245-4DF3-B780-3893943456E1").ToByteArray();

    /// <summary>
    /// O PIDL começa no item raiz da pasta AppsFolder? Raiz de pasta virtual: SHITEMID com cb = 0x14,
    /// tipo 0x1F (GUID da raiz), 1 byte de ordem e o CLSID (16 bytes).
    /// </summary>
    public static bool IsAppsFolderPidl(byte[] pidl)
    {
        if (pidl.Length < 0x14 + 2) return false;
        if (BitConverter.ToUInt16(pidl, 0) != 0x14 || pidl[2] != 0x1F) return false;
        return pidl.AsSpan(4, 16).SequenceEqual(AppsFolderGuidBytes);
    }

    /// <summary>Classifica o caminho de análise (SIGDN_DESKTOPABSOLUTEPARSING) de um item.</summary>
    public static TaskbandItemKind Classify(string? parsingName, out string? aumid, bool inAppsFolder = false)
    {
        aumid = null;
        if (string.IsNullOrWhiteSpace(parsingName)) return TaskbandItemKind.Unknown;
        if (inAppsFolder)
        {
            // Dentro do AppsFolder o caminho de análise já é o AUMID (Store) ou o id do app Win32.
            string id = parsingName.Trim();
            int slash = id.StartsWith("::", StringComparison.Ordinal) ? id.IndexOf('\\') : -1;
            if (slash >= 0) id = id.Substring(slash + 1);
            if (id.Length == 0) return TaskbandItemKind.Unknown;
            aumid = id;
            return TaskbandItemKind.AppsFolder;
        }

        foreach (string prefix in new[] { AppsFolderClsid + "\\", "shell:AppsFolder\\" })
        {
            if (parsingName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                string rest = parsingName.Substring(prefix.Length).Trim();
                if (rest.Length == 0) return TaskbandItemKind.Unknown;
                aumid = rest;
                return TaskbandItemKind.AppsFolder;
            }
        }

        if (parsingName.StartsWith("::", StringComparison.Ordinal)) return TaskbandItemKind.Unknown;
        if (parsingName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return TaskbandItemKind.Shortcut;
        if (parsingName.Length > 2 && (parsingName[1] == ':' || parsingName.StartsWith(@"\\", StringComparison.Ordinal)))
            return TaskbandItemKind.File;
        return TaskbandItemKind.Unknown;
    }

    /// <summary>
    /// Monta a lista do Dock na ordem do Taskband. <paramref name="resolve"/> traduz um PIDL (shell) e
    /// <paramref name="readShortcut"/> lê um .lnk. Devolve null se o blob não puder ser lido; itens que
    /// não resolvem são pulados. Duplicados (mesmo LaunchPath ou mesma identidade) entram uma vez só.
    /// </summary>
    public static List<PinnedApp>? Build(byte[]? blob, Func<byte[], ResolvedPidl?> resolve, Func<string, PinnedApp?> readShortcut)
    {
        var pidls = ParsePidls(blob);
        if (pidls is null) return null;

        var result = new List<PinnedApp>();
        foreach (var pidl in pidls)
        {
            ResolvedPidl? r;
            try
            {
                r = resolve(pidl);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException)
            {
                r = null;
            }
            if (r is null) continue;
            if (!r.InAppsFolder && IsAppsFolderPidl(pidl)) r = r with { InAppsFolder = true };

            PinnedApp? app = ToPinned(r, readShortcut);
            if (app is null) continue;
            if (result.Any(x => SameApp(x, app))) continue;
            result.Add(app);
        }
        return result;
    }

    public static PinnedApp? ToPinned(ResolvedPidl r, Func<string, PinnedApp?> readShortcut)
    {
        switch (Classify(r.ParsingName, out string? aumid, r.InAppsFolder))
        {
            case TaskbandItemKind.Shortcut:
                return readShortcut(r.ParsingName);
            case TaskbandItemKind.AppsFolder:
                return new PinnedApp
                {
                    Name = string.IsNullOrWhiteSpace(r.DisplayName) ? aumid! : r.DisplayName!,
                    LaunchPath = "shell:AppsFolder\\" + aumid,
                    Aumid = aumid,
                };
            case TaskbandItemKind.File:
                return new PinnedApp
                {
                    Name = string.IsNullOrWhiteSpace(r.DisplayName) ? Path.GetFileNameWithoutExtension(r.ParsingName) : r.DisplayName!,
                    LaunchPath = r.ParsingName,
                    ExePath = r.ParsingName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? r.ParsingName : null,
                };
            default:
                return null;
        }
    }

    /// <summary>Mesmo item do Dock: mesmo LaunchPath ou mesma identidade (AUMID/exe).</summary>
    public static bool SameApp(PinnedApp a, PinnedApp b)
        => string.Equals(a.LaunchPath, b.LaunchPath, StringComparison.OrdinalIgnoreCase) || a.Identity.Matches(b.Identity);

    /// <summary>
    /// Diferença entre duas leituras do Taskband (por LaunchPath): o que entrou e o que saiu da barra.
    /// </summary>
    public static (List<PinnedApp> Added, List<PinnedApp> Removed) Diff(IReadOnlyList<PinnedApp> before, IReadOnlyList<PinnedApp> after)
    {
        var added = after.Where(a => !before.Any(b => SameApp(a, b))).ToList();
        var removed = before.Where(b => !after.Any(a => SameApp(a, b))).ToList();
        return (added, removed);
    }

    /// <summary>
    /// Aplica a diferença na lista do Dock, como o observador da pasta: adições vão para o fim (sem
    /// duplicar), remoções tiram só o que tinha vindo da barra. Devolve true se mudou algo.
    /// </summary>
    public static bool ApplyDiff(List<PinnedApp> dock, IReadOnlyList<PinnedApp> before, IReadOnlyList<PinnedApp> after)
    {
        var (added, removed) = Diff(before, after);
        bool changed = false;
        foreach (var r in removed)
            changed |= dock.RemoveAll(p => SameApp(p, r)) > 0;
        foreach (var a in added)
        {
            if (dock.Any(p => SameApp(p, a))) continue;
            dock.Add(a);
            changed = true;
        }
        return changed;
    }
}

/// <summary>Migração v4 para v5 dos fixados (parte pura).</summary>
public static class PinnedMigration
{
    /// <summary>
    /// Acrescenta ao fim os apps da Store (shell:AppsFolder) da barra que ainda não estão no Dock,
    /// sem reordenar nem duplicar o que o usuário já arrumou. Devolve quantos entraram.
    /// </summary>
    public static int AppendMissingStorePins(List<PinnedApp> dock, IEnumerable<PinnedApp> taskband)
    {
        int added = 0;
        foreach (var app in taskband)
        {
            if (!app.LaunchPath.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase)) continue;
            if (dock.Any(p => TaskbandFavorites.SameApp(p, app))) continue;
            dock.Add(app);
            added++;
        }
        return added;
    }
}
