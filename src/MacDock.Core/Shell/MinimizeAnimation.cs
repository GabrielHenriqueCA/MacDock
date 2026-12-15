using System.Runtime.InteropServices;
using System.Text.Json;

namespace MacDock.Core.Shell;

/// <summary>Decisões puras sobre a animação de minimizar do Windows (testadas em MinimizeAnimationTests).</summary>
public static class MinimizeAnimationPolicy
{
    /// <summary>Valor válido de ANIMATIONINFO.iMinAnimate (0 ou 1); qualquer outra coisa é descartada.</summary>
    public static int? Sanitize(int? value) => value is 0 or 1 ? value : null;

    /// <summary>
    /// Desligar a animação do sistema agora? Só com o gênio ligado, quando o sistema anima
    /// (valor diferente de 0) e se a leitura deu certo.
    /// </summary>
    public static bool ShouldSuppress(bool genieEnabled, int? current) => genieEnabled && current is not null and not 0;

    /// <summary>
    /// Valor a devolver ao sistema, ou null se não há nada a fazer: precisa de um original salvo válido
    /// e diferente do atual.
    /// </summary>
    public static int? ValueToRestore(int? saved, int? current)
    {
        int? s = Sanitize(saved);
        if (s is null) return null;
        return current == s ? null : s;
    }

    /// <summary>
    /// Na abertura: se ficou arquivo de estado (execução anterior caiu no meio de uma animação),
    /// devolve o valor salvo. Arquivo ilegível é só apagado.
    /// </summary>
    public static StartupRecovery OnStartup(bool stateFileExists, int? saved, int? current)
    {
        if (!stateFileExists) return new StartupRecovery(false, null);
        return new StartupRecovery(true, ValueToRestore(saved, current));
    }
}

/// <param name="DeleteStateFile">Apagar o arquivo de estado.</param>
/// <param name="RestoreValue">Valor a aplicar no sistema (null = nada).</param>
public readonly record struct StartupRecovery(bool DeleteStateFile, int? RestoreValue);

