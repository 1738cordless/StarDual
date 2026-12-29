using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace ValleyDuo.Services;

public sealed class InstalledModInfo
{
    public string FolderPath { get; set; } = "";
    public string FolderName { get; set; } = "";
    public string Name { get; set; } = "";
    public string Author { get; set; } = "";
    public string Version { get; set; } = "";
    public string Description { get; set; } = "";
    public string UniqueId { get; set; } = "";
    public string? ContentPackFor { get; set; }
    public bool IsEnabled { get; set; } = true;
    public bool IsCoreOrBundled { get; set; }
    public int? NexusModId { get; set; }
    public string? AvailableUpdateVersion { get; set; }
    public string? UpdateUrl { get; set; }
    public List<string> RequiredDependencies { get; set; } = new();
    public List<string> MissingDependencies { get; set; } = new();
}

public sealed class NexusModSummary
{
    public int ModId { get; set; }
    public string Name { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Author { get; set; } = "";
    public string Version { get; set; } = "";
    public string Category { get; set; } = "";
    public string PictureUrl { get; set; } = "";
    public long Endorsements { get; set; }
    public long UniqueDownloads { get; set; }
    public string NexusUrl => $"https://www.nexusmods.com/stardewvalley/mods/{ModId}";
    public bool IsInstalled { get; set; }
}

public sealed class NexusModFileInfo
{
    public int FileId { get; set; }
    public string Name { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Version { get; set; } = "";
    public string CategoryName { get; set; } = "";
    public long SizeKb { get; set; }
    public bool IsPrimary { get; set; }
}

public sealed class FeaturedModHighlight
{
    public string Name { get; set; } = "Stardew Valley Expanded";
    public string Author { get; set; } = "FlashShifter";
    public string Description { get; set; } = "Adds 28 new NPCs, 58 locations, 278 character events, 43 fish, and reimagined maps.";
    public string Url { get; set; } = "https://www.nexusmods.com/stardewvalley/mods/3753";
}

public static class ModManagerService
{
    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ValleyDuo", "1.0.0"));
        return c;
    }

    /// <summary>Curated essentials & top Stardew Valley PC mods for instant discovery even without an API key.</summary>
    public static readonly NexusModSummary[] CuratedPopularMods =
    {
        new() { ModId = 1915, Name = "Content Patcher", Author = "Pathoschild", Category = "Framework", Version = "2.5+", Summary = "Loads content packs that change game images, data, and maps. Required by most visual and expansion mods." },
        new() { ModId = 5098, Name = "Generic Mod Config Menu", Author = "spacechase0", Category = "Framework", Version = "1.14+", Summary = "Adds an in-game UI to edit other mods' config options right from the title screen or Options tab." },
        new() { ModId = 1348, Name = "SpaceCore", Author = "spacechase0", Category = "Framework", Version = "1.27+", Summary = "Core framework required by many skills, cooking, and content mods." },
        new() { ModId = 3231, Name = "Farm Type Manager (FTM)", Author = "Esca", Category = "Framework", Version = "1.24+", Summary = "Allows players and modders to spawn customizable forage, ore, and monsters." },
        new() { ModId = 3753, Name = "Stardew Valley Expanded", Author = "FlashShifter", Category = "Expansion", Version = "1.15+", Summary = "Massive fan-made expansion adding 28+ NPCs, 58 locations, 270+ events, new crops, and quests." },
        new() { ModId = 541, Name = "Lookup Anything", Author = "Pathoschild", Category = "QoL", Version = "1.46+", Summary = "See live metadata about anything under your cursor: villager gifts, crop timers, sell prices, recipes." },
        new() { ModId = 1063, Name = "Automate", Author = "Pathoschild", Category = "QoL", Version = "2.3+", Summary = "Place a chest next to a machine to automatically pull raw items and push finished products." },
        new() { ModId = 518, Name = "Chests Anywhere", Author = "Pathoschild", Category = "QoL", Version = "1.25+", Summary = "Access your chests from anywhere and organize them by category." },
        new() { ModId = 1401, Name = "Tractor Mod", Author = "Pathoschild", Category = "Gameplay", Version = "4.20+", Summary = "Buy a tractor to clear twigs, rocks, weeds, till soil, plant seeds, water, and harvest efficiently." },
        new() { ModId = 5255, Name = "DaisyNiko's Earthy Recolour", Author = "DaisyNiko", Category = "Visuals", Version = "1.4+", Summary = "Warm, muted, earthy world palette. Valley Duo's second screen automatically adapts its colours to match!" },
        new() { ModId = 13658, Name = "DaisyNiko's Earthy Interface", Author = "DaisyNiko", Category = "Visuals", Version = "1.2+", Summary = "Cozy parchment and weathered wood UI recolour that Valley Duo mirrors on the bottom screen." },
        new() { ModId = 7286, Name = "Ridgeside Village", Author = "Rafseazz", Category = "Expansion", Version = "2.5+", Summary = "Huge expansion adding 50+ new NPCs, a mountain village, cable car, quests, shops, and festivals." },
        new() { ModId = 9246, Name = "Alternative Textures", Author = "PeacefulEnd", Category = "Framework", Version = "8.0+", Summary = "Framework allowing texture variations for craftables, buildings, crops, and furniture." },
        new() { ModId = 9969, Name = "Fashion Sense", Author = "PeacefulEnd", Category = "Visuals", Version = "7.0+", Summary = "Framework for custom hairstyles, accessories, shirts, pants, sleeves, and animated apparel." },
        new() { ModId = 8897, Name = "Visible Fish", Author = "shekurika", Category = "Visuals", Version = "0.4+", Summary = "Shows fish swimming in the water that can currently be caught in that location and weather." },
        new() { ModId = 963, Name = "Skull Cavern Elevator", Author = "Lestoph", Category = "QoL", Version = "1.6+", Summary = "Adds an elevator to the Skull Cavern every 5 floors." }
    };

