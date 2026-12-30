using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ValleyDuo.Services;

public sealed class VirtualControlPosition
{
    public float NormalizedX { get; set; }
    public float NormalizedY { get; set; }
    public float Scale { get; set; } = 1.0f;
}

public sealed class LauncherConfig
{
    // Setup & versions
    public bool SetupCompleted { get; set; } = false;
    public string InstalledSmapiVersion { get; set; } = "4.5.2.5";
    public string InstalledPackVersion { get; set; } = "pack-v11";
    public string InstalledValleyDuoModVersion { get; set; } = "1.4.3";

    // Theme & UI
    public string ActiveThemeId { get; set; } = "oled_ink";
    public bool CheckAppUpdatesOnLaunch { get; set; } = true;
    public bool IncludePrereleaseUpdates { get; set; } = false;
    public string? SkippedUpdateVersion { get; set; } = null;
    public bool EnableLauncherSecondScreen { get; set; } = true;
    public bool ReduceAnimations { get; set; } = false;
    public bool KeepAppRunning { get; set; } = false;

    // SteamGridDB Screen Scraper
    public int SteamGridDbGameId { get; set; } = 0;

    // Controls & Input
    public bool ControlStyleChosen { get; set; } = false;
    public string ControlStyle { get; set; } = "ControllerOnly"; // ControllerOnly, TapToMove, VirtualJoypad, Hybrid
    public bool ShowVirtualJoypad { get; set; } = false;
    public bool AutoHideJoypadWithController { get; set; } = true;
    public float JoystickSensitivity { get; set; } = 1.0f;
    public float JoypadOpacity { get; set; } = 0.68f;
    public bool EnableHoldToSplit { get; set; } = true;
    public bool EnablePinchZoom { get; set; } = true;
    public bool BackButtonClosesMenu { get; set; } = true;
    public bool HapticFeedback { get; set; } = true;
    public float HapticStrength { get; set; } = 1.0f;
    public bool? ShowPlacementGrid { get; set; } = null; // null: off with a controller, on for touch
    public bool EnableFullscreenCutout { get; set; } = true;

    public VirtualControlPosition JoystickPos { get; set; } = new() { NormalizedX = 0.12f, NormalizedY = 0.76f, Scale = 1.0f };
    public VirtualControlPosition ButtonAPos { get; set; } = new() { NormalizedX = 0.89f, NormalizedY = 0.78f, Scale = 1.0f };
    public VirtualControlPosition ButtonBPos { get; set; } = new() { NormalizedX = 0.79f, NormalizedY = 0.84f, Scale = 1.0f };
    public VirtualControlPosition ButtonXPos { get; set; } = new() { NormalizedX = 0.80f, NormalizedY = 0.65f, Scale = 0.9f };
    public VirtualControlPosition ButtonYPos { get; set; } = new() { NormalizedX = 0.90f, NormalizedY = 0.60f, Scale = 0.9f };

    // Performance & SMAPI options
    public bool LaunchWithSmapi { get; set; } = true;
    public bool UseRawFileCache { get; set; } = true;
    public bool EnableEventProfiling { get; set; } = false;
    public int EventProfilingThresholdMs { get; set; } = 4;
    public bool PerformanceLogging { get; set; } = false;

    // Steam download preferences
    public string SteamAccountName { get; set; } = "";

