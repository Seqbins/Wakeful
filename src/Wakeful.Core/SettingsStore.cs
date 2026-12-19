using System.Text.Json;

namespace Wakeful.Core;

/// <summary>Reads and writes <see cref="AppSettings"/> as JSON, by default in <c>%APPDATA%\Wakeful\settings.json</c>.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public SettingsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = Path.GetFullPath(filePath);
    }

    /// <summary>The default location, <c>%APPDATA%\Wakeful\settings.json</c>.</summary>
    public static string DefaultFilePath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Wakeful",
            "settings.json");

    public string FilePath { get; }

    /// <summary>Set by <see cref="Load"/> when the file existed but could not be read; null otherwise.</summary>
    public string? LastLoadError { get; private set; }

    /// <summary>
    /// Loads the settings. A missing file gives the defaults. An unreadable file also gives the
    /// defaults: it is kept as <c>settings.json.bad</c> and <see cref="LastLoadError"/> says why.
    /// Out-of-range values are replaced by their defaults.
    /// </summary>
    public AppSettings Load()
    {
        LastLoadError = null;
        if (!File.Exists(FilePath))
        {
            return new AppSettings();
        }

        try
        {
            var json = File.ReadAllText(FilePath);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions)
                ?? throw new JsonException("The file is empty or contains null.");
            return SettingsValidator.Normalize(loaded);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            LastLoadError = $"{FilePath} could not be read ({ex.Message}). Default settings are in use.";
            TryKeepBadCopy();
            return new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastLoadError = $"{FilePath} could not be opened ({ex.Message}). Default settings are in use.";
            return new AppSettings();
        }
    }

    /// <summary>
    /// Validates and saves the settings, creating the folder if needed. The file is written to a
    /// temporary file first and then moved into place, so a crash never leaves half a file.
    /// </summary>
    /// <exception cref="ArgumentException">The settings are not valid.</exception>
    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var errors = SettingsValidator.Validate(settings);
        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", errors), nameof(settings));
        }

        var normalized = SettingsValidator.Normalize(settings);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);

        var tempPath = FilePath + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(normalized, JsonOptions));
        File.Move(tempPath, FilePath, overwrite: true);
    }

    private void TryKeepBadCopy()
    {
        try
        {
            File.Copy(FilePath, FilePath + ".bad", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort only: losing the backup must not stop the app from starting.
        }
    }
}
