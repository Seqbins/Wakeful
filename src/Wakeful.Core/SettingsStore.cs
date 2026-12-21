using System.Text.Json;

namespace Wakeful.Core;

/// <summary>Reads and writes <see cref="AppSettings"/> as JSON, by default in <c>%APPDATA%\Wakeful\settings.json</c>.</summary>
public sealed class SettingsStore
{
    // Another program (backup, antivirus) may hold the file for a moment, often right at sign-in.
    private const int OpenAttempts = 5;
    private static readonly TimeSpan OpenRetryDelay = TimeSpan.FromMilliseconds(100);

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
    /// True when the last <see cref="Load"/> found the file but could not open it, e.g. because
    /// another program had it locked. The user's settings are still in it, so don't save over them
    /// without asking. Loading again, or saving, clears this.
    /// </summary>
    public bool CouldNotOpenFile { get; private set; }

    /// <summary>
    /// Loads the settings. A missing file gives the defaults. An unreadable file also gives the
    /// defaults: it is kept as <c>settings.json.bad</c> and <see cref="LastLoadError"/> says why.
    /// A file that can't be opened is tried a few times, then left alone; see
    /// <see cref="CouldNotOpenFile"/>.
    /// Out-of-range values are replaced by their defaults.
    /// </summary>
    public AppSettings Load()
    {
        LastLoadError = null;
        CouldNotOpenFile = false;
        if (!File.Exists(FilePath))
        {
            return new AppSettings();
        }

        try
        {
            var json = ReadFile();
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
            LastLoadError = $"{FilePath} could not be opened ({ex.Message}). Default settings are in use for now; the file was not changed.";
            CouldNotOpenFile = true;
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
        try
        {
            File.WriteAllText(tempPath, JsonSerializer.Serialize(normalized, JsonOptions));
            File.Move(tempPath, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // E.g. settings.json is read-only: don't leave the temporary file behind.
            TryDelete(tempPath);
            throw;
        }

        CouldNotOpenFile = false;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Harmless: the next save replaces it.
        }
    }

    private string ReadFile()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllText(FilePath);
            }
            catch (IOException) when (attempt < OpenAttempts)
            {
                Thread.Sleep(OpenRetryDelay);
            }
        }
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