    // Versions up to 0.19 kept these here in plain text. They are only read so ConfigManager can move them
    // to SteamSessionStore, and are left out of the file once null. Don't use them for anything else.
    [JsonPropertyName("SteamRefreshToken")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacySteamRefreshToken { get; set; }

    [JsonPropertyName("SteamGuardData")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacySteamGuardData { get; set; }

    // Versions up to 0.22 kept these here in plain text. ConfigManager moves them to ApiKeyStore in the same way.
    [JsonPropertyName("NexusApiKey")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyNexusApiKey { get; set; }

    [JsonPropertyName("SteamGridDbApiKey")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacySteamGridDbApiKey { get; set; }
}

/// <summary>
/// Mirrors Mods/ValleyDuo/config.json so the user can configure the bundled
/// Valley Duo dual-screen companion mod right from the launcher UI.
/// </summary>
public sealed class ValleyDuoModConfig
{
    public List<string> TabOrder { get; set; } = new();
    public List<string> HiddenTabs { get; set; } = new();
    public string LastTab { get; set; } = "Home";
    public string Bumpers { get; set; } = "Pages";
    public string Colours { get; set; } = "Auto";
    public bool ProtectScreen { get; set; } = true;
    public bool SwipePages { get; set; } = true;
    public bool MoveToolbar { get; set; } = true;
    public bool MoveClock { get; set; } = true;
    public bool MoveBars { get; set; } = true;
    public bool MoveBuffs { get; set; } = true;
    public bool MoveModToolbars { get; set; } = true;
    public bool TitleOnSecondScreen { get; set; } = true;
    public bool HalfResolution { get; set; } = false;
    public bool IgnoreOtherDualScreenMods { get; set; } = false;
    public bool Diagnostics { get; set; } = false;
}

public static class ConfigManager
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private static LauncherConfig? _cached;

    /// <summary>When the settings file was last read or written by this process.</summary>
    private static DateTime _fileStamp;

    public static LauncherConfig Current => _cached ??= Load();

    /// <summary>
    /// The game runs in its own process and saves settings too (moved touch buttons, control style). Without reading
    /// them back, the launcher's next save would undo them. Returns true if the settings were read again.
    /// </summary>
    public static bool ReloadIfChangedByGame()
    {
        try
        {
            if (_cached == null || !File.Exists(AppPaths.LauncherConfigFile)
                || File.GetLastWriteTimeUtc(AppPaths.LauncherConfigFile) == _fileStamp)
                return false;
            Load();
            return true;
        }
        catch { return false; }
    }

    public static LauncherConfig Load()
    {
        try
        {
            AppPaths.EnsureDirectories();
            if (File.Exists(AppPaths.LauncherConfigFile))
            {
                _fileStamp = File.GetLastWriteTimeUtc(AppPaths.LauncherConfigFile);
                var json = File.ReadAllText(AppPaths.LauncherConfigFile);
                var cfg = JsonSerializer.Deserialize<LauncherConfig>(json, JsonOpts);
                if (cfg != null)
                {
                    _cached = cfg;
                    MoveSteamSessionToPrivateStorage(cfg);
                    MoveApiKeysToPrivateStorage(cfg);
                    return cfg;
                }
            }
        }
        catch
        {
            // The next save writes default settings over the file, so keep what couldn't be read.
            try { File.Copy(AppPaths.LauncherConfigFile, AppPaths.LauncherConfigFile + ".unreadable", overwrite: true); } catch { }
        }

        _cached = new LauncherConfig();
        return _cached;
    }

    /// <summary>
    /// Moves a plain-text sign-in from config.json into <see cref="SteamSessionStore"/>. The plain copy is
    /// removed only once the encrypted one is safely saved; otherwise it stays and the next launch tries again.
    /// </summary>
    private static void MoveSteamSessionToPrivateStorage(LauncherConfig cfg)
    {
        bool hadPlainText = !string.IsNullOrEmpty(cfg.LegacySteamRefreshToken) || !string.IsNullOrEmpty(cfg.LegacySteamGuardData);
        bool isSignIn = !string.IsNullOrWhiteSpace(cfg.SteamAccountName) && !string.IsNullOrWhiteSpace(cfg.LegacySteamRefreshToken);

        // An encrypted sign-in that already exists is newer than anything left in config.json.
        if (isSignIn && SteamSessionStore.Current == null)
        {
            bool saved = SteamSessionStore.Save(new SteamSession
            {
                AccountName = cfg.SteamAccountName,
                RefreshToken = cfg.LegacySteamRefreshToken!,
                GuardData = cfg.LegacySteamGuardData ?? ""
            });
            if (!saved) return;
        }

        cfg.LegacySteamRefreshToken = null;
        cfg.LegacySteamGuardData = null;
        if (hadPlainText) Save(cfg);
    }

    /// <summary>Does the same for the Nexus Mods and SteamGridDB keys.</summary>
    private static void MoveApiKeysToPrivateStorage(LauncherConfig cfg)
    {
        if (cfg.LegacyNexusApiKey == null && cfg.LegacySteamGridDbApiKey == null) return;
        static string? ToMove(string? plain, Func<string> saved) => string.IsNullOrWhiteSpace(plain) || saved().Length > 0 ? null : plain;
        var nexus = ToMove(cfg.LegacyNexusApiKey, () => ApiKeyStore.Nexus);
        var steamGridDb = ToMove(cfg.LegacySteamGridDbApiKey, () => ApiKeyStore.SteamGridDb);
        if ((nexus != null || steamGridDb != null) && !ApiKeyStore.Save(nexus, steamGridDb)) return;

        cfg.LegacyNexusApiKey = null;
        cfg.LegacySteamGridDbApiKey = null;
        Save(cfg);
    }

    public static void Save(LauncherConfig? config = null)
    {
        try
        {
            AppPaths.EnsureDirectories();
            var toSave = config ?? Current;
            _cached = toSave;
            // The launcher and the game are separate processes, and both save here.
            var tmp = $"{AppPaths.LauncherConfigFile}.{Environment.ProcessId}.tmp";
            using (var fs = File.Create(tmp))
            {
                JsonSerializer.Serialize(fs, toSave, JsonOpts);
                // Without this, a flat battery right after the rename can leave an empty settings file.
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmp, AppPaths.LauncherConfigFile, overwrite: true);
            _fileStamp = File.GetLastWriteTimeUtc(AppPaths.LauncherConfigFile);
        }
        catch { }
    }

    public static ValleyDuoModConfig LoadModConfig()
    {
        try
        {
            var path = ResolveModConfigPath();
            if (path != null && File.Exists(path))
            {
                var cfg = JsonSerializer.Deserialize<ValleyDuoModConfig>(File.ReadAllText(path), JsonOpts);
                if (cfg != null)
                {
                    cfg.TabOrder ??= new();
                    cfg.HiddenTabs ??= new();
                    return cfg;
                }
            }
        }
        catch { }
        return new ValleyDuoModConfig();
    }

    public static void SaveModConfig(ValleyDuoModConfig cfg)
    {
        try
        {
            var path = ResolveModConfigPath() ?? AppPaths.BundledModConfig;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(cfg, JsonOpts));
            File.Move(tmp, path, overwrite: true);
        }
        catch { }
    }

    private static string? ResolveModConfigPath()
    {
        if (Directory.Exists(AppPaths.BundledModDir))
            return AppPaths.BundledModConfig;
        var disabled = Path.Combine(AppPaths.Mods, ".ValleyDuo");
        if (Directory.Exists(disabled))
            return Path.Combine(disabled, "config.json");
        return null;
    }
}
