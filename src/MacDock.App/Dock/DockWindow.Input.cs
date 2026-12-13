using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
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

        if (!_dragging && (p - _pressPoint).Length > DragThreshold && _pressItem.Kind == DockItemKind.Pinned && !_pressItem.Removing)
        {
            _dragging = true;
            _dragItem = _pressItem;
        }

        if (_dragging)
        {
            _dragOutside = p.Y < _panelRect.Top - IconSizeDip * 1.4 || p.Y > Root.ActualHeight + IconSizeDip;
            ReorderDuringDrag();
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Point p = e.GetPosition(Root);
        _pressItem = ItemAt(p.X, p.Y);
        _pressPoint = p;
        if (_pressItem != null) CaptureMouse();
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
    /// Comportamento do clique (igual à barra do Windows):
    /// fechado → abre (com pulo); em segundo plano → traz para frente; já ativo → minimiza.
    /// </summary>
    private void OnItemClick(DockItem item)
    {
        if (item.Kind == DockItemKind.Trash)
        {
            RecycleBinService.Open();
            return;
        }

        var windows = item.Windows.ToList();
        if (windows.Count == 0)
        {
            if (item.Pinned != null && AppLauncher.Launch(item.Pinned)) StartBounce(item);
            return;
        }

        IntPtr fg = User32.GetForegroundWindow();
        if (windows.Any(w => w.Handle == fg) && !User32.IsIconic(fg))
        {
            WindowActions.Minimize(fg);
        }
        else
        {
            // Janela mais recente (ordem Z); se todas minimizadas, restaura a primeira.
            var target = windows.FirstOrDefault(w => !User32.IsIconic(w.Handle)) ?? windows[0];
            WindowActions.Activate(target.Handle);
        }
        _refreshDebounce.Stop();
        _refreshDebounce.Start();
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

    private void ReorderDuringDrag()
    {
        if (_dragItem == null || _dragOutside) return;
        int idx = _items.IndexOf(_dragItem);
        if (idx < 0) return;

        if (idx > 0 && _items[idx - 1].Kind == DockItemKind.Pinned && _cursorX < Center(_items[idx - 1]))
            SwapPinned(idx, idx - 1);
        else if (idx + 1 < _items.Count && _items[idx + 1].Kind == DockItemKind.Pinned && _cursorX > Center(_items[idx + 1]))
            SwapPinned(idx, idx + 1);

        static double Center(DockItem i) => i.LayoutLeft + i.LayoutWidth / 2;
    }

    private void SwapPinned(int from, int to)
    {
        var a = _items[from].Pinned;
        var b = _items[to].Pinned;
        if (a == null || b == null) return;
        DockOrdering.Move(_items, from, to);
        int pa = _settings.Pinned.IndexOf(a);
        int pb = _settings.Pinned.IndexOf(b);
        if (pa >= 0 && pb >= 0) DockOrdering.Move(_settings.Pinned, pa, pb);
    }

    private void EndDrag()
    {
        var item = _dragItem;
        bool outside = _dragOutside;
        _dragging = false;
        _dragOutside = false;
        _dragItem = null;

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

    // ---------------- Menu ----------------

    private void ShowMenu(DockItem item)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = item.Image ?? (UIElement)Root,
            Placement = PlacementMode.Top,
        };

        if (item.Kind == DockItemKind.Trash) BuildTrashMenu(menu);
        else BuildAppMenu(menu, item);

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
        var empty = CreateMenuItem("Esvaziar Lixeira", () =>
        {
            RecycleBinService.Empty(_hwnd);
            UpdateTrash();
        });
        empty.IsEnabled = _trashFull;
        menu.Items.Add(empty);
    }

    private void BuildAppMenu(ContextMenu menu, DockItem item)
    {
        var windows = item.Windows.ToList();
        IntPtr fg = User32.GetForegroundWindow();

        if (windows.Count > 0)
        {
            foreach (var w in windows)
            {
                string title = w.Title.Length > 60 ? w.Title[..57] + "…" : w.Title;
                var mi = CreateMenuItem(title, () => WindowActions.Activate(w.Handle));
                mi.IsChecked = w.Handle == fg;
                menu.Items.Add(mi);
            }
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(CreateMenuItem("Abrir nova janela", () => OpenNewInstance(item)));

        string? reveal = item.RevealPath;
        if (reveal != null) menu.Items.Add(CreateMenuItem("Mostrar no Explorer", () => AppLauncher.ShowInExplorer(reveal)));

        menu.Items.Add(new Separator());
        if (item.Pinned != null)
        {
            var pinned = item.Pinned;
            menu.Items.Add(CreateMenuItem("Remover do Dock", () =>
            {
                _settings.Pinned.Remove(pinned);
                SaveSettings();
                Refresh();
            }));
        }
        else if (item.PrimaryGroup != null)
        {
            var group = item.PrimaryGroup;
            menu.Items.Add(CreateMenuItem("Manter no Dock", () =>
            {
                _settings.Pinned.Add(PinnedFromGroup(group));
                SaveSettings();
                Refresh();
            }));
        }

        if (windows.Count > 0)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(CreateMenuItem("Sair", () =>
            {
                foreach (var w in windows) WindowActions.Close(w.Handle);
            }));
        }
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