    public static List<InstalledModInfo> ScanInstalledMods()
    {
        AppPaths.EnsureDirectories();
        var mods = new List<InstalledModInfo>();
        if (!Directory.Exists(AppPaths.Mods)) return mods;

        var logUpdates = LogService.ParseModUpdatesFromLatestLog();

        ScanDirectory(AppPaths.Mods, parentDisabled: false, mods, logUpdates);

        var loadedIds = new HashSet<string>(
            mods.Where(m => m.IsEnabled && !string.IsNullOrWhiteSpace(m.UniqueId)).Select(m => m.UniqueId),
            StringComparer.OrdinalIgnoreCase);

        foreach (var mod in mods)
        {
            foreach (var dep in mod.RequiredDependencies)
            {
                if (!loadedIds.Contains(dep))
                    mod.MissingDependencies.Add(dep);
            }
        }

        return mods
            .OrderByDescending(m => m.UniqueId.Equals("Cordless.ValleyDuo", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(m => !string.IsNullOrEmpty(m.AvailableUpdateVersion))
            .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void ScanDirectory(
        string dir,
        bool parentDisabled,
        List<InstalledModInfo> results,
        Dictionary<string, (string Version, string Url)> logUpdates)
    {
        var manifestPath = Path.Combine(dir, "manifest.json");
        if (File.Exists(manifestPath) && !string.Equals(dir, AppPaths.Mods, StringComparison.OrdinalIgnoreCase))
        {
            var info = TryParseManifest(dir, manifestPath, parentDisabled, logUpdates);
            if (info != null)
                results.Add(info);
            return;
        }

        try
        {
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                var name = Path.GetFileName(sub);
                if (name.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase)) continue;
                bool isDisabled = parentDisabled || name.StartsWith(".", StringComparison.Ordinal);
                ScanDirectory(sub, isDisabled, results, logUpdates);
            }
        }
        catch { }
    }

    private static InstalledModInfo? TryParseManifest(
        string folderPath,
        string manifestPath,
        bool isDisabled,
        Dictionary<string, (string Version, string Url)> logUpdates)
    {
        try
        {
            var raw = StripJsonCommentsAndTrailingCommas(File.ReadAllText(manifestPath));
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;

            var name = GetString(root, "Name") ?? Path.GetFileName(folderPath).TrimStart('.');
            var author = GetString(root, "Author") ?? "Unknown";
            var version = GetString(root, "Version") ?? "1.0.0";
            var desc = GetString(root, "Description") ?? "";
            var uid = GetString(root, "UniqueID") ?? name;

            string? contentPackFor = null;
            if (TryGetPropertyCI(root, "ContentPackFor", out var cpf) && cpf.ValueKind == JsonValueKind.Object)
                contentPackFor = GetString(cpf, "UniqueID");

            int? nexusId = null;
            if (TryGetPropertyCI(root, "UpdateKeys", out var uks) && uks.ValueKind == JsonValueKind.Array)
            {
                foreach (var k in uks.EnumerateArray())
                {
                    var s = k.GetString() ?? "";
                    var m = Regex.Match(s, @"Nexus\s*:\s*(\d+)", RegexOptions.IgnoreCase);
                    if (m.Success && int.TryParse(m.Groups[1].Value, out int id))
                    {
                        nexusId = id;
                        break;
                    }
                }
            }

            var reqDeps = new List<string>();
            if (!string.IsNullOrWhiteSpace(contentPackFor))
                reqDeps.Add(contentPackFor);
            if (TryGetPropertyCI(root, "Dependencies", out var deps) && deps.ValueKind == JsonValueKind.Array)
            {
                foreach (var d in deps.EnumerateArray())
                {
                    if (d.ValueKind != JsonValueKind.Object) continue;
                    bool isRequired = true;
                    if (TryGetPropertyCI(d, "IsRequired", out var ir) && (ir.ValueKind == JsonValueKind.True || ir.ValueKind == JsonValueKind.False))
                        isRequired = ir.GetBoolean();
                    if (isRequired)
                    {
                        var depUid = GetString(d, "UniqueID");
                        if (!string.IsNullOrWhiteSpace(depUid))
                            reqDeps.Add(depUid);
                    }
                }
            }

            bool isCore = uid.Equals("Cordless.ValleyDuo", StringComparison.OrdinalIgnoreCase)
                || uid.StartsWith("Cinderbox.", StringComparison.OrdinalIgnoreCase)
                || uid.StartsWith("Eky.", StringComparison.OrdinalIgnoreCase)
                || uid.StartsWith("eky.", StringComparison.OrdinalIgnoreCase)
                || uid.StartsWith("ekyso.", StringComparison.OrdinalIgnoreCase)
                || uid.StartsWith("SMAPI.", StringComparison.OrdinalIgnoreCase);

            var info = new InstalledModInfo
            {
                FolderPath = folderPath,
                FolderName = Path.GetFileName(folderPath),
                Name = name,
                Author = author,
                Version = version,
                Description = desc,
                UniqueId = uid,
                ContentPackFor = contentPackFor,
                IsEnabled = !isDisabled,
                IsCoreOrBundled = isCore,
                NexusModId = nexusId,
                RequiredDependencies = reqDeps
            };

            if (logUpdates.TryGetValue(name, out var upd) || logUpdates.TryGetValue(uid, out upd))
            {
                info.AvailableUpdateVersion = upd.Version;
                info.UpdateUrl = upd.Url;
            }

            return info;
        }
        catch
        {
            return null;
        }
    }

    public static bool ToggleModEnabled(InstalledModInfo mod)
    {
        if (!Directory.Exists(mod.FolderPath)) return false;
        var parent = Path.GetDirectoryName(mod.FolderPath)!;
        var name = Path.GetFileName(mod.FolderPath);

        string newName = mod.IsEnabled
            ? (name.StartsWith(".") ? name : "." + name)
            : name.TrimStart('.');

        var newPath = Path.Combine(parent, newName);
        if (string.Equals(mod.FolderPath, newPath, StringComparison.Ordinal)) return true;
        if (Directory.Exists(newPath))
            Directory.Delete(newPath, true);

        Directory.Move(mod.FolderPath, newPath);
        mod.FolderPath = newPath;
        mod.FolderName = newName;
        mod.IsEnabled = !newName.StartsWith(".");
        return true;
    }

    public static void DeleteMod(InstalledModInfo mod)
    {
        if (Directory.Exists(mod.FolderPath))
            Directory.Delete(mod.FolderPath, recursive: true);
    }

    /// <summary>
    /// Installs any mod archive (.zip, .7z, .rar, .tar.gz) cleanly into desktop/Mods/.
    /// Preserves existing config.json files on upgrade and handles nested wrapper folders automatically.
    /// </summary>
    public static async Task<List<string>> InstallModArchiveAsync(
        Stream archiveStream,
        string fileName,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            AppPaths.EnsureDirectories();
            var staging = Path.Combine(AppPaths.Updates, "mod_stage_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);

            try
            {
                progress?.Report($"Extracting {fileName}...");
                var tempArchive = Path.Combine(staging, fileName);
                using (var fs = File.Create(tempArchive))
                    archiveStream.CopyTo(fs);

                var extractDir = Path.Combine(staging, "extracted");
                Directory.CreateDirectory(extractDir);

                using (var archive = ArchiveFactory.OpenArchive(tempArchive))
                {
                    foreach (var entry in archive.Entries)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (entry.IsDirectory) continue;
                        var key = (entry.Key ?? "").Replace('\\', '/').TrimStart('/');
                        if (string.IsNullOrWhiteSpace(key) || key.Contains("__MACOSX") || key.Contains(".."))
                            continue;
                        var dest = Path.Combine(extractDir, key.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        entry.WriteToFile(dest, new ExtractionOptions { ExtractFullPath = false, Overwrite = true });
                    }
                }

                // Locate all directories containing manifest.json
                var manifests = Directory.GetFiles(extractDir, "manifest.json", SearchOption.AllDirectories);
                if (manifests.Length == 0)
                    throw new InvalidDataException("No SMAPI 'manifest.json' was found inside this archive.");

                var installedNames = new List<string>();
                foreach (var manifestFile in manifests)
                {
                    ct.ThrowIfCancellationRequested();
                    var modSrcDir = Path.GetDirectoryName(manifestFile)!;
                    var modFolderName = Path.GetFileName(modSrcDir);
                    if (modFolderName.Equals("extracted", StringComparison.OrdinalIgnoreCase))
                        modFolderName = Path.GetFileNameWithoutExtension(fileName);

                    var targetDir = Path.Combine(AppPaths.Mods, modFolderName);
                    string? preservedConfig = null;
                    var existingConfig = Path.Combine(targetDir, "config.json");
                    if (File.Exists(existingConfig))
                    {
                        try { preservedConfig = File.ReadAllText(existingConfig); } catch { }
                    }

                    // Overwrite cleanly even if manifest version matches (Cinderbox 0.8 fix)
                    CopyFolderOverwrite(modSrcDir, targetDir);

                    if (preservedConfig != null && !File.Exists(existingConfig))
                    {
                        try { File.WriteAllText(existingConfig, preservedConfig); } catch { }
                    }
                    else if (preservedConfig != null)
                    {
                        try { File.WriteAllText(existingConfig, preservedConfig); } catch { }
                    }

                    installedNames.Add(modFolderName);
                }

                progress?.Report($"Installed {installedNames.Count} mod(s): {string.Join(", ", installedNames)}");
                return installedNames;
            }
            finally
            {
                try { Directory.Delete(staging, true); } catch { }
            }
        }, ct);
    }

