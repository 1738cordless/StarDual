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
using ValleyDuo.Services.Mods;

namespace ValleyDuo.Services;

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

    private static readonly object ScanLock = new();
    private static (string Signature, List<InstalledModInfo> Mods) _lastScan = ("", new());

    /// <summary>
    /// Lists the installed mods. Several screens ask for this on every redraw, so the manifests are only
    /// read again when something in the Mods folder or the SMAPI log has changed.
    /// </summary>
    public static List<InstalledModInfo> ScanInstalledMods()
    {
        lock (ScanLock)
        {
            var signature = ModsFolderSignature();
            if (signature != _lastScan.Signature) _lastScan = (signature, ReadInstalledMods());
            return _lastScan.Mods.ToList();
        }
    }

    private static string ModsFolderSignature()
    {
        var hash = new HashCode();
        void Add(string dir, int depth)
        {
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                hash.Add(sub, StringComparer.Ordinal);
                var manifest = Path.Combine(sub, "manifest.json");
                if (File.Exists(manifest))
                {
                    hash.Add(File.GetLastWriteTimeUtc(manifest));
                    hash.Add(File.GetLastWriteTimeUtc(Path.Combine(sub, "content.json")));
                }
                else if (depth < 5) Add(sub, depth + 1);
            }
        }
        try { if (Directory.Exists(AppPaths.Mods)) Add(AppPaths.Mods, 0); }
        catch { return Guid.NewGuid().ToString(); }
        hash.Add(File.GetLastWriteTimeUtc(AppPaths.SmapiLatestLog));
        hash.Add(File.Exists(Path.Combine(AppPaths.SmapiInternal, "metadata.json")));
        return hash.ToHashCode().ToString();
    }

    private static List<InstalledModInfo> ReadInstalledMods()
    {
        AppPaths.EnsureDirectories();
        var mods = new List<InstalledModInfo>();
        if (!Directory.Exists(AppPaths.Mods)) return mods;

        var logUpdates = LogService.ParseModUpdatesFromLatestLog();

        ScanDirectory(AppPaths.Mods, parentDisabled: false, mods, logUpdates);

        ModCompatibility.Analyse(
            mods,
            KnownStatuses,
            File.Exists(AppPaths.SmapiLatestLog) ? ReadSkippedModsFromLatestLog() : new(),
            GetReplacedAssets,
            ModCompatibility.AssemblyVersion(Path.Combine(AppPaths.SmapiInternal, "StardewModdingAPI.dll"), "4.5.2"),
            ModCompatibility.AssemblyVersion(Path.Combine(AppPaths.GameFiles, "Stardew Valley.dll"), "1.6.15"));

        return mods
            .OrderByDescending(m => m.UniqueId.Equals("Cordless.ValleyDuo", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(m => !string.IsNullOrEmpty(m.AvailableUpdateVersion))
            .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<KnownModStatus>? _knownStatuses;

    /// <summary>SMAPI's own list of broken mods, which ships with the runtime.</summary>
    public static IReadOnlyList<KnownModStatus> KnownStatuses
    {
        get
        {
            if (_knownStatuses is { Count: > 0 } known) return known;
            return _knownStatuses = ModCompatibility.LoadKnownStatuses(Path.Combine(AppPaths.SmapiInternal, "metadata.json"));
        }
    }

    private static Dictionary<(string Name, string Version), string> ReadSkippedModsFromLatestLog()
    {
        try
        {
            using var fs = new FileStream(AppPaths.SmapiLatestLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sr = new StreamReader(fs);
            var lines = new List<string>();
            // SMAPI writes this list before the save loads, so the start of the log is enough.
            while (lines.Count < 6000 && sr.ReadLine() is { } line) lines.Add(line);
            return ModCompatibility.ReadSkippedMods(lines);
        }
        catch { return new(); }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime Stamp, HashSet<string> Assets)> ReplacedAssetsCache = new();

    private static HashSet<string> GetReplacedAssets(InstalledModInfo mod)
    {
        var stamp = File.GetLastWriteTimeUtc(Path.Combine(mod.FolderPath, "content.json"));
        var key = $"{mod.FolderPath}|{mod.Version}";
        if (ReplacedAssetsCache.TryGetValue(key, out var hit) && hit.Stamp == stamp) return hit.Assets;
        var assets = ModCompatibility.ReadReplacedAssets(mod.FolderPath);
        ReplacedAssetsCache[key] = (stamp, assets);
        return assets;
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

            var deps = new List<ModDependency>();
            if (TryGetPropertyCI(root, "Dependencies", out var depList) && depList.ValueKind == JsonValueKind.Array)
            {
                foreach (var d in depList.EnumerateArray())
                {
                    if (d.ValueKind != JsonValueKind.Object || GetString(d, "UniqueID") is not { } depUid || string.IsNullOrWhiteSpace(depUid)) continue;
                    bool isRequired = !TryGetPropertyCI(d, "IsRequired", out var ir) || !string.Equals(ir.ToString(), "false", StringComparison.OrdinalIgnoreCase);
                    deps.Add(new ModDependency(depUid.Trim(), GetString(d, "MinimumVersion"), isRequired));
                }
            }
            if (!string.IsNullOrWhiteSpace(contentPackFor))
            {
                deps.RemoveAll(d => d.UniqueId.Equals(contentPackFor, StringComparison.OrdinalIgnoreCase) && !d.Required);
                if (!deps.Any(d => d.UniqueId.Equals(contentPackFor, StringComparison.OrdinalIgnoreCase)))
                    deps.Insert(0, new ModDependency(contentPackFor, GetString(cpf, "MinimumVersion"), true));
            }
            var entryDll = GetString(root, "EntryDll");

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
                Dependencies = deps,
                MinimumApiVersion = GetString(root, "MinimumApiVersion"),
                MinimumGameVersion = GetString(root, "MinimumGameVersion"),
                EntryDllMissing = !string.IsNullOrWhiteSpace(entryDll) && !File.Exists(Path.Combine(folderPath, entryDll))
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
        if (!mod.IsEnabled) mod.FolderPath = TurnOnParentFolders(mod.FolderPath);
        var parent = Path.GetDirectoryName(mod.FolderPath)!;
        var name = Path.GetFileName(mod.FolderPath);

        string newName = mod.IsEnabled
            ? (name.StartsWith(".") ? name : "." + name)
            : name.TrimStart('.');

        var newPath = Path.Combine(parent, newName);
        if (string.Equals(mod.FolderPath, newPath, StringComparison.Ordinal))
        {
            mod.IsEnabled = !newName.StartsWith(".");
            return true;
        }
        // A second copy of the mod is in the way. It may hold other settings, so move it to the backups instead of deleting it.
        if (Directory.Exists(newPath))
            ModInstaller.MoveAside(newPath, AppPaths.ReplacedMods);

        Directory.Move(mod.FolderPath, newPath);
        mod.FolderPath = newPath;
        mod.FolderName = newName;
        mod.IsEnabled = !newName.StartsWith(".");
        return true;
    }

    /// <summary>
    /// A mod can also be off because a folder around it is. Turns those folders on, and turns the other mods in them off
    /// one by one so that nothing else changes. Returns where the mod is now.
    /// </summary>
    private static string TurnOnParentFolders(string modPath)
    {
        var inside = Path.GetRelativePath(AppPaths.Mods, modPath).Split(Path.DirectorySeparatorChar);
        int firstOff = Array.FindIndex(inside, 0, inside.Length - 1, part => part.StartsWith('.'));
        if (firstOff < 0 || inside[0] == "..") return modPath;

        string PathTo(int depth) => Path.Combine(AppPaths.Mods, Path.Combine(inside[..(depth + 1)]));
        for (int i = firstOff; i < inside.Length - 1; i++)
            if (inside[i].StartsWith('.') && Directory.Exists(Path.Combine(Path.GetDirectoryName(PathTo(i))!, inside[i].TrimStart('.'))))
                throw new IOException($"there are two folders called \"{inside[i].TrimStart('.')}\". Rename one of them first.");

        for (int i = firstOff; i < inside.Length - 1; i++)
            foreach (var other in Directory.GetDirectories(PathTo(i)))
            {
                var name = Path.GetFileName(other);
                if (name == inside[i + 1] || name.StartsWith('.') || ModInstaller.GetMods(other).Count == 0) continue;
                var off = Path.Combine(PathTo(i), "." + name);
                if (Directory.Exists(off)) ModInstaller.MoveAside(off, AppPaths.ReplacedMods);
                Directory.Move(other, off);
            }

        // From the inside out, so the paths of the outer folders stay right.
        for (int i = inside.Length - 2; i >= firstOff; i--)
        {
            if (!inside[i].StartsWith('.')) continue;
            Directory.Move(PathTo(i), Path.Combine(Path.GetDirectoryName(PathTo(i))!, inside[i].TrimStart('.')));
            inside[i] = inside[i].TrimStart('.');
        }
        return Path.Combine(AppPaths.Mods, Path.Combine(inside));
    }

    public static void DeleteMod(InstalledModInfo mod)
    {
        if (Directory.Exists(mod.FolderPath))
            Directory.Delete(mod.FolderPath, recursive: true);
    }

    /// <summary>
    /// Installs any mod archive (.zip, .7z, .rar, .tar.gz) cleanly into desktop/Mods/.
    /// Updates a mod in place wherever it is installed, and keeps its settings. See <see cref="ModInstaller"/>.
    /// </summary>
    public static async Task<List<string>> InstallModArchiveAsync(
        Stream archiveStream,
        string fileName,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
        => (await InstallModArchiveDetailedAsync(archiveStream, fileName, progress, ct)).Installed;

    /// <summary>Like <see cref="InstallModArchiveAsync"/>, but also returns notes the player should see.</summary>
    public static Task<ModInstallResult> InstallModArchiveDetailedAsync(
        Stream archiveStream,
        string fileName,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
        => Task.Run(() =>
        {
            AppPaths.EnsureDirectories();
            var work = NewWorkFolder();
            try
            {
                // A fixed name: the real one can hold characters that Android's storage refuses.
                var archive = Path.Combine(work, "download.bin");
                using (var fs = File.Create(archive))
                    archiveStream.CopyTo(fs);
                return ModInstaller.Install(archive, fileName, AppPaths.Mods, work, AppPaths.ReplacedMods, progress, ct);
            }
            finally { CloseWorkFolder(work); }
        }, ct);

    // ==================== Work folders ====================

    private const string WorkPrefix = "mod_stage_";
    private static readonly HashSet<string> WorkInUse = new();

    /// <summary>Makes an empty folder on the same storage as Mods, for putting a mod together before it is moved into place.</summary>
    internal static string NewWorkFolder()
    {
        var work = Path.Combine(AppPaths.Updates, WorkPrefix + Guid.NewGuid().ToString("N"));
        lock (WorkInUse) WorkInUse.Add(work);
        Directory.CreateDirectory(work);
        return work;
    }

    internal static void CloseWorkFolder(string work)
    {
        try { if (ModInstaller.RestoreUnfinishedSwaps(work)) Directory.Delete(work, true); } catch { }
        lock (WorkInUse) WorkInUse.Remove(work);
    }

    /// <summary>Repairs what an earlier run of the app left behind when it was closed in the middle of installing a mod.</summary>
    public static void CleanUpInterruptedInstalls()
    {
        if (!Directory.Exists(AppPaths.Updates)) return;
        foreach (var work in Directory.GetDirectories(AppPaths.Updates, WorkPrefix + "*"))
        {
            lock (WorkInUse) if (WorkInUse.Contains(work)) continue;
            CloseWorkFolder(work);
        }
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

    public static async Task<string?> GetNexusDownloadLinkAsync(int modId, int fileId, string apiKey, NxmLink? nxm = null, CancellationToken ct = default)
    {
        // Free accounts can only ask for a link with the one-time key from the website's "Mod manager download" button.
        var pass = nxm == null ? "" : $"?key={Uri.EscapeDataString(nxm.Key)}&expires={Uri.EscapeDataString(nxm.Expires)}";
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.nexusmods.com/v1/games/stardewvalley/mods/{modId}/files/{fileId}/download_link.json{pass}");
        req.Headers.Add("apikey", apiKey.Trim());
        using var resp = await Http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return null;

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
            return GetString(doc.RootElement[0], "URI");
        return null;
    }

    public static async Task<ModInstallResult> DownloadAndInstallFromUrlAsync(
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
            return await InstallModArchiveDetailedAsync(fs, fileName, progress, ct);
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
