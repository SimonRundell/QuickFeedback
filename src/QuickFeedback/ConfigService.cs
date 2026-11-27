using System.Text.Json;
using QuickFeedback.Models;

namespace QuickFeedback;

/// <summary>
/// Locates, loads and saves the per-user JSON config file. Contains no UI code.
/// See DESIGN.md section 8 for the storage rules this implements.
/// </summary>
public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>Raised with a human-readable message when something notable happens during load (corrupt file, fallback used, etc.), so the caller can show a tray balloon.</summary>
    public event Action<string>? Notice;

    /// <summary>Full path to the config file currently in use. Set after <see cref="Load"/> runs.</summary>
    public string ConfigPath { get; private set; } = string.Empty;

    /// <summary>
    /// Works out where the config file should live: the exe's own folder if writable, otherwise
    /// <c>%APPDATA%\QuickFeedback\</c>. If a file already exists in the fallback location but the
    /// exe folder is now writable, the exe folder is still preferred (DESIGN.md 8.1).
    /// </summary>
    public static string ResolveConfigFolder()
    {
        string exeFolder = GetExeFolder();
        if (IsFolderWritable(exeFolder))
        {
            return exeFolder;
        }

        string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QuickFeedback");
        Directory.CreateDirectory(appData);
        return appData;
    }

    /// <summary>
    /// For single-file published apps, <c>AppContext.BaseDirectory</c> can point at a temp
    /// extraction folder, so <c>Environment.ProcessPath</c>'s directory is used instead, per
    /// DESIGN.md section 8.1.
    /// </summary>
    private static string GetExeFolder()
    {
        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(processPath))
        {
            string? dir = Path.GetDirectoryName(processPath);
            if (!string.IsNullOrEmpty(dir))
            {
                return dir;
            }
        }

        return AppContext.BaseDirectory;
    }

    private static bool IsFolderWritable(string folder)
    {
        try
        {
            string probe = Path.Combine(folder, $".qf_write_test_{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string FileName => $"QuickFeedback.{Environment.UserName}.local.json";

    /// <summary>
    /// Loads the config, creating it from defaults if missing and recovering from a corrupt file
    /// by renaming it aside and starting fresh (DESIGN.md section 8.3).
    /// </summary>
    public AppConfig Load()
    {
        string folder = ResolveConfigFolder();
        ConfigPath = Path.Combine(folder, FileName);

        if (!File.Exists(ConfigPath))
        {
            AppConfig fresh = AppConfig.CreateDefault();
            Save(fresh);
            return fresh;
        }

        try
        {
            string json = File.ReadAllText(ConfigPath);
            AppConfig? config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
            if (config is null)
            {
                throw new InvalidDataException("Config deserialised to null.");
            }

            NormaliseTemplates(config);
            return config;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException)
        {
            string corruptPath = Path.Combine(folder, $"{FileName}.corrupt.{DateTime.Now:yyyyMMddHHmmss}");
            try
            {
                File.Move(ConfigPath, corruptPath, overwrite: true);
            }
            catch
            {
                // Best effort. If we can't even move it aside, fall through to defaults in memory.
            }

            Notice?.Invoke("Your QuickFeedback settings file was unreadable and has been reset to defaults. The old file was kept alongside it.");
            AppConfig fresh = AppConfig.CreateDefault();
            Save(fresh);
            return fresh;
        }
    }

    /// <summary>Ensures there are always exactly ten templates in slots 1-10, filling any gaps with empty slots.</summary>
    private static void NormaliseTemplates(AppConfig config)
    {
        var bySlot = new Dictionary<int, Template>();
        foreach (Template t in config.Templates)
        {
            if (t.Slot is >= 1 and <= 10)
            {
                bySlot[t.Slot] = t;
            }
        }

        var normalised = new List<Template>(10);
        for (int slot = 1; slot <= 10; slot++)
        {
            normalised.Add(bySlot.TryGetValue(slot, out Template? t)
                ? t
                : new Template { Slot = slot, Title = string.Empty, Text = string.Empty });
        }

        config.Templates = normalised;
    }

    /// <summary>
    /// Saves the config atomically: writes to a temp file, keeps one `.bak` of the previous
    /// version, then replaces the live file (DESIGN.md section 8.2).
    /// </summary>
    public void Save(AppConfig config)
    {
        if (string.IsNullOrEmpty(ConfigPath))
        {
            string folder = ResolveConfigFolder();
            ConfigPath = Path.Combine(folder, FileName);
        }

        string tempPath = $"{ConfigPath}.tmp";
        string backupPath = $"{ConfigPath}.bak";

        string json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(tempPath, json);

        if (File.Exists(ConfigPath))
        {
            File.Replace(tempPath, ConfigPath, backupPath);
        }
        else
        {
            File.Move(tempPath, ConfigPath);
        }
    }
}
