using System.Windows;
using MacDock.Core.Dock;
using MacDock.Core.Settings;

namespace MacDock.App.Dock;

/// <summary>
/// Fixar arrastando: .exe, .lnk, .url ou pasta vindos do Explorador/área de trabalho, ou o ícone de um
/// app aberto não fixado, entram nos fixados na posição solta. Enquanto arrasta, os ícones se afastam
/// e abrem um espaço no ponto de inserção. Soltar na área dos abertos ou na Lixeira não fixa (e a
/// Lixeira continua sem aceitar arquivos, como antes). Com SyncTaskbarPins ligado o Dock também não
/// escreve na barra do Windows: o fixado fica só no Dock.
/// </summary>
public partial class DockWindow
{
    private int _dropPinnedIndex = -1;   // índice nos fixados onde vai entrar (-1 = não fixa)
    private int _dropGapVisual = -1;     // posição do espaço na lista de itens visuais
    private double _dropGapFactor;       // 0..1: largura do espaço (em ícones)
    private bool _dropGapOpen;           // alvo da animação do espaço

    private double DropTolerance => IconSizeDip * 0.35;

    private void InitDrop()
    {
        AllowDrop = true;
    }

    // ---------------- Arrastar do Explorador ----------------

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        UpdateExternalDrag(e);
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        UpdateExternalDrag(e);
    }

    protected override void OnDragLeave(DragEventArgs e)
    {
        base.OnDragLeave(e);
        SetDropTarget(-1);
        e.Handled = true;
    }

    protected override void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);
        var paths = DroppablePaths(e.Data);
        Point p = e.GetPosition(Root);
        int index = paths.Count > 0 ? DropIndexAt(p) : -1;
        CloseDropGapNow();
        e.Handled = true;
        if (index < 0) return;

        var candidates = paths.Select(DroppedPinFactory.Create).Where(c => c != null).Cast<PinnedApp>().ToList();
        int added = DropInsertion.InsertAll(_settings.Pinned, candidates, index);
        Log.Write($"Fixar arrastando: {added} de {paths.Count} item(ns) na posição {index}.");
        if (added == 0) return;
        SaveSettings();
        Refresh();
    }

    private void UpdateExternalDrag(DragEventArgs e)
    {
        var paths = DroppablePaths(e.Data);
        int index = paths.Count > 0 ? DropIndexAt(e.GetPosition(Root)) : -1;
        SetDropTarget(index);
        e.Effects = index >= 0 ? DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
    }

    private static List<string> DroppablePaths(IDataObject data)
    {
        if (!data.GetDataPresent(DataFormats.FileDrop) || data.GetData(DataFormats.FileDrop) is not string[] files) return new List<string>();
        return files.Where(f => DropInsertion.Classify(f) != DropPathKind.Unsupported).ToList();
    }

    // ---------------- Índice e espaço aberto ----------------

    /// <summary>Índice de inserção nos fixados para um ponto (DIPs da janela), ou -1 fora da área dos fixados.</summary>
    internal int DropIndexAt(Point p)
    {
        _cursorX = p.X;
        _cursorY = p.Y;
        if (p.Y < _panelRect.Top - IconSizeDip * 1.4 || _items.Count == 0) return -1;
        var slots = new List<DropSlot>(_items.Count);
        foreach (var it in _items)
        {
            if (it.Removing || (_dragging && it == _dragItem)) continue;
            slots.Add(new DropSlot(it.Kind, it.LayoutLeft, it.LayoutWidth));
        }
        return DropInsertion.InsertionIndex(slots, p.X, DropTolerance);
    }

    /// <summary>Abre (ou move) o espaço no índice; -1 fecha com animação.</summary>
    private void SetDropTarget(int pinnedIndex)
    {
        _dropPinnedIndex = pinnedIndex;
        if (pinnedIndex >= 0)
        {
            int visual = DropInsertion.VisualIndexForPinned(_items.Select(i => i.Kind).ToList(), pinnedIndex);
            if (visual != _dropGapVisual)
            {
                // Espaço muda de lugar: recomeça pequeno no lugar novo (os vizinhos deslizam).
                if (_dropGapVisual >= 0) _dropGapFactor = Math.Min(_dropGapFactor, 0.35);
                _dropGapVisual = visual;
            }
            _dropGapOpen = true;
        }
        else
        {
            _dropGapOpen = false;
        }
        EnsureAnimating();
    }

    private void CloseDropGapNow()
    {
        _dropPinnedIndex = -1;
        _dropGapOpen = false;
        _dropGapFactor = 0;
        _dropGapVisual = -1;
        EnsureAnimating();
    }

    /// <summary>Anima a largura do espaço; devolve true enquanto mexe.</summary>
    private bool UpdateDropGap(double dt)
    {
        if (_dropGapVisual < 0) return false;
        double target = _dropGapOpen ? 1 : 0;
        _dropGapFactor += (target - _dropGapFactor) * Math.Min(1, dt * 16);
        if (Math.Abs(target - _dropGapFactor) < 0.003) _dropGapFactor = target;
        if (_dropGapFactor <= 0 && !_dropGapOpen) _dropGapVisual = -1;
        return _dropGapVisual >= 0 && _dropGapFactor != target;
    }

    /// <summary>Posição do espaço na entrada do layout (ou -1), já limitada à lista atual.</summary>
    private int DropGapLayoutIndex => _dropGapVisual >= 0 && _dropGapFactor > 0 ? Math.Min(_dropGapVisual, _items.Count) : -1;

    /// <summary>Entrada do layout com o espaço aberto (um "ícone" de largura proporcional, que amplia junto).</summary>
    private DockLayoutItem[] BuildLayoutInput(double icon)
    {
        int gap = DropGapLayoutIndex;
        var input = new DockLayoutItem[_items.Count + (gap >= 0 ? 1 : 0)];
        int k = 0;
        for (int i = 0; i < _items.Count; i++)
        {
            if (i == gap) input[k++] = new DockLayoutItem(icon * _dropGapFactor, true);
            var it = _items[i];
            double w = it.IsSeparator ? SeparatorWidth : icon;
            input[k++] = new DockLayoutItem(w * it.SlotFactor, !it.IsSeparator);
        }
        if (gap == _items.Count) input[k] = new DockLayoutItem(icon * _dropGapFactor, true);
        return input;
    }

    /// <summary>Índice no resultado do layout para o item <paramref name="i"/> (pula o espaço).</summary>
    private int LayoutSlotOf(int i, int gap) => gap >= 0 && i >= gap ? i + 1 : i;

    // ---------------- App aberto arrastado para os fixados ----------------

    /// <summary>Durante o arrastar de um app aberto não fixado: abre o espaço onde ele entraria.</summary>
    private void UpdateRunningDrag()
    {
        if (_dragItem == null || _dragItem.Kind != DockItemKind.Running) return;
        SetDropTarget(_dragOutside ? -1 : DropIndexAt(new Point(_cursorX, _cursorY)));
    }

    /// <summary>Soltou um app aberto: fixa na posição (sem duplicar). Devolve true se fixou.</summary>
    private bool EndRunningDrag(DockItem item)
    {
        int index = _dropPinnedIndex;
        CloseDropGapNow();
        if (index < 0 || item.PrimaryGroup == null) return false;
        int added = DropInsertion.InsertAll(_settings.Pinned, new[] { PinnedFromGroup(item.PrimaryGroup) }, index);
        if (added > 0) Log.Write($"Fixar arrastando: app aberto fixado na posição {index}.");
        return added > 0;
    }

    // ---- Diagnóstico (--teste-soltar) ----
    internal IReadOnlyList<(DockItemKind Kind, string Name, double Left, double Width)> BenchItems =>
        _items.Select(i => (i.Kind, i.DisplayName, i.LayoutLeft, i.LayoutWidth)).ToList();

    internal int BenchDropIndex(double x) => DropIndexAt(new Point(x, _panelRect.Top + _panelRect.Height / 2));

    internal void BenchDragOver(double x) => SetDropTarget(BenchDropIndex(x));

    internal void BenchEndDrag() => SetDropTarget(-1);

    internal (int Visual, double Factor) BenchGap => (_dropGapVisual, _dropGapFactor);

    internal int BenchDropPaths(double x, IReadOnlyList<string> paths)
    {
        int index = BenchDropIndex(x);
        CloseDropGapNow();
        if (index < 0) return -1;
        var candidates = paths.Select(DroppedPinFactory.Create).Where(c => c != null).Cast<PinnedApp>().ToList();
        int added = DropInsertion.InsertAll(_settings.Pinned, candidates, index);
        if (added > 0)
        {
            SaveSettings();
            Refresh();
        }
        return index;
    }

    internal IReadOnlyList<string> BenchPinnedNames => _settings.Pinned.Select(p => p.Name).ToList();
}
