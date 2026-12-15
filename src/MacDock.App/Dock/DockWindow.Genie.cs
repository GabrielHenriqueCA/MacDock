using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using MacDock.Core.Native;
using MacDock.Core.Settings;
using MacDock.Core.Shell;
using MacDock.Core.Windows;

namespace MacDock.App.Dock;

/// <summary>
/// Efeito gênio: minimizar pelo Dock captura a janela, minimiza e mostra a imagem escorrendo até o
/// ícone (<see cref="GenieOverlay"/>); restaurar pelo Dock faz o caminho inverso e só então restaura.
///
/// Animação do Windows: fica desligada (SPI_SETANIMATION) só durante cada gênio e volta logo depois
/// (<see cref="MinimizeAnimation"/>, com o original salvo em %APPDATA%\MacDock\min-animation.json).
/// Assim minimizar pelo botão _ da janela continua com a animação do Windows, sem cache de imagens em
/// segundo plano nem custo em ocioso. Restaurar com gênio usa a imagem guardada quando a janela foi
/// minimizada pelo Dock; sem ela (minimizada pelo _), restaura com a animação do Windows.
/// </summary>
public partial class DockWindow
{
    private const int GenieCacheSize = 6;
    private const int SpiWaitMs = 120; // limite de espera pela troca da animação do Windows

    // Opção GenieEffect de DockSettings, lida por reflexão para não depender da ordem em que o campo
    // entra no arquivo de configurações; ausente = ligado (o padrão da opção).
    private static readonly PropertyInfo? GenieSettingProperty = typeof(DockSettings).GetProperty("GenieEffect", typeof(bool));

    private readonly MinimizeAnimation _minAnimation = new(MinimizeAnimation.DefaultStatePath);
    private readonly Dictionary<IntPtr, GenieShot> _genieShots = new();
    private GenieOverlay? _genie;

    private bool GenieEnabled => !BenchMode && (GenieSettingProperty?.GetValue(_settings) as bool? ?? true);

    /// <summary>Na abertura: se o app caiu no meio de um gênio, devolve a animação do Windows.</summary>
    private void InitGenie()
    {
        if (BenchMode) return;
        try
        {
            _minAnimation.RecoverIfNeeded();
        }
        catch (Exception ex)
        {
            Log.Write("Gênio: falha ao recuperar a animação do Windows: " + ex.Message);
        }
    }

    /// <summary>
    /// Aplica a opção GenieEffect na hora (chamado pela janela de Configurações). Desligada: cancela o
    /// que estiver animando, devolve a animação do Windows ao original e esquece as imagens guardadas.
    /// </summary>
    public void ApplyGenieSetting()
    {
        if (GenieEnabled) return;
        _genie?.CancelAll();
        RestoreSystemAnimation();
        _genieShots.Clear();
    }

    /// <summary>Devolve a animação de minimizar do Windows (sair, erro fatal, fim de sessão).</summary>
    public void RestoreSystemAnimation()
    {
        try
        {
            _minAnimation.Restore();
        }
        catch (Exception ex)
        {
            Log.Write("Gênio: falha ao devolver a animação do Windows: " + ex.Message);
        }
    }

    private void ShutdownGenie()
    {
        try
        {
            _genie?.Close();
        }
        catch (Exception ex)
        {
            Log.Write("Gênio: falha ao fechar o overlay: " + ex.Message);
        }
        _genie = null;
        _genieShots.Clear();
        if (!BenchMode) RestoreSystemAnimation(); // Dock de teste nunca mexe no estado do Dock de verdade
    }

    /// <summary>Minimiza pelo Dock: com gênio se ligado e a captura der certo; senão, como antes.</summary>
    private void MinimizeFromDock(IntPtr hwnd, DockItem item)
    {
        if (!User32.IsWindow(hwnd) || User32.IsIconic(hwnd)) return;
        if (!GenieEnabled || !TryGenieMinimize(hwnd, IconRectPx(item))) WindowActions.Minimize(hwnd);
    }

    /// <summary>Ativa pelo Dock: janela minimizada com imagem guardada volta com o gênio inverso.</summary>
    private void ActivateFromDock(IntPtr hwnd, DockItem item)
    {
        if (!GenieEnabled || !User32.IsIconic(hwnd) || !TryGenieRestore(hwnd, IconRectPx(item), () => WindowActions.Activate(hwnd)))
            WindowActions.Activate(hwnd);
    }

    private bool TryGenieMinimize(IntPtr hwnd, RECT iconPx)
    {
        GenieShot? shot;
        try
        {
            shot = GenieCapture.Capture(hwnd);
        }
        catch (Exception ex)
        {
            Log.Write("Gênio: captura falhou: " + ex.Message);
            return false;
        }
        if (shot == null) return false;
        return PlayGenieMinimize(shot, iconPx, () => WindowActions.Minimize(hwnd), hwnd);
    }

