using System.Text.Json;
using System.Text.Json.Nodes;
using TimeSheetHelper.Core;

namespace TimeSheetHelper.App.Services;

/// <summary>
/// Settings saved from the UI: a JSON file in the data folder, loaded as the last configuration source so it overrides
/// appsettings*.json. Each save replaces only the keys it writes, then reloads the configuration so that
/// <c>IOptionsMonitor</c> sees the new values at once (without waiting for the file watcher).
/// </summary>
public sealed class UserSettingsFile(IConfiguration configuration, ILogger<UserSettingsFile> logger, string? path = null)
{
    public const string FileName = "settings.json";

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private readonly SemaphoreSlim _gate = new(1, 1);

    public static string DefaultPath => Path.Combine(DataPaths.Root, FileName);

    public string FilePath { get; } = path ?? DefaultPath;

    /// <summary>Adds the file as a configuration source (optional, reloaded when it changes on disk).</summary>
    public static void AddTo(IConfigurationBuilder configuration, string? path = null) =>
        configuration.AddJsonFile(path ?? DefaultPath, optional: true, reloadOnChange: true);

    /// <summary>Writes <paramref name="values"/> into <paramref name="section"/>, keeping every other key of the file.</summary>
    public async Task SaveSectionAsync(string section, JsonObject values, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            JsonObject? root = null;
            if (File.Exists(FilePath))
            {
                try
                {
                    root = JsonNode.Parse(await File.ReadAllTextAsync(FilePath, cancellationToken)) as JsonObject;
                }
                catch (JsonException ex)
                {
                    // Unreadable file (edited by hand?): it is replaced by a valid one.
                    logger.LogWarning(ex, "Settings file {Path} is not valid JSON and is replaced", FilePath);
                }
            }

            var json = Merge(root, section, values).ToJsonString(WriteOptions);

            // Written next to the target then moved: a crash never leaves a half-written file behind.
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temp = FilePath + ".tmp";
            await File.WriteAllTextAsync(temp, json, cancellationToken);
            File.Move(temp, FilePath, overwrite: true);
        }
        finally
        {
            _gate.Release();
        }

        (configuration as IConfigurationRoot)?.Reload();
    }

    /// <summary>
    /// <paramref name="root"/> (or a new object) where the keys of <paramref name="values"/> replace those of
    /// <paramref name="section"/> (case-insensitive, like the configuration); other keys and sections are kept.
    /// </summary>
    public static JsonObject Merge(JsonObject? root, string section, JsonObject values)
    {
        root ??= [];
        var existingKey = root.Select(p => p.Key).FirstOrDefault(k => string.Equals(k, section, StringComparison.OrdinalIgnoreCase));
        if (existingKey is null || root[existingKey] is not JsonObject target)
        {
            if (existingKey is not null)
                root.Remove(existingKey);
            target = [];
            root[section] = target;
        }

        foreach (var (key, value) in values.ToList())
        {
            foreach (var same in target.Select(p => p.Key).Where(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)).ToList())
                target.Remove(same);
            target[key] = value?.DeepClone();
        }

        return root;
    }
}
