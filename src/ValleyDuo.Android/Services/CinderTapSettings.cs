using System.Text.Json;
using System.Text.Json.Nodes;

namespace ValleyDuo.Services;

/// <summary>
/// CinderTap marks every tile a held item can go on, and only offers that as a line in its config file.
/// This is Valley Duo's switch for it. SMAPI reads the file as it starts, so it is written just before launch.
/// </summary>
public static class CinderTapSettings
{
    private const string Key = "ShowPlacementGrid";

    /// <summary>The player's choice, or off with a controller (the game already marks the tile in front of you) and on for touch.</summary>
    public static bool GridOn(LauncherConfig cfg) =>
        cfg.ShowPlacementGrid ?? !string.Equals(cfg.ControlStyle, "ControllerOnly", StringComparison.OrdinalIgnoreCase);

    public static void Apply() => Apply(Path.Combine(AppPaths.Mods, "CinderTap"), GridOn(ConfigManager.Current));

    internal static void Apply(string modFolder, bool on)
    {
        try
        {
            if (!Directory.Exists(modFolder)) return;
            var file = Path.Combine(modFolder, "config.json");
            var json = new JsonObject();
            if (File.Exists(file))
            {
                // A file we can't read is left for SMAPI to report, never replaced.
                var read = JsonNode.Parse(File.ReadAllText(file), new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                    new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                if (read is not JsonObject existing) return;
                json = existing;
                if (json[Key] is JsonValue v && v.TryGetValue(out bool now) && now == on) return;
            }
            json[Key] = on;
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, file, overwrite: true);
        }
        catch { }
    }
}
