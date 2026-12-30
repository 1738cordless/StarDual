using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Android.Content;
using Android.Content.Res;

namespace ValleyDuo.Services;

public sealed class SetupStatus
{
    public bool HasGameFiles { get; set; }
    public bool HasSmapi { get; set; }
    public bool HasEssentialPack { get; set; }
    public bool HasValleyDuoMod { get; set; }
    public bool HasCinderboxData { get; set; }
    public bool IsReadyToPlay => HasGameFiles && HasSmapi;
}

/// <summary>
/// Handles extraction and maintenance of SMAPI, Cecil patch-deps, desktop stubs,
/// the Essential Controls Pack (CinderTap, LetMeRemap, UIInfoSuite2Redux, SoManyMods, Cinderbox Essentials),
/// and our bundled Valley Duo dual-screen companion mod, plus one-tap import from Cinderbox.
/// </summary>
public static class SetupService
{
    public const string BundledValleyDuoModVersion = "1.4.10";

    /// <summary>The version of Assets/smapi-internal.zip.</summary>
    public const string BundledSmapiVersion = "4.5.2.5";

    /// <summary>Holds the app version that last unpacked SMAPI's helper files. Written last, so it is also missing after an
    /// unpacking that was cut short.</summary>
    private static string RuntimeStamp => Path.Combine(AppPaths.SmapiInternal, "valleyduo-runtime.txt");

    /// <summary>Whether the unpacked helper files came from this version of the app. They are outside the app, so they
    /// survive both updates and uninstalling, and old ones make mods fail to load. APK 0.10 had only 2 of the 28.</summary>
    public static bool IsRuntimeCurrent(Context context)
    {
        try { return File.ReadAllText(RuntimeStamp).Trim() == AppUpdaterService.GetInstalledAppVersion(context); }
        catch { return false; }
    }

    /// <summary>The version of SMAPI on disk, which the player may have updated separately, or null if it can't be read.</summary>
    private static string? GetSmapiVersionOnDisk()
    {
        try { return System.Reflection.AssemblyName.GetAssemblyName(Path.Combine(AppPaths.SmapiInternal, "StardewModdingAPI.dll")).Version?.ToString(); }
        catch { return null; }
    }

