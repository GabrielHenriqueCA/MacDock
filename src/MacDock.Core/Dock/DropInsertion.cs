using MacDock.Core.Settings;

namespace MacDock.Core.Dock;

/// <summary>Um item do Dock como a lógica de soltar enxerga: tipo e posição horizontal (DIPs, já ampliada).</summary>
public readonly record struct DropSlot(DockItemKind Kind, double Left, double Width)
{
    public double Center => Left + Width / 2;
}

/// <summary>O que foi arrastado do Explorador ou da área de trabalho.</summary>
public enum DropPathKind
{
    Unsupported,
    Executable,
    Shortcut,
    InternetShortcut,
    Folder,
}

/// <summary>
/// Fixar arrastando (lógica pura, sem WPF): índice de inserção a partir do X do cursor e do layout
/// atual (com ampliação e com o espaço aberto), validação do caminho e deduplicação.
/// </summary>
public static class DropInsertion
{
    /// <summary>
    /// Índice na lista de fixados onde o item entra, ou -1 se o ponto está fora da área dos fixados
    /// (abertos não fixados e Lixeira). Conta só os fixados cujo centro fica à esquerda de
    /// <paramref name="x"/>; o Launchpad e o espaço aberto (<paramref name="gapIndex"/>) são ignorados,
    /// então o índice fica estável enquanto o cursor está dentro do espaço. A área dos fixados vai
    /// até o primeiro separador mais <paramref name="tailTolerance"/> DIPs (soltar logo depois do último
    /// fixado acrescenta no fim).
    /// </summary>
    /// <param name="gapIndex">Posição em <paramref name="slots"/> do espaço aberto, ou -1.</param>
    public static int InsertionIndex(IReadOnlyList<DropSlot> slots, double x, double tailTolerance, int gapIndex = -1)
    {
        if (double.IsNaN(x)) return -1;
        int pinnedBefore = 0;
        for (int i = 0; i < slots.Count; i++)
        {
            if (i == gapIndex) continue;
            var s = slots[i];
            switch (s.Kind)
            {
                case DockItemKind.Pinned:
                    if (s.Center < x) pinnedBefore++;
                    break;
                case DockItemKind.Launchpad:
                    break;
                case DockItemKind.Separator:
                    // Fim da área dos fixados: o separador e um pouco depois dele ainda acrescentam no fim.
                    return x <= s.Left + s.Width + tailTolerance ? pinnedBefore : -1;
                default:
                    return x <= s.Left + tailTolerance ? pinnedBefore : -1;
            }
        }
        return pinnedBefore;
    }

    /// <summary>
    /// Posição na lista de itens visuais em que o espaço aberto entra para um índice de fixados:
    /// antes do fixado de número <paramref name="pinnedIndex"/> ou, no fim, antes do separador.
    /// </summary>
    public static int VisualIndexForPinned(IReadOnlyList<DockItemKind> kinds, int pinnedIndex)
    {
        int seen = 0;
        for (int i = 0; i < kinds.Count; i++)
        {
            var k = kinds[i];
            if (k == DockItemKind.Pinned)
            {
                if (seen == pinnedIndex) return i;
                seen++;
            }
            else if (k != DockItemKind.Launchpad)
            {
                return i; // separador: fim da área dos fixados
            }
        }
        return kinds.Count;
    }

    /// <summary>Classifica o caminho solto. Só .exe, .lnk, .url e pastas fixam.</summary>
    public static DropPathKind Classify(string? path, Func<string, bool> fileExists, Func<string, bool> directoryExists)
    {
        if (string.IsNullOrWhiteSpace(path)) return DropPathKind.Unsupported;
        if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return DropPathKind.Unsupported;
        if (directoryExists(path)) return DropPathKind.Folder;
        if (!fileExists(path)) return DropPathKind.Unsupported;
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".exe" => DropPathKind.Executable,
            ".lnk" => DropPathKind.Shortcut,
            ".url" => DropPathKind.InternetShortcut,
            _ => DropPathKind.Unsupported,
        };
    }

    public static DropPathKind Classify(string? path) => Classify(path, File.Exists, Directory.Exists);

    /// <summary>Caminho comparável: completo, sem barra no fim, sem diferença de maiúsculas.</summary>
    public static string NormalizePath(string path)
    {
        string p = path.Trim();
        try
        {
            p = Path.GetFullPath(p);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
        }
        string root = Path.GetPathRoot(p) ?? string.Empty;
        if (p.Length > root.Length) p = p.TrimEnd('\\', '/');
        return p;
    }

    /// <summary>
    /// Já fixado? Mesmo caminho de abertura, ou mesma identidade (AUMID ou exe), para que soltar o
    /// .exe de um app fixado por atalho não crie um segundo ícone.
    /// </summary>
    public static bool IsDuplicate(IEnumerable<PinnedApp> pinned, PinnedApp candidate)
    {
        string path = string.IsNullOrWhiteSpace(candidate.LaunchPath) ? string.Empty : NormalizePath(candidate.LaunchPath);
        foreach (var p in pinned)
        {
            if (p is null) continue;
            if (path.Length > 0 && !string.IsNullOrWhiteSpace(p.LaunchPath) &&
                string.Equals(NormalizePath(p.LaunchPath), path, StringComparison.OrdinalIgnoreCase))
                return true;
            if (p.Identity.Matches(candidate.Identity)) return true;
        }
        return false;
    }

    /// <summary>
    /// Insere os candidatos a partir de <paramref name="index"/> (limitado à lista), na ordem, pulando
    /// duplicados (inclusive entre eles). Devolve quantos entraram.
    /// </summary>
    public static int InsertAll(List<PinnedApp> pinned, IEnumerable<PinnedApp> candidates, int index)
    {
        int at = Math.Clamp(index, 0, pinned.Count);
        int added = 0;
        foreach (var c in candidates)
        {
            if (c is null || string.IsNullOrWhiteSpace(c.LaunchPath) || IsDuplicate(pinned, c)) continue;
            pinned.Insert(at++, c);
            added++;
        }
        return added;
    }
}

/// <summary>Cria o item fixado a partir do caminho solto (lê atalhos e nomes do shell).</summary>
public static class DroppedPinFactory
{
    public static PinnedApp? Create(string path)
    {
        var kind = DropInsertion.Classify(path);
        if (kind == DropPathKind.Unsupported) return null;
        string full = DropInsertion.NormalizePath(path);

        if (kind == DropPathKind.Shortcut) return MacDock.Core.Pinned.PinnedTaskbarReader.ReadOne(full);

        string name = MacDock.Core.Windows.ShellProperties.GetDisplayName(full) ?? string.Empty;
        if (kind == DropPathKind.Executable)
        {
            try
            {
                string? desc = System.Diagnostics.FileVersionInfo.GetVersionInfo(full).FileDescription;
                if (!string.IsNullOrWhiteSpace(desc) && desc.Length <= 60) name = desc.Trim();
            }
            catch (FileNotFoundException)
            {
            }
        }
        if (string.IsNullOrWhiteSpace(name))
            name = kind == DropPathKind.Folder ? new DirectoryInfo(full).Name : Path.GetFileNameWithoutExtension(full);
        if (string.IsNullOrWhiteSpace(name)) name = full; // raiz de unidade (C:\)

        return new PinnedApp
        {
            Name = name,
            LaunchPath = full,
            ExePath = kind == DropPathKind.Executable ? full : null,
        };
    }
}
