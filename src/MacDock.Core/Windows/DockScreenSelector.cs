namespace MacDock.Core.Windows;

/// <summary>
/// Decide em qual tela o Dock fica (estilo macOS): começa no principal; quando o cursor fica
/// empurrando a borda de baixo exposta de OUTRA tela por <see cref="DwellMs"/>, o Dock passa para ela.
/// Se a tela atual some, volta para o principal. Lógica pura: telas, cursor e tempo vêm de fora.
/// </summary>
/// <remarks><see cref="Tick"/> não aloca (roda a cada 60 a 100 ms com 2 ou mais telas).</remarks>
public sealed class DockScreenSelector
{
    public const int DefaultDwellMs = 300;

    private ScreenInfo[] _screens = Array.Empty<ScreenInfo>();
    private int _current = -1;
    private int _candidate = -1;
    private long _candidateSince;

    public DockScreenSelector(int dwellMs = DefaultDwellMs)
    {
        DwellMs = dwellMs;
    }

    public int DwellMs { get; }

    public IReadOnlyList<ScreenInfo> Screens => _screens;

    /// <summary>Tela atual do Dock (null antes de <see cref="UpdateScreens"/> ou sem telas).</summary>
    public ScreenInfo? Current => _current >= 0 ? _screens[_current] : null;

    /// <summary>Só vale a pena observar o cursor com 2 ou mais telas.</summary>
    public bool NeedsPolling => _screens.Length >= 2;

    /// <summary>
    /// Novo arranjo de telas (abertura, monitor ligado/desligado, resolução, DPI). Mantém a tela atual
    /// se ela ainda existe (pelo nome do dispositivo); senão volta para o principal.
    /// </summary>
    /// <returns>true se a tela do Dock mudou (outra tela, ou a mesma com retângulo/DPI diferente).</returns>
    public bool UpdateScreens(IReadOnlyList<ScreenInfo> screens)
    {
        ScreenInfo? before = Current;
        _screens = screens.ToArray();
        _candidate = -1;
        int keep = before is { } b ? MonitorLayout.IndexOfDevice(_screens, b.DeviceName) : -1;
        _current = keep >= 0 ? keep : MonitorLayout.PrimaryIndex(_screens);
        ScreenInfo? after = Current;
        if (before is null || after is null) return before.HasValue || after.HasValue;
        return !SameScreen(before.Value, after.Value);
    }

    /// <summary>
    /// Uma leitura do cursor (pixels físicos) no instante <paramref name="nowMs"/> (relógio monotônico).
    /// </summary>
    /// <returns>true se o Dock deve mudar de tela agora (já aplicado em <see cref="Current"/>).</returns>
    public bool Tick(int cursorX, int cursorY, long nowMs, bool followMouse = true)
    {
        if (!followMouse || _screens.Length < 2 || _current < 0)
        {
            _candidate = -1;
            return false;
        }

        int edge = MonitorLayout.BottomEdgeScreenAt(_screens, cursorX, cursorY);
        if (edge < 0 || edge == _current)
        {
            _candidate = -1;
            return false;
        }

        if (edge != _candidate)
        {
            _candidate = edge;
            _candidateSince = nowMs;
            return false;
        }

        if (nowMs - _candidateSince < DwellMs) return false;
        _current = edge;
        _candidate = -1;
        return true;
    }

    /// <summary>Força a tela (ex.: o usuário desligou "seguir o mouse" e quer voltar ao principal).</summary>
    public bool MoveToPrimary()
    {
        int p = MonitorLayout.PrimaryIndex(_screens);
        _candidate = -1;
        if (p == _current) return false;
        _current = p;
        return true;
    }

    private static bool SameScreen(ScreenInfo a, ScreenInfo b) =>
        string.Equals(a.DeviceName, b.DeviceName, StringComparison.OrdinalIgnoreCase)
        && a.Bounds.Equals(b.Bounds) && a.WorkArea.Equals(b.WorkArea) && a.Dpi == b.Dpi;
}
