using System.Windows.Threading;
using MacDock.App.Dock;
using MacDock.Core.Settings;

namespace MacDock.App.Settings;

/// <summary>
/// Ponte entre a tela de Configurações e o resto do app: aplica cada opção na hora (Dock, barra de
/// menu, início com o Windows) e grava o settings.json. Opções que já têm setter no Dock passam por ele.
/// No modo de prévia (--teste-config) só altera a cópia em memória: nada é aplicado nem gravado.
/// </summary>
internal sealed class SettingsHost
{
    private readonly SettingsStore? _store;
    private readonly DockWindow? _dock;
    private readonly Action<bool>? _setMenuBar;
    private readonly Action? _applyStartup;
    private readonly DispatcherTimer _saveDebounce;
    private bool _dirty;

    public SettingsHost(DockSettings settings, SettingsStore? store, DockWindow? dock, Action<bool>? setMenuBar, Action? applyStartup)
    {
        Settings = settings;
        _store = store;
        _dock = dock;
        _setMenuBar = setMenuBar;
        _applyStartup = applyStartup;
        // Sliders mudam muitas vezes por segundo: o Dock reage a cada passo, o disco só no fim.
        _saveDebounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
        _saveDebounce.Tick += (_, _) => Flush();
    }

    /// <summary>Cópia em memória para a prévia: nenhuma ação toca o Dock, o registro ou o disco.</summary>
    public static SettingsHost Preview(DockSettings copy) => new(copy, null, null, null, null);

    public DockSettings Settings { get; }

    public bool IsPreview => _store is null;

    // ---------------- Dock ----------------

    public void SetIconSize(double value) => Tune(() => Settings.IconSize = SettingsRules.ClampIconSize(value));

    public void SetMagnification(bool on) => Tune(() => Settings.Magnification = on);

    public void SetMaxScale(double value) => Tune(() => Settings.MaxScale = SettingsRules.ClampMaxScale(value));

    public void SetShowLaunchpad(bool on) => Tune(() => Settings.ShowLaunchpad = on);

    public void SetMaxFps(int value) => Tune(() => Settings.MaxFps = SettingsRules.NormalizeFps(value));

    public void SetReserveScreenSpace(bool on) => Tune(() => Settings.ReserveScreenSpace = on);

    public void SetAutoHide(bool on)
    {
        if (_dock != null) _dock.AutoHide = on;
        else Settings.AutoHide = on;
    }

    public void SetFollowMouse(bool on)
    {
        if (_dock != null) _dock.FollowMouseAcrossScreens = on;
        else Settings.FollowMouseAcrossScreens = on;
    }

    // ---------------- Efeitos ----------------
    // Lidos pelo Dock quando desenha os contadores e quando anima a minimização.

    public void SetShowBadges(bool on) => Tune(() => Settings.ShowBadges = on);

    public void SetGenieEffect(bool on) => Tune(() => Settings.GenieEffect = on, applyDock: false);

    // ---------------- Sistema ----------------

    public void SetHideNativeTaskbar(bool on)
    {
        if (_dock != null) _dock.NativeTaskbarHidden = on;
        else Settings.HideNativeTaskbar = on;
    }

    public void SetStartWithWindows(bool on)
    {
        Settings.StartWithWindows = on;
        SaveNow();
        _applyStartup?.Invoke();
    }

    public void SetSyncTaskbarPins(bool on)
    {
        if (_dock != null) _dock.SyncTaskbarPins = on;
        else Settings.SyncTaskbarPins = on;
    }

    public void SetShowMenuBar(bool on)
    {
        Settings.ShowMenuBar = on;
        SaveNow();
        _setMenuBar?.Invoke(on);
    }

    /// <summary>Volta as opções ao padrão (fixados preservados) e aplica cada uma que mudou.</summary>
    public IReadOnlyList<string> RestoreDefaults()
    {
        // Valores atuais nos setters com efeito colateral, antes de sobrescrever.
        bool hideBefore = Settings.HideNativeTaskbar, followBefore = Settings.FollowMouseAcrossScreens;
        bool syncBefore = Settings.SyncTaskbarPins;
        var changed = SettingsRules.RestoreDefaults(Settings);
        if (changed.Count == 0) return changed;

        if (_dock != null)
        {
            // Setters do Dock comparam com o valor salvo: devolve o antigo e deixa o setter aplicar.
            if (changed.Contains(nameof(DockSettings.HideNativeTaskbar)))
            {
                bool v = Settings.HideNativeTaskbar;
                Settings.HideNativeTaskbar = hideBefore;
                _dock.NativeTaskbarHidden = v;
            }
            if (changed.Contains(nameof(DockSettings.FollowMouseAcrossScreens)))
            {
                bool v = Settings.FollowMouseAcrossScreens;
                Settings.FollowMouseAcrossScreens = followBefore;
                _dock.FollowMouseAcrossScreens = v;
            }
            if (changed.Contains(nameof(DockSettings.SyncTaskbarPins)))
            {
                bool v = Settings.SyncTaskbarPins;
                Settings.SyncTaskbarPins = syncBefore;
                _dock.SyncTaskbarPins = v;
            }
            if (changed.Contains(nameof(DockSettings.AutoHide))) _dock.AutoHide = Settings.AutoHide;
            _dock.ApplySettings();
        }
        if (changed.Contains(nameof(DockSettings.StartWithWindows))) _applyStartup?.Invoke();
        if (changed.Contains(nameof(DockSettings.ShowMenuBar))) _setMenuBar?.Invoke(Settings.ShowMenuBar);
        SaveNow();
        Log.Write("Configurações restauradas ao padrão: " + string.Join(", ", changed));
        return changed;
    }

    /// <summary>Grava o que estiver pendente (chamado ao fechar a janela).</summary>
    public void Flush()
    {
        _saveDebounce.Stop();
        if (!_dirty) return;
        SaveNow();
    }

    private void Tune(Action change, bool applyDock = true)
    {
        change();
        if (applyDock) _dock?.ApplySettings();
        if (IsPreview) return;
        _dirty = true;
        _saveDebounce.Stop();
        _saveDebounce.Start();
    }

    private void SaveNow()
    {
        _saveDebounce.Stop();
        _dirty = false;
        if (_store is null) return;
        try
        {
            _store.Save(Settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("Falha ao salvar configurações: " + ex.Message);
        }
    }
}
