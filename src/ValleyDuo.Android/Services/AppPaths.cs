using System;
using System.IO;
using Android.OS;

namespace ValleyDuo.Services;

/// <summary>
/// Central directory layout for Valley Duo on Android external storage.
/// Root directory: /storage/emulated/0/ValleyDuo/
/// Keeps complete isolation from Cinderbox (/storage/emulated/0/StardewValley/) while
/// offering one-tap import/migration if Cinderbox files are present.
/// </summary>
public static class AppPaths
{
    public const string RootFolderName = "ValleyDuo";
    public const string PackageId = "com.cordless.valleyduo";
    public const string FileProviderAuthority = "com.cordless.valleyduo.fileprovider";

    /// <summary>Points every path at another folder. Only the tests set this.</summary>
    internal static string? ExternalStorageRootOverride { get; set; }

    public static string ExternalStorageRoot
    {
        get
        {
            if (ExternalStorageRootOverride != null)
                return ExternalStorageRootOverride;
            try
            {
                var dir = Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath;
                if (!string.IsNullOrWhiteSpace(dir))
                    return dir;
            }
            catch { }
            return "/storage/emulated/0";
        }
    }

    /// <summary>/storage/emulated/0/ValleyDuo</summary>
    public static string Root => Path.Combine(ExternalStorageRoot, RootFolderName);

    /// <summary>/storage/emulated/0/ValleyDuo/desktop</summary>
    public static string DesktopRoot => Path.Combine(Root, "desktop");

    /// <summary>/storage/emulated/0/ValleyDuo/desktop/GameFiles</summary>
    public static string GameFiles => Path.Combine(DesktopRoot, "GameFiles");

    /// <summary>/storage/emulated/0/ValleyDuo/desktop/GameFiles/Content</summary>
    public static string GameContent => Path.Combine(GameFiles, "Content");

    /// <summary>/storage/emulated/0/ValleyDuo/desktop/Mods</summary>
    public static string Mods => Path.Combine(DesktopRoot, "Mods");

    /// <summary>/storage/emulated/0/ValleyDuo/valleyduo-internal/no-mods, the empty mods folder for "Play without mods".</summary>
    public static string NoMods => Path.Combine(Internal, "no-mods");

    /// <summary>/storage/emulated/0/ValleyDuo/desktop/Saves</summary>
    public static string Saves => Path.Combine(DesktopRoot, "Saves");

    /// <summary>/storage/emulated/0/ValleyDuo/smapi-internal</summary>
    public static string SmapiInternal => Path.Combine(Root, "smapi-internal");

    /// <summary>/storage/emulated/0/ValleyDuo/smapi-internal/patch-deps</summary>
    public static string PatchDeps => Path.Combine(SmapiInternal, "patch-deps");

    /// <summary>/storage/emulated/0/ValleyDuo/valleyduo-internal</summary>
    public static string Internal => Path.Combine(Root, "valleyduo-internal");

    /// <summary>/storage/emulated/0/ValleyDuo/valleyduo-internal/logs</summary>
    public static string Logs => Path.Combine(Internal, "logs");

    /// <summary>/storage/emulated/0/ValleyDuo/valleyduo-internal/stubs</summary>
    public static string Stubs => Path.Combine(Internal, "stubs");

    /// <summary>/storage/emulated/0/ValleyDuo/valleyduo-internal/themes</summary>
    public static string Themes => Path.Combine(Internal, "themes");

    /// <summary>/storage/emulated/0/ValleyDuo/valleyduo-internal/backups</summary>
    public static string Backups => Path.Combine(Internal, "backups");

    /// <summary>Mod folders and files that an install or a switch replaced: /storage/emulated/0/ValleyDuo/valleyduo-internal/backups/replaced-mods</summary>
    public static string ReplacedMods => Path.Combine(Backups, "replaced-mods");

    /// <summary>/storage/emulated/0/ValleyDuo/valleyduo-internal/updates</summary>
    public static string Updates => Path.Combine(Internal, "updates");

    /// <summary>/storage/emulated/0/ValleyDuo/valleyduo-internal/steam</summary>
    public static string SteamState => Path.Combine(Internal, "steam");

    /// <summary>/storage/emulated/0/ValleyDuo/valleyduo-internal/artwork</summary>
    public static string Artwork => Path.Combine(Internal, "artwork");
    public static string HeroBackgroundFile => Path.Combine(Artwork, "hero_background.png");
    public static string MarqueeLogoFile => Path.Combine(Artwork, "marquee_logo.png");