/// <summary>
/// Liga e desliga a animação de minimizar/maximizar do Windows (SPI_GETANIMATION/SPI_SETANIMATION,
/// ANIMATIONINFO.iMinAnimate) só durante o efeito gênio do Dock. Mesmo padrão do
/// <see cref="NativeTaskbar"/>: o valor original vai para um json em %APPDATA%\MacDock antes de mudar
/// e volta ao fim, ao sair, em erro fatal e na próxima abertura se o app cair. Contagem de uso: vários
/// gênios ao mesmo tempo religam a animação só no fim do último. Sem SPIF_UPDATEINIFILE (nada é
/// gravado no perfil; um logoff também devolve o original).
/// </summary>
public sealed class MinimizeAnimation
{
    private const uint SPI_GETANIMATION = 0x0048;
    private const uint SPI_SETANIMATION = 0x0049;
    private const uint SPIF_SENDCHANGE = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct ANIMATIONINFO
    {
        public uint cbSize;
        public int iMinAnimate;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfoW(uint action, uint param, ref ANIMATIONINFO info, uint winIni);

    private sealed record SavedState(int MinAnimate);

    private readonly string _statePath;
    private readonly bool _sendChange;
    private readonly object _gate = new();
    private Task _pending = Task.CompletedTask;
    private int _holds;

    /// <param name="sendChange">SPIF_SENDCHANGE (avisa as janelas com WM_SETTINGCHANGE).</param>
    public MinimizeAnimation(string statePath, bool sendChange = true)
    {
        _statePath = statePath;
        _sendChange = sendChange;
    }

    public static string DefaultStatePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacDock", "min-animation.json");

    /// <summary>Gênios em andamento segurando a animação desligada.</summary>
    public int Holds => _holds;

    public static int? Get()
    {
        var info = new ANIMATIONINFO { cbSize = (uint)Marshal.SizeOf<ANIMATIONINFO>() };
        return SystemParametersInfoW(SPI_GETANIMATION, info.cbSize, ref info, 0) ? info.iMinAnimate : null;
    }

    public bool Set(int value)
    {
        var info = new ANIMATIONINFO { cbSize = (uint)Marshal.SizeOf<ANIMATIONINFO>(), iMinAnimate = value };
        return SystemParametersInfoW(SPI_SETANIMATION, info.cbSize, ref info, _sendChange ? SPIF_SENDCHANGE : 0);
    }

    /// <summary>
    /// Desliga a animação do sistema (se o gênio estiver ligado e ela estiver ativa). Par de
    /// <see cref="Release"/>. A troca roda numa fila em segundo plano: com SPIF_SENDCHANGE o Windows avisa
    /// todas as janelas e isso leva dezenas de ms, que não podem travar o Dock. Use
    /// <see cref="WaitApplied"/> antes de minimizar.
    /// </summary>
    public void Hold(bool genieEnabled)
    {
        _holds++;
        if (_holds == 1) Enqueue(() => HoldCore(genieEnabled));
    }

    /// <summary>Fim de um gênio: no último, devolve o valor original (em segundo plano).</summary>
    public void Release()
    {
        if (_holds == 0) return;
        _holds--;
        if (_holds == 0) Enqueue(RestoreCore);
    }

    /// <summary>Espera a fila de trocas terminar (no máximo <paramref name="timeoutMs"/>). true se terminou.</summary>
    public bool WaitApplied(int timeoutMs)
    {
        Task pending;
        lock (_gate) pending = _pending;
        try
        {
            return pending.Wait(timeoutMs);
        }
        catch (AggregateException)
        {
            return true;
        }
    }

    /// <summary>Devolve o original agora, de forma síncrona (sair, desligar a opção, erro fatal), zerando a contagem.</summary>
    public void Restore()
    {
        _holds = 0;
        WaitApplied(2000);
        lock (_gate) RestoreCore();
    }

    /// <summary>Na abertura: se a execução anterior caiu no meio de um gênio, devolve o original.</summary>
    public void RecoverIfNeeded()
    {
        if (_holds > 0) return;
        WaitApplied(2000);
        lock (_gate)
        {
            var r = MinimizeAnimationPolicy.OnStartup(File.Exists(_statePath), ReadSaved(), Get());
            if (r.RestoreValue.HasValue) Set(r.RestoreValue.Value);
            if (r.DeleteStateFile) DeleteState();
        }
    }

    // Trocas em série: arquivo de estado e valor do sistema sempre mudam juntos, na ordem pedida.
    private void Enqueue(Action work)
    {
        lock (_gate)
        {
            _pending = _pending.ContinueWith(_ =>
            {
                lock (_gate)
                {
                    try
                    {
                        work();
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                    {
                    }
                }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    private void HoldCore(bool genieEnabled)
    {
        int? current = Get();
        if (!MinimizeAnimationPolicy.ShouldSuppress(genieEnabled, current)) return;
        try
        {
            // Só grava o original se ainda não houver (se houver, veio de uma execução que caiu).
            if (!File.Exists(_statePath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_statePath)!);
                File.WriteAllText(_statePath, JsonSerializer.Serialize(new SavedState(current!.Value)));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return; // sem onde guardar o original, não desliga
        }
        Set(0);
    }

    private void RestoreCore()
    {
        if (!File.Exists(_statePath)) return;
        int? restore = MinimizeAnimationPolicy.ValueToRestore(ReadSaved(), Get());
        if (restore.HasValue) Set(restore.Value);
        DeleteState();
    }

    private int? ReadSaved()
    {
        try
        {
            if (!File.Exists(_statePath)) return null;
            return MinimizeAnimationPolicy.Sanitize(JsonSerializer.Deserialize<SavedState>(File.ReadAllText(_statePath))?.MinAnimate);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void DeleteState()
    {
        try
        {
            if (File.Exists(_statePath)) File.Delete(_statePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
