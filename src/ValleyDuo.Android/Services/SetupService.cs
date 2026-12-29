using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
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
    public const string BundledValleyDuoModVersion = "1.4.3";

    /// <summary>Reads the actual installed Version from /Mods/ValleyDuo/manifest.json on disk.</summary>
    public static string? GetInstalledBundledModVersionOnDisk()
    {
        try
        {
            var manifest = Path.Combine(AppPaths.BundledModDir, "manifest.json");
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
        await Task.Run(() =>
        {
            AppPaths.EnsureDirectories();
            var assets = context.Assets!;

            // 1. Extract desktop stubs (Steamworks.NET, GalaxyCSharp, TextCopy)
            progress?.Report("Preparing desktop compatibility stubs...");
            ExtractAssetDirectory(assets, "stubs", AppPaths.Stubs, overwrite: true);

            // 2. Extract Mono.Cecil BCL patch-deps for SMAPI mod rewriting
            if (forceReinstall || !File.Exists(Path.Combine(AppPaths.PatchDeps, "System.Private.CoreLib.dll")))
            {
                progress?.Report("Extracting SMAPI mod rewriter facades...");
                ExtractAssetDirectory(assets, "smapi-internal/patch-deps", AppPaths.PatchDeps, overwrite: true);
            }

            // 3. Extract SMAPI 4.5.2.5 internal runtime + ConsoleCommands & SaveBackup
            if (forceReinstall || !AppPaths.HasValidSmapi)
            {
                progress?.Report("Installing SMAPI 4.5.2.5 runtime...");
                ExtractAssetZipToSmapi(assets, "smapi-internal.zip", ct);
                ConfigManager.Current.InstalledSmapiVersion = "4.5.2.5";
            }

            // 4. Always ensure bundled Valley Duo dual-screen companion mod is installed & up to date on disk (preserving user config.json!)
            bool modNeedsUpdate = !IsBundledModUpToDateOnDisk();
            if (forceReinstall || !AppPaths.HasBundledValleyDuoMod || modNeedsUpdate)
            {
                progress?.Report($"Installing bundled Valley Duo companion mod v{BundledValleyDuoModVersion}...");
                InstallBundledValleyDuoMod(assets, preserveConfig: true);
                ConfigManager.Current.InstalledValleyDuoModVersion = BundledValleyDuoModVersion;
            }

            // 5. Extract Essential Controls & Fixes Pack if missing
            if (forceReinstall || !AppPaths.HasEssentialPack)
            {
                progress?.Report("Installing Essential Controls & Touch Fixes Pack...");
                InstallBundledEssentialPack(assets, ct);
                ConfigManager.Current.InstalledPackVersion = "pack-v11";
            }

            ThemeService.EnsureDefaultThemesExtracted();
            ConfigManager.Save();
            progress?.Report("Runtime ready.");
        }, ct);
    }

    public static void InstallBundledValleyDuoMod(AssetManager assets, bool preserveConfig = true)
    {
        AppPaths.EnsureDirectories();
        string? savedConfig = null;
        var cfgPath = AppPaths.BundledModConfig;
        if (preserveConfig && File.Exists(cfgPath))
        {
            try { savedConfig = File.ReadAllText(cfgPath); } catch { }
        }
        else if (preserveConfig)
        {
            // Migrate config from any old Stardual folder automatically
            var oldStardualCfg = Path.Combine(AppPaths.Mods, "Stardual", "config.json");
            if (File.Exists(oldStardualCfg))
            {
                try { savedConfig = File.ReadAllText(oldStardualCfg); } catch { }
            }
        }

        // Remove disabled duplicate if re-installing
        var disabledDir = Path.Combine(AppPaths.Mods, ".ValleyDuo");
        if (Directory.Exists(disabledDir))
            try { Directory.Delete(disabledDir, true); } catch { }

        using var stream = assets.Open("bundled-mods/ValleyDuo.zip");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        ms.Position = 0;

        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            var normalized = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (string.IsNullOrEmpty(normalized) || normalized.EndsWith('/')) continue;
            var target = Path.Combine(AppPaths.Mods, normalized.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var src = entry.Open();
            using var dst = File.Create(target);
            src.CopyTo(dst);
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

        await using var fs = File.OpenRead(tmpZip);
        ExtractEssentialPackStream(fs, ct);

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

        await using var fs = File.OpenRead(tmpZip);
        ExtractSmapiStream(fs, ct);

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
                CopyDirectory(AppPaths.CinderboxGameFiles, AppPaths.GameFiles, overwrite: true, progress, ct);
            }
            if (includeSaves && Directory.Exists(AppPaths.CinderboxSaves))
            {
                progress?.Report("Importing Saves from Cinderbox (keeping existing saves safe)...");
                keptExisting = await SaveManagerService.ImportMissingSavesAsync(AppPaths.CinderboxSaves, progress, ct);
            }
            if (includeMods && Directory.Exists(AppPaths.CinderboxMods))
            {
                progress?.Report("Importing Mods from Cinderbox...");
                foreach (var dir in Directory.EnumerateDirectories(AppPaths.CinderboxMods))
                {
                    ct.ThrowIfCancellationRequested();
                    var name = Path.GetFileName(dir);
                    // Skip legacy Stardual mod since Valley Duo bundles the upgraded ValleyDuo mod
                    if (name.Equals("Stardual", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var dest = Path.Combine(AppPaths.Mods, name);
                    if (!Directory.Exists(dest))
                        CopyDirectory(dir, dest, overwrite: false, progress, ct);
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
            CopyDirectory(sourceDir, AppPaths.GameFiles, overwrite: true, progress, ct);
        }, ct);
    }

    private static void ExtractAssetZipToSmapi(AssetManager assets, string assetName, CancellationToken ct)
    {
        using var stream = assets.Open(assetName);
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        ms.Position = 0;
        ExtractSmapiStream(ms, ct);
    }

    private static void ExtractSmapiStream(Stream zipStream, CancellationToken ct)
    {
        using var zip = new ZipArchive(zipStream, ZipArchiveMode.Read);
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
                target = Path.Combine(AppPaths.Mods, rel.Replace('/', Path.DirectorySeparatorChar));
            }
            else
            {
                target = Path.Combine(AppPaths.SmapiInternal, normalized.Replace('/', Path.DirectorySeparatorChar));
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var src = entry.Open();
            using var dst = File.Create(target);
            src.CopyTo(dst);
        }
    }

    private static void ExtractEssentialPackStream(Stream zipStream, CancellationToken ct)
    {
        using var zip = new ZipArchive(zipStream, ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(entry.Name)) continue;

            var normalized = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (normalized.StartsWith("Mods/", StringComparison.OrdinalIgnoreCase))
                normalized = normalized.Substring(5);

            var target = Path.Combine(AppPaths.Mods, normalized.Replace('/', Path.DirectorySeparatorChar));
            // Preserve existing user config.json inside Essential Pack mods
            if (entry.Name.Equals("config.json", StringComparison.OrdinalIgnoreCase) && File.Exists(target))
                continue;

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var src = entry.Open();
            using var dst = File.Create(target);
            src.CopyTo(dst);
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