    /// <summary>Reads the actual installed Version from /Mods/ValleyDuo/manifest.json on disk.</summary>
    public static string? GetInstalledBundledModVersionOnDisk()
    {
        try
        {
            // Also when it is switched off, or every start of the app would install it again and switch it back on.
            var manifest = Path.Combine(ModFolderPath.Resolve(AppPaths.Mods, "ValleyDuo"), "manifest.json");
            if (!File.Exists(manifest)) return null;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifest));
            if (doc.RootElement.TryGetProperty("Version", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String)
                return v.GetString();
        }
        catch { }
        return null;
    }

    public static bool IsBundledModUpToDateOnDisk()
    {
        var diskVer = GetInstalledBundledModVersionOnDisk();
        return string.Equals(diskVer, BundledValleyDuoModVersion, StringComparison.OrdinalIgnoreCase);
    }

    public static SetupStatus Inspect()
    {
        AppPaths.EnsureDirectories();
        return new SetupStatus
        {
            HasGameFiles = AppPaths.HasValidGameFiles,
            HasSmapi = AppPaths.HasValidSmapi,
            HasEssentialPack = AppPaths.HasEssentialPack,
            HasValleyDuoMod = AppPaths.HasBundledValleyDuoMod,
            HasCinderboxData = AppPaths.HasCinderboxGameFiles
        };
    }

    public static async Task EnsureCoreRuntimeExtractedAsync(
        Context context,
        IProgress<string>? progress = null,
        bool forceReinstall = false,
        CancellationToken ct = default)
    {
        await RunExtractionAsync(() => ExtractCoreRuntime(context, progress, forceReinstall, ct));
    }

    /// <summary>Unpacks away from the screen's thread, and keeps the game from starting meanwhile.</summary>
    private static Task RunExtractionAsync(Action extract) => Task.Run(() =>
    {
        Interlocked.Increment(ref _extracting);
        try { extract(); }
        finally { Interlocked.Decrement(ref _extracting); }
    });

    private static int _extracting;

    /// <summary>Whether SMAPI's files are being unpacked, when starting the game would read half-written ones.</summary>
    public static bool IsExtracting => Volatile.Read(ref _extracting) > 0;

    private static void ExtractCoreRuntime(Context context, IProgress<string>? progress, bool forceReinstall, CancellationToken ct)
    {
        AppPaths.EnsureDirectories();
        var assets = context.Assets!;
        bool runtimeCurrent = IsRuntimeCurrent(context);
        ModManagerService.CleanUpInterruptedInstalls();

        // 1. Extract desktop stubs (Steamworks.NET, GalaxyCSharp, TextCopy)
        progress?.Report("Preparing desktop compatibility stubs...");
        ExtractAssetDirectory(assets, "stubs", AppPaths.Stubs, overwrite: true);

        // 2. Extract Mono.Cecil BCL patch-deps for SMAPI mod rewriting
        if (forceReinstall || !runtimeCurrent || !File.Exists(Path.Combine(AppPaths.PatchDeps, "System.Private.CoreLib.dll")))
        {
            progress?.Report("Extracting SMAPI mod rewriter facades...");
            ExtractAssetDirectory(assets, "smapi-internal/patch-deps", AppPaths.PatchDeps, overwrite: true);
        }

        // 3. Extract SMAPI's internal runtime + ConsoleCommands & SaveBackup. After an app update, replace an older or
        // damaged SMAPI, but never one that the player has updated past the bundled version.
        bool hadSmapi = AppPaths.HasValidSmapi;
        var smapiOnDisk = GetSmapiVersionOnDisk();
        bool smapiOutdated = !runtimeCurrent && (smapiOnDisk == null || AppUpdaterService.CompareVersions(smapiOnDisk, BundledSmapiVersion) <= 0);
        if (forceReinstall || !hadSmapi || smapiOutdated || IsUnfinished(Smapi))
        {
            progress?.Report($"Installing SMAPI {BundledSmapiVersion} runtime...");
            // A mod the player removed or switched off stays that way, unless this is a fresh install.
            ExtractAssetZipToSmapi(assets, "smapi-internal.zip", onlyExistingMods: hadSmapi && !forceReinstall, ct);
            ConfigManager.Current.InstalledSmapiVersion = BundledSmapiVersion;
        }

        // 4. Always ensure bundled Valley Duo dual-screen companion mod is installed & up to date on disk (preserving user config.json!)
        bool modNeedsUpdate = !IsBundledModUpToDateOnDisk();
        if (forceReinstall || !runtimeCurrent || !AppPaths.HasBundledValleyDuoMod || modNeedsUpdate)
        {
            progress?.Report($"Installing bundled Valley Duo companion mod v{BundledValleyDuoModVersion}...");
            InstallBundledValleyDuoMod(assets, preserveConfig: true);
            ConfigManager.Current.InstalledValleyDuoModVersion = BundledValleyDuoModVersion;
        }

        // 5. Extract Essential Controls & Fixes Pack if missing
        if (forceReinstall || !AppPaths.HasEssentialPack || IsUnfinished(Pack))
        {
            progress?.Report("Installing Essential Controls & Touch Fixes Pack...");
            InstallBundledEssentialPack(assets, ct);
            ConfigManager.Current.InstalledPackVersion = "pack-v11";
        }

        ThemeService.EnsureDefaultThemesExtracted();
        ConfigManager.Save();
        File.WriteAllText(RuntimeStamp, AppUpdaterService.GetInstalledAppVersion(context));
        progress?.Report("Runtime ready.");
    }

    private const string Smapi = "smapi";
    private const string Pack = "essential-pack";

    private static bool IsUnfinished(string what) => File.Exists(AppPaths.UnfinishedInstall(what));

    /// <summary>Whether an earlier install of SMAPI or the Essential Pack was cut short and has to be done again.</summary>
    public static bool HasUnfinishedInstall => IsUnfinished(Smapi) || IsUnfinished(Pack);

    /// <summary>Runs an install and leaves a note behind if it doesn't get to the end.</summary>
    private static void InstallWithNote(string what, Action install)
    {
        Directory.CreateDirectory(AppPaths.Internal);
        File.WriteAllText(AppPaths.UnfinishedInstall(what), "This install was not finished. Valley Duo does it again at the next start.");
        install();
        File.Delete(AppPaths.UnfinishedInstall(what));
    }

    private static void WriteEntry(ZipArchiveEntry entry, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var src = entry.Open();
        using var dst = File.Create(target);
        src.CopyTo(dst);
    }

    public static void InstallBundledValleyDuoMod(AssetManager assets, bool preserveConfig = true)
    {
        AppPaths.EnsureDirectories();
        string? savedConfig = null;
        var cfgPath = Path.Combine(ModFolderPath.Resolve(AppPaths.Mods, "ValleyDuo"), "config.json");
        bool keepConfig = preserveConfig && File.Exists(cfgPath);
        if (preserveConfig && !keepConfig)
        {
            // Migrate config from any old Stardual folder automatically
            var oldStardualCfg = Path.Combine(AppPaths.Mods, "Stardual", "config.json");
            if (File.Exists(oldStardualCfg))
            {
                try { savedConfig = File.ReadAllText(oldStardualCfg); } catch { }
            }
        }

        using var stream = assets.Open("bundled-mods/ValleyDuo.zip");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        ms.Position = 0;

        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        // The manifest goes last. It holds the version, so an install that was cut short still counts as the old one.
        foreach (var entry in zip.Entries.OrderBy(e => e.Name.Equals("manifest.json", StringComparison.OrdinalIgnoreCase)))
        {
            var normalized = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (string.IsNullOrEmpty(normalized) || normalized.EndsWith('/')) continue;
            if (keepConfig && entry.Name.Equals("config.json", StringComparison.OrdinalIgnoreCase)) continue;
            var target = ModFolderPath.Resolve(AppPaths.Mods, normalized);
            WriteEntry(entry, target);
        }

        if (savedConfig != null)
        {
            try { File.WriteAllText(cfgPath, savedConfig); } catch { }
        }
    }

    public static void InstallBundledEssentialPack(AssetManager assets, CancellationToken ct = default)
    {
        AppPaths.EnsureDirectories();
        using var stream = assets.Open("cinderbox-pack.zip");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        ms.Position = 0;
        ExtractEssentialPackStream(ms, ct);
    }

    public static async Task InstallEssentialPackFromOnlineAsync(
        ReleaseUpdateInfo packUpdate,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        var tmpZip = Path.Combine(AppPaths.Updates, "cinderbox-pack.zip");
        await AppUpdaterService.DownloadFileWithProgressAsync(packUpdate.DownloadUrl, tmpZip, packUpdate.AssetSizeBytes, progress, ct);

        if (!string.IsNullOrWhiteSpace(packUpdate.ExpectedSha256))
        {
            var actual = await AppUpdaterService.ComputeSha256Async(tmpZip, ct);
            if (!actual.Equals(packUpdate.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Essential Controls Pack SHA-256 verification failed.");
        }

        await RunExtractionAsync(() =>
        {
            using var fs = File.OpenRead(tmpZip);
            ExtractEssentialPackStream(fs, CancellationToken.None);
        });

        ConfigManager.Current.InstalledPackVersion = packUpdate.LatestVersion;
        ConfigManager.Save();
        try { File.Delete(tmpZip); } catch { }
    }

    public static async Task InstallSmapiFromOnlineAsync(
        ReleaseUpdateInfo smapiUpdate,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        var tmpZip = Path.Combine(AppPaths.Updates, "smapi-internal.zip");
        await AppUpdaterService.DownloadFileWithProgressAsync(smapiUpdate.DownloadUrl, tmpZip, smapiUpdate.AssetSizeBytes, progress, ct);

        if (!string.IsNullOrWhiteSpace(smapiUpdate.ExpectedSha256))
        {
            var actual = await AppUpdaterService.ComputeSha256Async(tmpZip, ct);
            if (!actual.Equals(smapiUpdate.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SMAPI archive SHA-256 verification failed.");
        }

        await RunExtractionAsync(() =>
        {
            using var fs = File.OpenRead(tmpZip);
            ExtractSmapiStream(fs, onlyExistingMods: true, CancellationToken.None);
        });

        ConfigManager.Current.InstalledSmapiVersion = smapiUpdate.LatestVersion;
        ConfigManager.Save();
        try { File.Delete(tmpZip); } catch { }
    }

    /// <summary>
    /// One-tap copy of Desktop GameFiles (and optionally Saves & Mods) from an existing
    /// Cinderbox installation at /storage/emulated/0/StardewValley/desktop/ into Valley Duo.
    /// Never modifies or deletes Cinderbox's files. Returns saves that were not copied because Valley Duo
    /// already has a different save with the same name.
    /// </summary>
    public static async Task<List<string>> ImportFromCinderboxAsync(
        bool includeGameFiles,
        bool includeSaves,
        bool includeMods,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        return await Task.Run(async () =>
        {
            var keptExisting = new List<string>();
            AppPaths.EnsureDirectories();
            if (includeGameFiles && Directory.Exists(AppPaths.CinderboxGameFiles))
            {
                progress?.Report("Copying Stardew Valley GameFiles from Cinderbox...");
                CopyGameFiles(AppPaths.CinderboxGameFiles, progress, ct);
            }
            if (includeSaves && Directory.Exists(AppPaths.CinderboxSaves))
            {
                progress?.Report("Importing Saves from Cinderbox (keeping existing saves safe)...");
                keptExisting = await SaveManagerService.ImportMissingSavesAsync(AppPaths.CinderboxSaves, progress, ct);
            }
            if (includeMods && Directory.Exists(AppPaths.CinderboxMods))
            {
                progress?.Report("Importing Mods from Cinderbox...");
                // By ID as well as by folder name: SMAPI loads neither copy of a mod that is there twice.
                var installed = ModInstaller.GetMods(AppPaths.Mods).Select(m => m.UniqueId).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var dir in Directory.EnumerateDirectories(AppPaths.CinderboxMods))
                {
                    ct.ThrowIfCancellationRequested();
                    var name = Path.GetFileName(dir);
                    // Skip legacy Stardual mod since Valley Duo bundles the upgraded ValleyDuo mod
                    if (name.Equals("Stardual", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var dest = Path.Combine(AppPaths.Mods, name);
                    if (Directory.Exists(dest)) continue;
                    var mods = ModInstaller.GetMods(dir);
                    if (!mods.Any(m => installed.Contains(m.UniqueId)))
                    {
                        CopyModFolder(dir, dest, progress, ct);
                        continue;
                    }
                    // A folder of several mods, some of them already here: take only the others.
                    foreach (var mod in mods.Where(m => !installed.Contains(m.UniqueId)))
                        CopyModFolder(mod.Path, Path.Combine(AppPaths.Mods, Path.GetRelativePath(AppPaths.CinderboxMods, mod.Path)), progress, ct);
                }
            }
            progress?.Report("Import from Cinderbox complete!");
            return keptExisting;
        }, ct);
    }

    /// <summary>Imports Desktop GameFiles from any user-chosen folder.</summary>
    public static async Task ImportGameFilesFromFolderAsync(
        string sourceDir,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(Path.Combine(sourceDir, "Stardew Valley.dll")))
            throw new FileNotFoundException("Selected folder does not contain 'Stardew Valley.dll' (PC/Desktop version).");

        await Task.Run(() =>
        {
            AppPaths.EnsureDirectories();
            CopyGameFiles(sourceDir, progress, ct);
        }, ct);
    }

    private static void ExtractAssetZipToSmapi(AssetManager assets, string assetName, bool onlyExistingMods, CancellationToken ct)
    {
        using var stream = assets.Open(assetName);
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        ms.Position = 0;
        ExtractSmapiStream(ms, onlyExistingMods, ct);
    }

    private static void ExtractSmapiStream(Stream zipStream, bool onlyExistingMods, CancellationToken ct)
        => InstallWithNote(Smapi, () => UnpackSmapi(zipStream, onlyExistingMods, ct));

    private static void UnpackSmapi(Stream zipStream, bool onlyExistingMods, CancellationToken ct)
    {
        using var zip = new ZipArchive(zipStream, ZipArchiveMode.Read);
        // Decided before anything is written, as writing the first file would make the folder exist.
        var skipMods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (onlyExistingMods)
        {
            foreach (var entry in zip.Entries)
            {
                var parts = entry.FullName.Replace('\\', '/').TrimStart('/').Split('/');
                if (parts.Length > 2 && parts[0].Equals("Mods", StringComparison.OrdinalIgnoreCase)
                    && !Directory.Exists(ModFolderPath.Resolve(AppPaths.Mods, parts[1])))
                    skipMods.Add(parts[1]);
            }
        }
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(entry.Name)) continue;

            var normalized = entry.FullName.Replace('\\', '/').TrimStart('/');
            string target;
            if (normalized.StartsWith("Mods/", StringComparison.OrdinalIgnoreCase))
            {
                // ConsoleCommands & SaveBackup go into Mods/
                var rel = normalized.Substring(5);
                if (skipMods.Contains(rel.Split('/')[0])) continue;
                target = ModFolderPath.Resolve(AppPaths.Mods, rel);
            }
            else
            {
                target = Path.Combine(AppPaths.SmapiInternal, normalized.Replace('/', Path.DirectorySeparatorChar));
            }

            WriteEntry(entry, target);
        }
    }

    private static void ExtractEssentialPackStream(Stream zipStream, CancellationToken ct)
        => InstallWithNote(Pack, () => UnpackEssentialPack(zipStream, ct));

    private static void UnpackEssentialPack(Stream zipStream, CancellationToken ct)
    {
        using var zip = new ZipArchive(zipStream, ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(entry.Name)) continue;

            var normalized = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (normalized.StartsWith("Mods/", StringComparison.OrdinalIgnoreCase))
                normalized = normalized.Substring(5);

            // A mod the player switched off is updated where it is, not switched back on by a second copy.
            var target = ModFolderPath.Resolve(AppPaths.Mods, normalized);
            // Preserve existing user config.json inside Essential Pack mods
            if (entry.Name.Equals("config.json", StringComparison.OrdinalIgnoreCase) && File.Exists(target))
                continue;

            WriteEntry(entry, target);
        }
    }

    private static void ExtractAssetDirectory(AssetManager assets, string assetDir, string destDir, bool overwrite)
    {
        Directory.CreateDirectory(destDir);
        var entries = assets.List(assetDir);
        if (entries == null) return;
        foreach (var name in entries)
        {
            var assetPath = $"{assetDir}/{name}";
            var outPath = Path.Combine(destDir, name);
            var sub = assets.List(assetPath);
            if (sub != null && sub.Length > 0)
            {
                ExtractAssetDirectory(assets, assetPath, outPath, overwrite);
            }
            else
            {
                if (!overwrite && File.Exists(outPath)) continue;
                using var src = assets.Open(assetPath);
                using var dst = File.Create(outPath);
                src.CopyTo(dst);
            }
        }
    }

    private static void CopyGameFiles(string sourceDir, IProgress<string>? progress, CancellationToken ct)
    {
        if (Path.GetFullPath(sourceDir).TrimEnd('/') == Path.GetFullPath(AppPaths.GameFiles).TrimEnd('/'))
            throw new IOException("That folder is Valley Duo's own game folder. Choose the folder you copied from your PC.");
        File.WriteAllText(AppPaths.GameFilesUnfinished, "Copying the game files was not finished.");
        CopyDirectory(sourceDir, AppPaths.GameFiles, overwrite: true, progress, ct);
        File.Delete(AppPaths.GameFilesUnfinished);
    }

    /// <summary>Copies a mod somewhere else first and then moves it into place, so a copy that is cut short isn't kept as a broken mod.</summary>
    private static void CopyModFolder(string sourceDir, string destDir, IProgress<string>? progress, CancellationToken ct)
    {
        if (Directory.Exists(destDir)) return;
        var work = ModManagerService.NewWorkFolder();
        try
        {
            var copy = Path.Combine(work, "import");
            CopyDirectory(sourceDir, copy, overwrite: false, progress, ct);
            Directory.CreateDirectory(Path.GetDirectoryName(destDir)!);
            Directory.Move(copy, destDir);
        }
        finally { ModManagerService.CloseWorkFolder(work); }
    }

    private static void CopyDirectory(string sourceDir, string destDir, bool overwrite, IProgress<string>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(destDir);
        var files = Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories);
        int count = 0;
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var rel = Path.GetRelativePath(sourceDir, file);
            var dest = Path.Combine(destDir, rel);
            if (!overwrite && File.Exists(dest))
            {
                count++;
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite);
            count++;
            if (count % 40 == 0 || count == files.Length)
                progress?.Report($"Copied {count}/{files.Length} files...");
        }
    }
}
