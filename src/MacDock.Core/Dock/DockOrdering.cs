using MacDock.Core.Windows;

namespace MacDock.Core.Dock;

public enum DockItemKind
{
    Pinned,
    Running,
    Separator,
    Trash,
    Launchpad,
}

/// <summary>
/// Uma posição no Dock. <see cref="PinnedIndex"/> aponta para a lista de fixados (ou -1);
/// <see cref="GroupKeys"/> são os grupos de janelas em execução ligados a essa posição.
/// </summary>
public sealed record DockSlot(DockItemKind Kind, int PinnedIndex, IReadOnlyList<string> GroupKeys);

/// <summary>
/// Ordem do Dock: fixados | separador | abertos não fixados | separador | Lixeira.
/// O segundo separador só aparece se houver abertos não fixados. O Launchpad (opcional) vai depois do primeiro fixado.
/// </summary>
public static class DockOrdering
{
    public static IReadOnlyList<DockSlot> Build(
        IReadOnlyList<AppIdentity> pinned,
        IReadOnlyList<KeyValuePair<string, AppIdentity>> running,
        bool launchpad = false)
    {
        var pinnedGroups = new List<string>[pinned.Count];
        for (int i = 0; i < pinned.Count; i++) pinnedGroups[i] = new List<string>();
        var unpinned = new List<string>();

        foreach (var (key, identity) in running)
        {
            int match = -1;
            for (int i = 0; i < pinned.Count; i++)
            {
                if (pinned[i].Matches(identity))
                {
                    match = i;
                    break;
                }
            }

            if (match >= 0) pinnedGroups[match].Add(key);
            else unpinned.Add(key);
        }

        var result = new List<DockSlot>(pinned.Count + unpinned.Count + 3);
        for (int i = 0; i < pinned.Count; i++)
            result.Add(new DockSlot(DockItemKind.Pinned, i, pinnedGroups[i]));

        // Launchpad logo depois do primeiro fixado (no macOS: Finder, Launchpad, ...).
        if (launchpad)
            result.Insert(Math.Min(1, pinned.Count), new DockSlot(DockItemKind.Launchpad, -1, Array.Empty<string>()));

        result.Add(new DockSlot(DockItemKind.Separator, -1, Array.Empty<string>()));

        if (unpinned.Count > 0)
        {
            foreach (var key in unpinned)
                result.Add(new DockSlot(DockItemKind.Running, -1, new[] { key }));
            result.Add(new DockSlot(DockItemKind.Separator, -1, Array.Empty<string>()));
        }

        result.Add(new DockSlot(DockItemKind.Trash, -1, Array.Empty<string>()));
        return result;
    }

    /// <summary>
    /// Ordem estável para apps abertos: mantém a ordem anterior dos que continuam,
    /// remove os que fecharam e acrescenta os novos no fim (na ordem recebida).
    /// </summary>
    public static List<string> StableOrder(IReadOnlyList<string> previous, IEnumerable<string> current)
    {
        var currentList = current.ToList();
        var currentSet = new HashSet<string>(currentList);
        var result = previous.Where(currentSet.Contains).ToList();
        var known = new HashSet<string>(result);
        foreach (var key in currentList)
        {
            if (known.Add(key)) result.Add(key);
        }
        return result;
    }

    /// <summary>Move um elemento de <paramref name="from"/> para <paramref name="to"/>.</summary>
    public static void Move<T>(IList<T> list, int from, int to)
    {
        if (from < 0 || from >= list.Count) throw new ArgumentOutOfRangeException(nameof(from));
        to = Math.Clamp(to, 0, list.Count - 1);
        if (from == to) return;
        T item = list[from];
        list.RemoveAt(from);
        list.Insert(to, item);
    }
}
