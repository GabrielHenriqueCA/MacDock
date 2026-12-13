using System.Text.Json;

namespace MacDock.Core.Settings;

/// <summary>Lê e grava <see cref="DockSettings"/> em JSON (gravação atômica via arquivo temporário).</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public SettingsStore(string path)
    {
        FilePath = path;
    }

    public string FilePath { get; }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MacDock", "settings.json");

    /// <summary>Carrega as configurações; devolve padrões se o arquivo não existir ou estiver corrompido.</summary>
    public DockSettings Load()
    {
        DockSettings? settings = null;
        try
        {
            if (File.Exists(FilePath))
            {
                string json = File.ReadAllText(FilePath);
                settings = JsonSerializer.Deserialize<DockSettings>(json, Options);
            }
        }
        catch (JsonException)
        {
            settings = null;
        }
        catch (IOException)
        {
            settings = null;
        }

        settings ??= new DockSettings();
        settings.Normalize();
        return settings;
    }

    public void Save(DockSettings settings)
    {
        string? dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
        File.Move(tmp, FilePath, overwrite: true);
    }
}