    /// <summary>Toca o gênio de minimizar; <paramref name="minimize"/> roda quando o 1º quadro já cobre a janela.</summary>
    internal bool PlayGenieMinimize(GenieShot shot, RECT iconPx, Action minimize, IntPtr hwnd, Action<int, double>? done = null)
    {
        _genie ??= new GenieOverlay();
        _minAnimation.Hold(genieEnabled: true);
        bool released = false;
        void Release()
        {
            if (released) return;
            released = true;
            _minAnimation.Release();
        }
        try
        {
            _genie.Play(new GenieJob
            {
                Image = shot.Image,
                WindowPx = shot.Visible,
                IconPx = iconPx,
                Covered = () =>
                {
                    _minAnimation.WaitApplied(SpiWaitMs); // animação do Windows já desligada
                    minimize();
                },
                Done = (frames, secs) =>
                {
                    Release();
                    done?.Invoke(frames, secs);
                },
            });
        }
        catch (Exception ex)
        {
            Release();
            Log.Write("Gênio: falha ao animar: " + ex.Message);
            return false;
        }
        RememberShot(hwnd, shot);
        return true;
    }

    private bool TryGenieRestore(IntPtr hwnd, RECT iconPx, Action restore)
    {
        if (!_genieShots.TryGetValue(hwnd, out var shot)) return false;
        _genieShots.Remove(hwnd);
        if (!User32.IsWindow(hwnd)) return false;
        return PlayGenieRestore(shot, hwnd, iconPx, restore);
    }

    /// <summary>Toca o gênio inverso até o retângulo de restauração; <paramref name="restore"/> roda no último quadro.</summary>
    internal bool PlayGenieRestore(GenieShot shot, IntPtr hwnd, RECT iconPx, Action restore, Action<int, double>? done = null)
    {
        RECT target = RestoreTarget(hwnd, shot);
        _genie ??= new GenieOverlay();
        _minAnimation.Hold(genieEnabled: true);
        bool released = false;
        void Release()
        {
            if (released) return;
            released = true;
            _minAnimation.Release();
        }
        try
        {
            _genie.Play(new GenieJob
            {
                Image = shot.Image,
                WindowPx = target,
                IconPx = iconPx,
                Reverse = true,
                Finished = () =>
                {
                    _minAnimation.WaitApplied(SpiWaitMs);
                    restore();
                },
                Done = (frames, secs) =>
                {
                    Release();
                    done?.Invoke(frames, secs);
                },
            });
            return true;
        }
        catch (Exception ex)
        {
            Release();
            Log.Write("Gênio: falha ao animar: " + ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Para onde a janela volta (GetWindowPlacement em coordenadas de tela), sem as bordas invisíveis
    /// medidas na captura. Se a posição não bater com a da captura (ex.: maximizada), usa a da placement.
    /// </summary>
    internal static RECT RestoreTarget(IntPtr hwnd, GenieShot shot)
    {
        RECT? placed = GenieNative.RestoreRect(hwnd, out bool maximized);
        if (placed is not RECT r || r.Width <= 0) return shot.Visible;
        if (maximized) return r;
        return new RECT
        {
            Left = r.Left + (shot.Visible.Left - shot.Window.Left),
            Top = r.Top + (shot.Visible.Top - shot.Window.Top),
            Right = r.Right - (shot.Window.Right - shot.Visible.Right),
            Bottom = r.Bottom - (shot.Window.Bottom - shot.Visible.Bottom),
        };
    }

    /// <summary>Guarda a imagem (reduzida, depois da animação) para o gênio inverso. No máximo 6 janelas.</summary>
    private void RememberShot(IntPtr hwnd, GenieShot shot)
    {
        if (hwnd == IntPtr.Zero) return;
        foreach (var dead in _genieShots.Keys.Where(h => !User32.IsWindow(h)).ToList()) _genieShots.Remove(dead);
        while (_genieShots.Count >= GenieCacheSize)
            _genieShots.Remove(_genieShots.OrderBy(kv => kv.Value.At).First().Key);
        _genieShots[hwnd] = shot;
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            if (_genieShots.TryGetValue(hwnd, out var cur) && cur == shot) _genieShots[hwnd] = GenieCapture.Shrink(shot);
        });
    }

    /// <summary>Retângulo do ícone na tela (pixels físicos), como desenhado agora.</summary>
    private RECT IconRectPx(DockItem item)
    {
        double size = item.IconSize > 0 ? item.IconSize : IconSizeDip;
        double left = item.LayoutLeft + (item.LayoutWidth - size) / 2;
        Point tl = PointToScreen(new Point(left, item.IconTop));
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int px = (int)Math.Round(size * scale);
        return new RECT { Left = (int)Math.Round(tl.X), Top = (int)Math.Round(tl.Y), Right = (int)Math.Round(tl.X) + px, Bottom = (int)Math.Round(tl.Y) + px };
    }
}