    /// <summary>/storage/emulated/0/ValleyDuo/valleyduo-internal/config.json</summary>
    public static string LauncherConfigFile => Path.Combine(Internal, "config.json");

    /// <summary>Encrypted Steam sign-in, in app-private storage that other apps can't read and backups skip.</summary>
    public static string SteamSessionFile =>
        Path.Combine(Android.App.Application.Context.NoBackupFilesDir!.AbsolutePath, "steam-session.bin");

    /// <summary>Encrypted Nexus Mods and SteamGridDB keys, in the same private place.</summary>
    public static string ApiKeysFile =>
        Path.Combine(Android.App.Application.Context.NoBackupFilesDir!.AbsolutePath, "api-keys.bin");

    /// <summary>SMAPI latest log file.</summary>
    public static string SmapiLatestLog => Path.Combine(Logs, "SMAPI-latest.txt");

    /// <summary>Bundled Valley Duo companion mod folder.</summary>
    public static string BundledModDir => Path.Combine(Mods, "ValleyDuo");

    /// <summary>Bundled Valley Duo companion mod config.json.</summary>
    public static string BundledModConfig => Path.Combine(BundledModDir, "config.json");

    /// <summary>Optional Cinderbox path for one-tap migration/import.</summary>
    public static string CinderboxDesktopRoot => Path.Combine(ExternalStorageRoot, "StardewValley", "desktop");
    public static string CinderboxGameFiles => Path.Combine(CinderboxDesktopRoot, "GameFiles");
    public static string CinderboxSaves => Path.Combine(CinderboxDesktopRoot, "Saves");
    public static string CinderboxMods => Path.Combine(CinderboxDesktopRoot, "Mods");

    public static bool HasCinderboxGameFiles =>
        File.Exists(Path.Combine(CinderboxGameFiles, "Stardew Valley.dll")) &&
        Directory.Exists(Path.Combine(CinderboxGameFiles, "Content"));

    public static bool HasCinderboxSaves =>
        Directory.Exists(CinderboxSaves) && Directory.GetDirectories(CinderboxSaves).Length > 0;

    public static bool HasCinderboxMods =>
        Directory.Exists(CinderboxMods) && Directory.GetDirectories(CinderboxMods).Length > 0;

    public static bool HasAnyCinderboxData =>
        HasCinderboxGameFiles || HasCinderboxSaves || HasCinderboxMods;

    /// <summary>
    /// There while game files are being replaced, so a download or import that was cut short isn't taken for a complete game.
    /// It is inside GameFiles, so replacing that folder by hand clears it.
    /// </summary>
    public static string GameFilesUnfinished => Path.Combine(GameFiles, "valleyduo-unfinished.txt");

    /// <summary>There while a set of files is being installed. If it is still there at the next start, the set is installed again.</summary>
    public static string UnfinishedInstall(string what) => Path.Combine(Internal, $"unfinished-{what}.txt");

    public static bool HasValidGameFiles =>
        !File.Exists(GameFilesUnfinished) &&
        File.Exists(Path.Combine(GameFiles, "Stardew Valley.dll")) &&
        File.Exists(Path.Combine(GameFiles, "StardewValley.GameData.dll")) &&
        File.Exists(Path.Combine(GameFiles, "xTile.dll")) &&
        Directory.Exists(GameContent);

    public static bool HasValidSmapi =>
        File.Exists(Path.Combine(SmapiInternal, "StardewModdingAPI.dll")) &&
        File.Exists(Path.Combine(SmapiInternal, "0Harmony.dll")) &&
        File.Exists(Path.Combine(SmapiInternal, "MonoMod.Core.dll")) &&
        File.Exists(Path.Combine(SmapiInternal, "config.json"));

    public static bool HasBundledValleyDuoMod =>
        File.Exists(Path.Combine(BundledModDir, "ValleyDuo.dll")) ||
        File.Exists(Path.Combine(Mods, ".ValleyDuo", "ValleyDuo.dll"));

    public static bool HasEssentialPack =>
        Directory.Exists(Path.Combine(Mods, "CinderTap")) ||
        Directory.Exists(Path.Combine(Mods, ".CinderTap")) ||
        Directory.Exists(Path.Combine(Mods, "Cinderbox Essentials"));

    public static void EnsureDirectories()
    {
        foreach (var dir in new[]
        {
            Root, DesktopRoot, GameFiles, Mods, Saves,
            SmapiInternal, PatchDeps, Internal, Logs,
            Stubs, Themes, Backups, Updates, SteamState, Artwork
        })
        {
            try { Directory.CreateDirectory(dir); } catch { }
        }
    }
}