    // ==================== Nexus Mods API v1 ====================

    public static async Task<(bool Valid, string UserName, bool IsPremium)> ValidateNexusApiKeyAsync(string apiKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) return (false, "", false);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.nexusmods.com/v1/users/validate.json");
            req.Headers.Add("apikey", apiKey.Trim());
            using var resp = await Http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return (false, "", false);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            var root = doc.RootElement;
            var name = GetString(root, "name") ?? "Nexus User";
            bool premium = root.TryGetProperty("is_premium", out var ip) && ip.GetBoolean();
            return (true, name, premium);
        }
        catch
        {
            return (false, "", false);
        }
    }

    public static async Task<List<NexusModSummary>> FetchNexusFeedAsync(string feed, string apiKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            return CuratedPopularMods.ToList();

        var endpoint = feed switch
        {
            "latest_added" => "https://api.nexusmods.com/v1/games/stardewvalley/mods/latest_added.json",
            "latest_updated" => "https://api.nexusmods.com/v1/games/stardewvalley/mods/latest_updated.json",
            _ => "https://api.nexusmods.com/v1/games/stardewvalley/mods/trending.json"
        };

        using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
        req.Headers.Add("apikey", apiKey.Trim());
        using var resp = await Http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var list = new List<NexusModSummary>();
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            var m = ParseNexusSummary(el);
            if (m != null) list.Add(m);
        }
        return list;
    }

    public static async Task<NexusModSummary?> FetchNexusModByIdAsync(int modId, string apiKey, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.nexusmods.com/v1/games/stardewvalley/mods/{modId}.json");
        req.Headers.Add("apikey", apiKey.Trim());
        using var resp = await Http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        return ParseNexusSummary(doc.RootElement);
    }

    public static async Task<List<NexusModFileInfo>> FetchNexusModFilesAsync(int modId, string apiKey, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.nexusmods.com/v1/games/stardewvalley/mods/{modId}/files.json?category=main,optional");
        req.Headers.Add("apikey", apiKey.Trim());
        using var resp = await Http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var result = new List<NexusModFileInfo>();
        if (doc.RootElement.TryGetProperty("files", out var files))
        {
            foreach (var f in files.EnumerateArray())
            {
                result.Add(new NexusModFileInfo
                {
                    FileId = f.TryGetProperty("file_id", out var fid) ? fid.GetInt32() : 0,
                    Name = GetString(f, "name") ?? "",
                    FileName = GetString(f, "file_name") ?? "mod.zip",
                    Version = GetString(f, "version") ?? "",
                    CategoryName = GetString(f, "category_name") ?? "MAIN",
                    SizeKb = f.TryGetProperty("size_kb", out var sk) ? sk.GetInt64() : 0,
                    IsPrimary = f.TryGetProperty("is_primary", out var ip) && ip.ValueKind == JsonValueKind.True
                });
            }
        }
        return result.OrderByDescending(f => f.IsPrimary).ThenByDescending(f => f.FileId).ToList();
    }

    public static async Task<string?> GetNexusDownloadLinkAsync(int modId, int fileId, string apiKey, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.nexusmods.com/v1/games/stardewvalley/mods/{modId}/files/{fileId}/download_link.json");
        req.Headers.Add("apikey", apiKey.Trim());
        using var resp = await Http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return null;

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
            return GetString(doc.RootElement[0], "URI");
        return null;
    }

    public static async Task<List<string>> DownloadAndInstallFromUrlAsync(
        string downloadUrl,
        string fileName,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var tmpFile = Path.Combine(AppPaths.Updates, Regex.Replace(fileName, @"[^a-zA-Z0-9._-]", "_"));
        var dlProgress = new Progress<UpdateDownloadProgress>(p =>
            progress?.Report($"Downloading {fileName}... {p.Percent}%"));

        await AppUpdaterService.DownloadFileWithProgressAsync(downloadUrl, tmpFile, 0, dlProgress, ct);
        try
        {
            await using var fs = File.OpenRead(tmpFile);
            return await InstallModArchiveAsync(fs, fileName, progress, ct);
        }
        finally
        {
            try { File.Delete(tmpFile); } catch { }
        }
    }

    public static async Task<FeaturedModHighlight> FetchFeaturedHighlightAsync(CancellationToken ct = default)
    {
        try
        {
            var json = await Http.GetStringAsync("https://raw.githubusercontent.com/Ekyso/mod-highlight/main/mod-highlight.json", ct);
            var h = JsonSerializer.Deserialize<FeaturedModHighlight>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (h != null && !string.IsNullOrWhiteSpace(h.Name)) return h;
        }
        catch { }
        return new FeaturedModHighlight();
    }

    // ==================== Mod Cover Image Cache (for Cinematic Discover Mods) ====================

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, Android.Graphics.Bitmap?> ThumbMemCache = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, Task<Android.Graphics.Bitmap?>> ThumbInFlight = new();

    public static Android.Graphics.Bitmap? GetCachedModThumbnail(int modId)
    {
        if (ThumbMemCache.TryGetValue(modId, out var bmp) && bmp != null && !bmp.IsRecycled)
            return bmp;

        try
        {
            var path = Path.Combine(AppPaths.Artwork, "mod-thumbs", $"{modId}.jpg");
            if (File.Exists(path))
            {
                var loaded = Android.Graphics.BitmapFactory.DecodeFile(path);
                if (loaded != null)
                {
                    ThumbMemCache[modId] = loaded;
                    return loaded;
                }
            }
        }
        catch { }
        return null;
    }

    public static Task<Android.Graphics.Bitmap?> LoadModThumbnailAsync(int modId, string? pictureUrl)
    {
        var cached = GetCachedModThumbnail(modId);
        if (cached != null) return Task.FromResult<Android.Graphics.Bitmap?>(cached);

        return ThumbInFlight.GetOrAdd(modId, _ => FetchAndCacheModThumbnailCoreAsync(modId, pictureUrl));
    }

    private static async Task<Android.Graphics.Bitmap?> FetchAndCacheModThumbnailCoreAsync(int modId, string? pictureUrl)
    {
        try
        {
            string? url = pictureUrl;

            // If curated mod has no PictureUrl yet, try Nexus API (if key set) or scrape public og:image cleanly
            if (string.IsNullOrWhiteSpace(url))
            {
                var apiKey = ConfigManager.Current.NexusApiKey;
                if (!string.IsNullOrWhiteSpace(apiKey))
                {
                    var info = await FetchNexusModByIdAsync(modId, apiKey);
                    url = info?.PictureUrl;
                }
            }

            if (string.IsNullOrWhiteSpace(url))
            {
                try
                {
                    using var pageReq = new HttpRequestMessage(HttpMethod.Get, $"https://www.nexusmods.com/stardewvalley/mods/{modId}");
                    using var pageResp = await Http.SendAsync(pageReq, HttpCompletionOption.ResponseHeadersRead);
                    if (pageResp.IsSuccessStatusCode)
                    {
                        var html = await pageResp.Content.ReadAsStringAsync();
                        var m = Regex.Match(html, @"<meta\s+(?:property=""og:image""\s+content=""([^""]+)""|content=""([^""]+)""\s+property=""og:image"")", RegexOptions.IgnoreCase);
                        if (m.Success)
                            url = !string.IsNullOrEmpty(m.Groups[1].Value) ? m.Groups[1].Value : m.Groups[2].Value;
                    }
                }
                catch { }
            }

            if (string.IsNullOrWhiteSpace(url)) return null;

            var bytes = await Http.GetByteArrayAsync(url);
            if (bytes == null || bytes.Length < 256) return null;

            // Downsample cleanly to crisp 480px card width to stay fast & memory-light on 120Hz scrolling
            var bounds = new Android.Graphics.BitmapFactory.Options { InJustDecodeBounds = true };
            Android.Graphics.BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, bounds);
            int sample = 1;
            while (bounds.OutWidth / (sample * 2) >= 480) sample *= 2;

            var opts = new Android.Graphics.BitmapFactory.Options { InSampleSize = sample };
            var bmp = Android.Graphics.BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, opts);
            if (bmp == null) return null;

            var dir = Path.Combine(AppPaths.Artwork, "mod-thumbs");
            Directory.CreateDirectory(dir);
            var diskPath = Path.Combine(dir, $"{modId}.jpg");
            await using (var fs = File.Create(diskPath))
                bmp.Compress(Android.Graphics.Bitmap.CompressFormat.Jpeg!, 86, fs);

            ThumbMemCache[modId] = bmp;
            return bmp;
        }
        catch
        {
            return null;
        }
        finally
        {
            ThumbInFlight.TryRemove(modId, out _);
        }
    }

    private static NexusModSummary? ParseNexusSummary(JsonElement el)
    {
        if (!el.TryGetProperty("mod_id", out var idProp)) return null;
        return new NexusModSummary
        {
            ModId = idProp.GetInt32(),
            Name = GetString(el, "name") ?? $"Mod #{idProp.GetInt32()}",
            Summary = GetString(el, "summary") ?? "",
            Author = GetString(el, "author") ?? "",
            Version = GetString(el, "version") ?? "",
            PictureUrl = GetString(el, "picture_url") ?? "",
            Endorsements = el.TryGetProperty("endorsement_count", out var ec) && ec.ValueKind == JsonValueKind.Number ? ec.GetInt64() : 0,
            UniqueDownloads = el.TryGetProperty("mod_unique_downloads", out var ud) && ud.ValueKind == JsonValueKind.Number ? ud.GetInt64() : 0,
        };
    }

    private static void CopyFolderOverwrite(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sourceDir, file);
            var dest = Path.Combine(targetDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }
    }

    private static bool TryGetPropertyCI(JsonElement obj, string name, out JsonElement val)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in obj.EnumerateObject())
            {
                if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    val = p.Value;
                    return true;
                }
            }
        }
        val = default;
        return false;
    }

    private static string? GetString(JsonElement obj, string name)
        => TryGetPropertyCI(obj, name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string StripJsonCommentsAndTrailingCommas(string input)
    {
        // Many Stardew Valley mod manifests include // comments or trailing commas
        var noBlock = Regex.Replace(input, @"/\*.*?\*/", "", RegexOptions.Singleline);
        var lines = noBlock.Split('\n').Select(line =>
        {
            bool inStr = false;
            for (int i = 0; i < line.Length - 1; i++)
            {
                if (line[i] == '"' && (i == 0 || line[i - 1] != '\\')) inStr = !inStr;
                if (!inStr && line[i] == '/' && line[i + 1] == '/')
                    return line.Substring(0, i);
            }
            return line;
        });
        var joined = string.Join("\n", lines);
        return Regex.Replace(joined, @",\s*([}\]])", "$1");
    }
}
