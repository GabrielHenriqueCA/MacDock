using System.Windows;
using System.Windows.Threading;
using MacDock.Core.Settings;

namespace MacDock.App.Settings;

/// <summary>
/// --teste-config: abre a tela de Configurações sobre uma cópia em memória das settings por 8 s
/// (MACDOCK_CFG_SECONDS) e sai. Nada é aplicado ao Dock nem gravado.
/// MACDOCK_CFG_SECTION=dock|dock-fim|efeitos|sistema|sobre|confirmar escolhe a seção inicial.
/// MACDOCK_CFG_LIGHT=1 força o tema claro.
/// MACDOCK_CFG_SHOTS=pasta salva um PNG de cada seção (e da confirmação) nessa pasta.
/// </summary>
internal static class ConfigPreview
{
    private static readonly string[] Sections = { "dock", "dock-fim", "efeitos", "sistema", "sobre", "confirmar" };

    public static void Run(Application app)
    {
        // Load só lê o arquivo; a cópia nunca volta para o disco (host de prévia não tem store).
        var copy = new SettingsStore(SettingsStore.DefaultPath).Load();
        SettingsWindow.ForceLight = Environment.GetEnvironmentVariable("MACDOCK_CFG_LIGHT") == "1";
        var window = SettingsWindow.ShowSingle(SettingsHost.Preview(copy));

        string? section = Environment.GetEnvironmentVariable("MACDOCK_CFG_SECTION");
        if (!string.IsNullOrWhiteSpace(section)) Go(window, section.Trim().ToLowerInvariant());

        string? shots = Environment.GetEnvironmentVariable("MACDOCK_CFG_SHOTS");
        if (!string.IsNullOrWhiteSpace(shots))
        {
            Directory.CreateDirectory(shots);
            int i = 0;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
            t.Tick += (_, _) =>
            {
                if (i >= Sections.Length)
                {
                    t.Stop();
                    return;
                }
                string name = Sections[i++];
                Go(window, name);
                // Espera o layout e a renderização da seção antes de capturar.
                window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
                {
                    string path = Path.Combine(shots, $"config-{i}-{name}.png");
                    window.SaveSnapshot(path);
                    Log.Write("[teste-config] print: " + path);
                });
            };
            t.Start();
        }

        int secs = int.TryParse(Environment.GetEnvironmentVariable("MACDOCK_CFG_SECONDS"), out int s) && s > 0 ? s : 8;
        Log.Write($"[teste-config] janela aberta por {secs} s (cópia em memória, nada é salvo)");
        var close = new DispatcherTimer { Interval = TimeSpan.FromSeconds(secs) };
        close.Tick += (_, _) =>
        {
            close.Stop();
            window.Close();
            app.Shutdown();
        };
        close.Start();
    }

    private static void Go(SettingsWindow window, string name)
    {
        if (name == "confirmar")
        {
            window.ShowSection("sistema");
            window.AskRestore();
        }
        else if (name == "dock-fim")
        {
            window.ShowSection("dock");
            window.ScrollToEnd();
        }
        else window.ShowSection(name);
    }
}
