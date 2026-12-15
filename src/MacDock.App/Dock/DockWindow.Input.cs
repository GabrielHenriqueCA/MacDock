using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MacDock.Core.Dock;
using MacDock.Core.Native;
using MacDock.Core.Settings;
using MacDock.Core.Shell;
using MacDock.Core.Windows;

namespace MacDock.App.Dock;

public partial class DockWindow
{
    private const double DragThreshold = 6;

    private DockItem? _pressItem;
    private Point _pressPoint;
    private bool _dragging;
    private bool _dragOutside;
    private DockItem? _dragItem;
    private bool _menuOpen;
    private DockItem? _pickerItem;

    /// <summary>Item sob o ponto (DIPs da janela), usando o layout do último quadro.</summary>
    private DockItem? ItemAt(double x, double y)
    {
        if (!_hoverRect.Contains(new Point(x, y)) && !_panelRect.Contains(new Point(x, y))) return null;
        double half = Gap / 2;
        foreach (var item in _items)
        {
            if (item.IsSeparator || item.Removing) continue;
            if (x >= item.LayoutLeft - half && x <= item.LayoutLeft + item.LayoutWidth + half) return item;
        }
        return null;
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        EnsureAnimating();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point p = e.GetPosition(Root);
        _cursorX = p.X;
        _cursorY = p.Y;
        EnsureAnimating();

        if (_pressItem == null || e.LeftButton != MouseButtonState.Pressed) return;

        // Fixado: reordena ou remove. App aberto não fixado: arrastar para os fixados fixa (DockWindow.Drop.cs).
        if (!_dragging && (p - _pressPoint).Length > DragThreshold && _pressItem.Kind is DockItemKind.Pinned or DockItemKind.Running && !_pressItem.Removing)
        {
            _dragging = true;
            _dragItem = _pressItem;
        }

        if (_dragging)
        {
            _dragOutside = p.Y < _panelRect.Top - IconSizeDip * 1.4 || p.Y > Root.ActualHeight + IconSizeDip;
            ReorderDuringDrag();
            UpdateRunningDrag();
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Point p = e.GetPosition(Root);
        _pressItem = ItemAt(p.X, p.Y);
        _pressPoint = p;
        if (_pressItem != null)
        {
            CaptureMouse();
            EnsureAnimating(); // escurece o ícone pressionado
        }
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        Point p = e.GetPosition(Root);
        var pressed = _pressItem;
        _pressItem = null;
        if (IsMouseCaptured) ReleaseMouseCapture();

        if (_dragging)
        {
            EndDrag();
        }
        else if (pressed != null && ItemAt(p.X, p.Y) == pressed)
        {
            OnItemClick(pressed);
        }
        EnsureAnimating();
        e.Handled = true;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton != MouseButton.Middle) return;
        Point p = e.GetPosition(Root);
        var item = ItemAt(p.X, p.Y);
        if (item != null && item.IsApp) OpenNewInstance(item);
        e.Handled = true;
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        Point p = e.GetPosition(Root);
        var item = ItemAt(p.X, p.Y);
        if (item != null) ShowMenu(item);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragging) EndDrag();
        _pressItem = null;
    }

    // ---------------- Clique ----------------

    /// <summary>
    /// Clique: Lixeira abre; Launchpad abre/fecha a grade de apps; app fechado abre (com pulo);
    /// app com 2+ janelas mostra o seletor de janelas (escolha com miniaturas); com 1 janela:
    /// em segundo plano → traz para frente, já ativa → minimiza (como no Windows).
    /// </summary>
    private void OnItemClick(DockItem item)
    {
        bool reopenSamePicker = _picker != null && _pickerItem == item;
        ClosePicker();

        switch (item.Kind)
        {
            case DockItemKind.Trash:
                RecycleBinService.Open();
                return;
            case DockItemKind.Launchpad:
                ToggleLaunchpad();
                return;
        }

        var windows = item.Windows.ToList();
        if (windows.Count == 0)
        {
            if (item.Pinned != null && AppLauncher.Launch(item.Pinned)) StartBounce(item);
            return;
        }

        if (windows.Count >= 2)
        {
            if (!reopenSamePicker) ShowPicker(item, windows);
            return;
        }

        IntPtr fg = User32.GetForegroundWindow();
        var only = windows[0];
        // Com o efeito gênio ligado, minimizar e restaurar pelo Dock animam até o ícone (DockWindow.Genie.cs).
        if (only.Handle == fg && !User32.IsIconic(fg)) MinimizeFromDock(fg, item);
        else ActivateFromDock(only.Handle, item);
        _refreshDebounce.Stop();
        _refreshDebounce.Start();
    }

    private void ShowPicker(DockItem item, IReadOnlyList<WindowInfo> windows)
    {
        if (item.Image == null) return;
        // PointToScreen devolve pixels físicos; o seletor é posicionado na tela do Dock, com o DPI dela.
        Point topCenterPx = PointToScreen(new Point(item.LayoutLeft + item.LayoutWidth / 2, item.IconTop));
        var anchor = new POINT { X = (int)Math.Round(topCenterPx.X), Y = (int)Math.Round(topCenterPx.Y) };
        RECT screen = CurrentMonitor?.Bounds ?? _monitorPx;
        double scale = CurrentMonitor?.Scale ?? VisualTreeHelper.GetDpi(this).DpiScaleX;

        _picker = new WindowPicker(item.DisplayName, windows, item.Image.Source, User32.GetForegroundWindow(), !_theme.IsLight);
        _pickerItem = item;
        var picker = _picker;
        picker.Closed += (_, _) =>
        {
            if (_picker == picker)
            {
                _picker = null;
                // Mantém a referência um instante: o clique no mesmo ícone que fechou o seletor não reabre.
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => _pickerItem = null);
            }
        };
        picker.ShowAbove(anchor, screen, scale);
    }

    private void ClosePicker()
    {
        _picker?.CloseSafe();
        _picker = null;
    }

    private void OpenNewInstance(DockItem item)
    {
        bool ok;
        if (item.Pinned != null) ok = AppLauncher.Launch(item.Pinned);
        else
        {
            var g = item.PrimaryGroup;
            ok = g != null && AppLauncher.LaunchNew(g.Identity.ExePath, g.Identity.Aumid, g.IsPackaged);
        }
        if (ok && !item.IsRunning) StartBounce(item);
    }

    // ---------------- Arrastar ----------------

    /// <summary>Troca com o fixado vizinho quando o cursor passa do centro dele (pula o Launchpad).</summary>
    private void ReorderDuringDrag()
    {
        if (_dragItem == null || _dragOutside || _dragItem.Kind != DockItemKind.Pinned) return;
        int idx = _items.IndexOf(_dragItem);
        if (idx < 0) return;

        int prev = NeighborPinned(idx, -1);
        int next = NeighborPinned(idx, +1);
        if (prev >= 0 && _cursorX < Center(_items[prev])) SwapPinned(idx, prev);
        else if (next >= 0 && _cursorX > Center(_items[next])) SwapPinned(idx, next);

        static double Center(DockItem i) => i.LayoutLeft + i.LayoutWidth / 2;
    }

    private int NeighborPinned(int idx, int dir)
    {
        for (int i = idx + dir; i >= 0 && i < _items.Count; i += dir)
        {
            var k = _items[i].Kind;
            if (k == DockItemKind.Pinned) return i;
            if (k != DockItemKind.Launchpad) return -1;
        }
        return -1;
    }

    private void SwapPinned(int a, int b)
    {
        var pa = _items[a].Pinned;
        var pb = _items[b].Pinned;
        if (pa == null || pb == null) return;
        (_items[a], _items[b]) = (_items[b], _items[a]);
        int ia = _settings.Pinned.IndexOf(pa);
        int ib = _settings.Pinned.IndexOf(pb);
        if (ia >= 0 && ib >= 0) (_settings.Pinned[ia], _settings.Pinned[ib]) = (_settings.Pinned[ib], _settings.Pinned[ia]);
    }

    private void EndDrag()
    {
        var item = _dragItem;
        bool outside = _dragOutside;
        _dragging = false;
        _dragOutside = false;
        _dragItem = null;

        if (item?.Kind == DockItemKind.Running)
        {
            // App aberto solto na área dos fixados: fixa na posição (solto fora, nada muda).
            if (EndRunningDrag(item))
            {
                SaveSettings();
                Refresh();
            }
            EnsureAnimating();
            return;
        }

        if (item?.Pinned != null && outside)
        {
            // Arrastado para fora: remove com efeito sumindo.
            _settings.Pinned.Remove(item.Pinned);
            item.Removing = true;
            item.RemoveStart = DateTime.UtcNow;
            item.RemoveSize = item.IconSize;
            item.RemoveCenter = new Point(_cursorX, _cursorY);
        }

        SaveSettings();
        EnsureAnimating();
    }

    // ---------------- Menu (igual ao do macOS) ----------------

    private void ShowMenu(DockItem item)
    {
        ClosePicker();
        var menu = new ContextMenu
        {
            PlacementTarget = item.Image ?? (UIElement)Root,
            Placement = PlacementMode.Top,
        };

        switch (item.Kind)
        {
            case DockItemKind.Trash:
                BuildTrashMenu(menu);
                break;
            case DockItemKind.Launchpad:
                menu.Items.Add(CreateMenuItem("Abrir", ToggleLaunchpad));
                menu.Items.Add(new Separator());
                menu.Items.Add(CreateMenuItem("Remover do Dock", () =>
                {
                    _settings.ShowLaunchpad = false;
                    SaveSettings();
                    Refresh();
                }));
                break;
            default:
                BuildAppMenu(menu, item);
                break;
        }

        if (menu.Items.Count == 0) return;
        _menuOpen = true;
        _hovering = false;
        menu.Closed += (_, _) =>
        {
            _menuOpen = false;
            EnsureAnimating();
        };
        menu.IsOpen = true;
        EnsureAnimating();
    }

    private void BuildTrashMenu(ContextMenu menu)
    {
        menu.Items.Add(CreateMenuItem("Abrir", RecycleBinService.Open));
        menu.Items.Add(new Separator());
        var empty = CreateMenuItem("Esvaziar Lixeira", () =>
        {
            RecycleBinService.Empty(_hwnd);
            UpdateTrash();
        });
        empty.IsEnabled = _trashFull;
        menu.Items.Add(empty);
    }

    /// <summary>
    /// Mesma estrutura do Dock do macOS: janelas abertas (✓ na da frente), Opções ›
    /// (Manter no Dock, Mostrar no Explorador), Mostrar Todas as Janelas, Ocultar, Encerrar.
    /// App fechado: Opções › e Abrir.
    /// </summary>
    private void BuildAppMenu(ContextMenu menu, DockItem item)
    {
        var windows = item.Windows.ToList();
        IntPtr fg = User32.GetForegroundWindow();

        if (windows.Count > 0)
        {
            foreach (var w in windows)
            {
                string title = string.IsNullOrWhiteSpace(w.Title) ? item.DisplayName : w.Title;
                if (title.Length > 60) title = title[..57] + "…";
                var mi = CreateMenuItem(title, () => ActivateFromDock(w.Handle, item));
                mi.IsChecked = w.Handle == fg;
                menu.Items.Add(mi);
            }
            menu.Items.Add(new Separator());
        }

        var options = new MenuItem { Header = "Opções" };
        bool pinned = item.Pinned != null;
        var keep = CreateMenuItem("Manter no Dock", () =>
        {
            if (item.Pinned != null) _settings.Pinned.Remove(item.Pinned);
            else if (item.PrimaryGroup != null) _settings.Pinned.Add(PinnedFromGroup(item.PrimaryGroup));
            SaveSettings();
            Refresh();
        });
        keep.IsChecked = pinned;
        options.Items.Add(keep);
        string? reveal = item.RevealPath;
        if (reveal != null)
        {
            options.Items.Add(new Separator());
            options.Items.Add(CreateMenuItem("Mostrar no Explorador", () => AppLauncher.ShowInExplorer(reveal)));
        }
        menu.Items.Add(options);
        menu.Items.Add(new Separator());

        if (windows.Count == 0)
        {
            menu.Items.Add(CreateMenuItem("Abrir", () => OnItemClick(item)));
            return;
        }

        menu.Items.Add(CreateMenuItem("Nova Janela", () => OpenNewInstance(item)));
        if (windows.Count > 1) menu.Items.Add(CreateMenuItem("Mostrar Todas as Janelas", () => ShowPicker(item, windows)));
        menu.Items.Add(CreateMenuItem("Ocultar", () =>
        {
            foreach (var w in windows) MinimizeFromDock(w.Handle, item);
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(CreateMenuItem("Encerrar", () =>
        {
            foreach (var w in windows) WindowActions.Close(w.Handle);
        }));
    }

    private static PinnedApp PinnedFromGroup(AppGroup group)
    {
        var id = group.Identity;
        bool useAumid = !string.IsNullOrEmpty(id.Aumid) && (group.IsPackaged || string.IsNullOrEmpty(id.ExePath));
        return new PinnedApp
        {
            Name = group.DisplayName,
            LaunchPath = useAumid ? "shell:AppsFolder\\" + id.Aumid : id.ExePath ?? string.Empty,
            ExePath = id.ExePath,
            Aumid = id.Aumid,
        };
    }

    private static MenuItem CreateMenuItem(string header, Action action)
    {
        var mi = new MenuItem { Header = header };
        mi.Click += (_, _) => action();
        return mi;
    }
}
