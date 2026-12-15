using System.Windows;

namespace MacDock.App.Dock;

/// <summary>
/// Reação às opções alteradas na tela de Configurações, sem recriar a janela. Opções com setter
/// próprio (AutoHide, NativeTaskbarHidden, FollowMouseAcrossScreens) continuam pelos setters.
/// </summary>
public partial class DockWindow
{
    /// <summary>
    /// Reaplica tamanho dos ícones, ampliação, escala máxima, Launchpad, limite de quadros e faixa
    /// reservada a partir das settings atuais. Não grava o arquivo: quem altera decide quando salvar.
    /// </summary>
    public void ApplySettings()
    {
        if (_shuttingDown || _hwnd == IntPtr.Zero) return;

        MaxFps = _settings.MaxFps;

        var radius = new CornerRadius(CornerRadiusDip);
        PanelBg.CornerRadius = radius;
        ShadowShape.CornerRadius = radius;

        // Os ícones têm caixa fixa (tamanho máximo ampliado); posição e escala vêm do transform.
        double box = IconBoxDip;
        foreach (var item in _byKey.Values)
        {
            if (item.Image == null) continue;
            item.Image.Width = box;
            item.Image.Height = box;
        }

        if (!_settings.ShowLaunchpad && _launchpad?.IsOpen == true) _launchpad.HideAnimated();

        // Launchpad ligado/desligado muda a lista de itens; Refresh também recalcula a largura.
        Refresh();
        // Altura da janela depende do tamanho e da escala: reposiciona sempre (também liga ou
        // libera a faixa reservada e recalcula a distância do ocultar automático).
        _windowWidthDip = DesiredWindowWidthDip();
        PositionOnDockScreen();
        AutoHideTick();
        EnsureAnimating(); // um quadro para assentar ícones e fundo no tamanho novo
    }

    /// <summary>Liga ou desliga a sincronização com os fixados da barra (pasta de atalhos e Taskband).</summary>
    public bool SyncTaskbarPins
    {
        get => _settings.SyncTaskbarPins;
        set
        {
            if (_settings.SyncTaskbarPins == value) return;
            _settings.SyncTaskbarPins = value;
            SaveSettings();
            if (_shuttingDown || BenchMode) return;
            if (value)
            {
                StartPinWatcher();
                StartTaskbandWatcher();
            }
            else
            {
                _pinWatcher?.Dispose();
                _pinWatcher = null;
                StopTaskbandWatcher();
            }
        }
    }
}
