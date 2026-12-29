using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ValleyDuo.Services;

public enum CloudSyncState
{
    InSync,
    CloudOnly,
    LocalOnly,
    CloudNewer,
    LocalNewer,
    /// <summary>The copies differ and neither is safely "newer": both changed since the last sync, or an older save was restored.</summary>
    Conflict
}

public sealed class CloudFileDescriptor
{
    public string FileName { get; set; } = "";
    public string PathPrefix { get; set; } = "";
    /// <summary>SHA-1 of the uncompressed file, or empty when Steam did not give one.</summary>
    public byte[] Sha1 { get; set; } = Array.Empty<byte>();
    public long SizeBytes { get; set; }
    public DateTimeOffset Timestamp { get; set; }

    public string FullPath =>
        // "%WinAppDataRoaming%" is followed directly by the path, without a slash.
        PathPrefix.Length == 0 || PathPrefix.EndsWith('/') || PathPrefix.EndsWith('%')
            ? PathPrefix + FileName
            : $"{PathPrefix}/{FileName}";

    public string BaseName => FullPath[(FullPath.LastIndexOf('/') + 1)..];

    public string DirectoryPath => FullPath.LastIndexOf('/') is var i and >= 0 ? FullPath[..i] : "";

    /// <summary>The save this file belongs to, or null when it is not directly inside a save folder.</summary>
    public string? SaveFolderName
    {
        get
        {
            // Canonical path: "%WinAppDataRoaming%StardewValley/Saves/<SaveFolder>/<File>"
            var parts = FullPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            int saves = Array.FindIndex(parts, p => p.Equals("Saves", StringComparison.OrdinalIgnoreCase));
            int slot = saves + 1; // 0 when there is no Saves folder: "<SaveFolder>/<File>"
            return parts.Length == slot + 2 && SaveFiles.IsSafeName(parts[slot]) && SaveFiles.IsSafeName(parts[slot + 1])
                && !parts[slot].Contains('%') ? parts[slot] : null;
        }
    }
}

public sealed class CloudSaveSlotStatus
{
    public string FolderName { get; set; } = "";
    public CloudSyncState State { get; set; }
    /// <summary>False when this app has never synced this save, so it can only go by the file dates.</summary>
    public bool SyncedBefore { get; set; }
    public DateTimeOffset? CloudTimestamp { get; set; }
    public DateTimeOffset? LocalTimestamp { get; set; }
    public long CloudTotalBytes { get; set; }
    public long LocalTotalBytes { get; set; }
    public List<CloudFileDescriptor> CloudFiles { get; set; } = new();

    /// <summary>Identifies this exact cloud copy, to notice when another device changes it.</summary>
    public string CloudVersion => string.Join("|", CloudFiles
        .OrderBy(f => f.FullPath, StringComparer.Ordinal)
        .Select(f => $"{f.FullPath}:{Convert.ToHexString(f.Sha1)}:{f.SizeBytes}:{f.Timestamp.ToUnixTimeSeconds()}"));

    public string StateLabel => State switch
    {
        CloudSyncState.InSync => "In Sync",
        CloudSyncState.CloudOnly => "Cloud Only",
        CloudSyncState.LocalOnly => "Local Only",
        CloudSyncState.CloudNewer => "Cloud Newer",
        CloudSyncState.LocalNewer => "Local Newer",
        CloudSyncState.Conflict => "Conflict",
        _ => "Unknown"
    };
}

public sealed record CloudUpload(string CloudPath, byte[] Data, byte[] Sha1, DateTimeOffset Timestamp);

/// <summary>The cloud itself. Steam in the app, an in-memory fake in the tests.</summary>
public interface ICloudStore : IDisposable
{
    Task<List<CloudFileDescriptor>> ListAsync(CancellationToken ct);
    /// <summary>Returns the bytes as sent, and the SHA-1 the server gives for the uncompressed file, if any.</summary>
    Task<(byte[] Raw, byte[] Sha1)> DownloadAsync(CloudFileDescriptor file, CancellationToken ct);
    Task UploadAsync(IReadOnlyList<CloudUpload> files, IProgress<string>? progress, CancellationToken ct);
}

/// <summary>
/// Compares, pulls and pushes saves. The rule throughout: whatever is about to be replaced, on the device or
/// in the cloud, is backed up first, and nothing is replaced by data that was not checked.
/// </summary>
public static class CloudSyncEngine
{
    public const string CanonicalPrefix = "%WinAppDataRoaming%StardewValley/Saves";

    // ==================== Compare ====================

    public static async Task<List<CloudSaveSlotStatus>> InspectAsync(ICloudStore store, string account, CancellationToken ct = default)
    {
        AppPaths.EnsureDirectories();
        SaveFiles.RecoverInterruptedSwaps();
        var cloud = GroupBySlot(await store.ListAsync(ct).ConfigureAwait(false));
        var record = SyncRecord.Load();

        var names = new HashSet<string>(cloud.Keys, StringComparer.OrdinalIgnoreCase);
        foreach (var dir in Directory.EnumerateDirectories(AppPaths.Saves))
            if (SaveFiles.HasFiles(dir)) names.Add(Path.GetFileName(dir));

        return names
            .Select(n => Compare(n, cloud.GetValueOrDefault(n) ?? new(), record, account))
            .OrderByDescending(r => r.CloudTimestamp ?? r.LocalTimestamp ?? DateTimeOffset.MinValue)
            .ToList();
    }

    private static CloudSaveSlotStatus Compare(string slot, List<CloudFileDescriptor> cloudFiles, SyncRecord record, string account)
    {
        var dir = SaveFiles.SlotPath(slot);
        var localFiles = LocalFiles(dir);
        var lastSynced = record.Get(account, slot);
        var status = new CloudSaveSlotStatus
        {
            FolderName = slot,
            SyncedBefore = lastSynced != null,
            CloudFiles = cloudFiles,
            CloudTimestamp = cloudFiles.Count > 0 ? cloudFiles.Max(f => f.Timestamp) : null,
            LocalTimestamp = localFiles.Count > 0 ? localFiles.Max(LocalTime) : null,
            CloudTotalBytes = cloudFiles.Sum(f => f.SizeBytes),
            LocalTotalBytes = localFiles.Sum(f => new FileInfo(f).Length)
        };

        if (localFiles.Count == 0) status.State = CloudSyncState.CloudOnly;
        else if (cloudFiles.Count == 0) status.State = CloudSyncState.LocalOnly;
        else
        {
            var local = Fingerprint(slot, name =>
                File.Exists(Path.Combine(dir, name)) ? SHA1.HashData(File.ReadAllBytes(Path.Combine(dir, name))) : null);
            status.State = Decide(local, CloudFingerprint(slot, cloudFiles), lastSynced,
                status.LocalTimestamp!.Value, status.CloudTimestamp!.Value);
        }
        return status;
    }

    /// <param name="cloud">Null when Steam did not give checksums, which leaves only the dates to go by.</param>
    /// <param name="lastSynced">What both sides held after the last sync, or null when there was none.</param>
    public static CloudSyncState Decide(string local, string? cloud, string? lastSynced, DateTimeOffset localTime, DateTimeOffset cloudTime)
    {
        var lead = cloudTime - localTime;
        if (cloud == null && lead.Duration() <= TimeSpan.FromSeconds(120)) return CloudSyncState.InSync;
        if (local == cloud) return CloudSyncState.InSync;

        var byDate = lead > TimeSpan.Zero ? CloudSyncState.CloudNewer
            : lead < TimeSpan.Zero ? CloudSyncState.LocalNewer
            : CloudSyncState.Conflict;
        if (cloud == null || lastSynced == null) return byDate;

        // Only one side moved on since the last sync, and its date agrees: that side is newer.
        // Otherwise both have progress the other lacks, or someone went back to an older save.
        if (local == lastSynced && byDate == CloudSyncState.CloudNewer) return byDate;
        if (cloud == lastSynced && byDate == CloudSyncState.LocalNewer) return byDate;
        return CloudSyncState.Conflict;
    }

    // ==================== Pull ====================

    /// <summary>Replaces the local save with the cloud copy the person confirmed. Returns the path of the safety backup, if one was needed.</summary>
    public static async Task<string?> PullAsync(ICloudStore store, string account, CloudSaveSlotStatus confirmed,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var slot = confirmed.FolderName;
        await SaveFiles.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            AppPaths.EnsureDirectories();
            SaveFiles.RecoverInterruptedSwaps();
            var files = await ListConfirmedAsync(store, confirmed, ct).ConfigureAwait(false);
            if (files.Count == 0) throw new InvalidOperationException($"'{slot}' is not in Steam Cloud.");

            var live = SaveFiles.SlotPath(slot);
            var staged = SaveFiles.NewStagingFolder(slot);
            await DownloadToAsync(store, files, staged, "Downloading", progress, ct).ConfigureAwait(false);
            SaveFiles.Validate(staged, slot);

            // Keep files that only exist here, such as data a mod stores beside the save.
            foreach (var file in LocalFiles(live))
            {
                var target = Path.Combine(staged, Path.GetFileName(file));
                if (!File.Exists(target)) File.Copy(file, target);
            }

            progress?.Report("Backing up the save on this device...");
            var backup = SaveFiles.WriteBackup($"pre-cloud-pull-{slot}", new[] { (slot, live) });
            SaveFiles.Install(staged, slot);
            SyncRecord.Update(account, slot, CloudFingerprint(slot, files));
            return backup;
        }
        finally
        {
            SaveFiles.ClearStaging();
            SaveFiles.Gate.Release();
        }
    }

    // ==================== Push ====================

    /// <summary>Uploads the local save over the cloud copy the person confirmed. Returns the path of the backup of that copy, if there was one.</summary>
    public static async Task<string?> PushAsync(ICloudStore store, string account, CloudSaveSlotStatus confirmed,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var slot = confirmed.FolderName;
        await SaveFiles.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            AppPaths.EnsureDirectories();
            SaveFiles.RecoverInterruptedSwaps();
            var local = ReadStableSnapshot(slot);
            var existing = await ListConfirmedAsync(store, confirmed, ct).ConfigureAwait(false);

            // The PC game only looks in the canonical folder, so never upload to any other.
            var folder = existing.FirstOrDefault(IsCanonical)?.DirectoryPath ?? $"{CanonicalPrefix}/{slot}";
            var uploads = local
                .Where(f => !existing.Any(e => IsCanonical(e) && SameName(e.BaseName, f.Name) && e.Sha1.AsSpan().SequenceEqual(f.Sha1)))
                // SaveGameInfo last: it is what the game lists, so it should not get ahead of the save itself.
                .OrderBy(f => SameName(f.Name, SaveFiles.InfoFileName))
                .Select(f => new CloudUpload(
                    $"{folder}/{existing.FirstOrDefault(e => IsCanonical(e) && SameName(e.BaseName, f.Name))?.BaseName ?? f.Name}",
                    f.Data, f.Sha1, f.Time))
                .ToList();

            string? backup = null;
            if (uploads.Count > 0)
            {
                if (existing.Count > 0)
                {
                    var staged = SaveFiles.NewStagingFolder(slot);
                    try
                    {
                        await DownloadToAsync(store, existing, staged, "Backing up the cloud copy", progress, ct).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        throw new IOException($"The save in Steam Cloud could not be backed up, so nothing was uploaded. {ex.Message}", ex);
                    }
                    backup = SaveFiles.WriteBackup($"pre-cloud-push-{slot}", new[] { (slot, staged) });
                }

                await store.UploadAsync(uploads, progress, ct).ConfigureAwait(false);

                progress?.Report("Checking the upload...");
                var after = await store.ListAsync(ct).ConfigureAwait(false);
                foreach (var u in uploads)
                {
                    var stored = after.FirstOrDefault(f => SameName(f.FullPath, u.CloudPath));
                    if (stored == null || (stored.Sha1.Length > 0 && !stored.Sha1.AsSpan().SequenceEqual(u.Sha1)))
                        throw new IOException($"Steam Cloud did not keep '{Path.GetFileName(u.CloudPath)}'. Your save on this device is unchanged. Please push again.");
                }
            }

            SyncRecord.Update(account, slot, Fingerprint(slot, name => local.FirstOrDefault(f => SameName(f.Name, name))?.Sha1));
            return backup;
        }
        finally
        {
            SaveFiles.ClearStaging();
            SaveFiles.Gate.Release();
        }
    }

    // ==================== Helpers ====================

    private sealed record LocalFile(string Name, byte[] Data, byte[] Sha1, DateTimeOffset Time);

    /// <summary>Reads the save into memory, and refuses if it is damaged or the game wrote to it meanwhile.</summary>
    private static List<LocalFile> ReadStableSnapshot(string slot)
    {
        var paths = LocalFiles(SaveFiles.SlotPath(slot));
        var before = paths.Select(p => (LocalTime(p), new FileInfo(p).Length)).ToList();
        var files = paths.Select(p =>
        {
            var data = File.ReadAllBytes(p);
            return new LocalFile(Path.GetFileName(p), data, SHA1.HashData(data), LocalTime(p));
        }).ToList();
        if (!before.SequenceEqual(paths.Select(p => (LocalTime(p), new FileInfo(p).Length))))
            throw new IOException("The game is saving right now. Please try again in a moment.");

        foreach (var name in new[] { slot, SaveFiles.InfoFileName })
        {
            var file = files.FirstOrDefault(f => SameName(f.Name, name))
                ?? throw new InvalidDataException($"The save '{slot}' is incomplete: '{name}' is missing. Nothing was uploaded.");
            SaveFiles.ValidateContent(new MemoryStream(file.Data), slot, name);
        }
        return files;
    }

    /// <summary>Lists the save again and stops if it is no longer the copy the person said yes to.</summary>
    private static async Task<List<CloudFileDescriptor>> ListConfirmedAsync(ICloudStore store, CloudSaveSlotStatus confirmed, CancellationToken ct)
    {
        var files = GroupBySlot(await store.ListAsync(ct).ConfigureAwait(false)).GetValueOrDefault(confirmed.FolderName) ?? new();
        if (new CloudSaveSlotStatus { CloudFiles = files }.CloudVersion != confirmed.CloudVersion)
            throw new InvalidOperationException("The save in Steam Cloud changed since you checked it, so nothing was replaced. Check Steam Cloud and try again.");
        return files;
    }

    private static async Task DownloadToAsync(ICloudStore store, List<CloudFileDescriptor> files, string dir, string verb,
        IProgress<string>? progress, CancellationToken ct)
    {
        for (int i = 0; i < files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var file = files[i];
            progress?.Report($"{verb} {i + 1}/{files.Count}: {file.BaseName}...");
            var (raw, sha) = await store.DownloadAsync(file, ct).ConfigureAwait(false);
            var path = Path.Combine(dir, file.BaseName);
            await File.WriteAllBytesAsync(path, Decode(raw, file.Sha1.Length > 0 ? file.Sha1 : sha, file.BaseName), ct).ConfigureAwait(false);
            try { File.SetLastWriteTimeUtc(path, file.Timestamp.UtcDateTime); } catch { }
        }
    }

    /// <summary>Unpacks a download if it is packed, and throws unless the result matches the expected SHA-1.</summary>
    public static byte[] Decode(byte[] raw, byte[] expectedSha1, string name)
    {
        bool Matches(byte[] data) => SHA1.HashData(data).AsSpan().SequenceEqual(expectedSha1);
        if (expectedSha1.Length > 0 && Matches(raw)) return raw;
        byte[] unpacked;
        try { unpacked = Unpack(raw); }
        catch (InvalidDataException ex) { throw new InvalidDataException($"'{name}' arrived damaged from Steam Cloud. Nothing was replaced.", ex); }
        if (expectedSha1.Length > 0 && !Matches(unpacked))
            throw new InvalidDataException($"'{name}' arrived damaged from Steam Cloud. Nothing was replaced.");
        return unpacked;
    }

    private static byte[] Unpack(byte[] raw)
    {
        using var input = new MemoryStream(raw);
        using var output = new MemoryStream();
        if (raw is [0x1F, 0x8B, ..])
        {
            using var gz = new GZipStream(input, CompressionMode.Decompress);
            gz.CopyTo(output);
        }
        else if (raw is [0x50, 0x4B, 0x03, 0x04, ..])
        {
            using var zip = new ZipArchive(input, ZipArchiveMode.Read);
            using var entry = zip.Entries[0].Open();
            entry.CopyTo(output);
        }
        else return raw;
        return output.ToArray();
    }

    /// <summary>One cloud folder per save. If a save is in several, the one the PC game uses wins, then the latest.</summary>
    private static Dictionary<string, List<CloudFileDescriptor>> GroupBySlot(List<CloudFileDescriptor> files) =>
        files.Where(f => f.SaveFolderName != null && SaveFiles.IsSyncedFile(f.BaseName))
            .GroupBy(f => f.SaveFolderName!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.GroupBy(f => f.DirectoryPath, StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(d => IsCanonical(d.First()))
                    .ThenByDescending(d => d.Max(f => f.Timestamp))
                    .First()
                    .GroupBy(f => f.BaseName, StringComparer.OrdinalIgnoreCase)
                    .Select(d => d.MaxBy(f => f.Timestamp)!)
                    .ToList(),
                StringComparer.OrdinalIgnoreCase);

    private static bool IsCanonical(CloudFileDescriptor f) =>
        f.FullPath.StartsWith("%WinAppDataRoaming%", StringComparison.OrdinalIgnoreCase);

    private static bool SameName(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    private static List<string> LocalFiles(string dir) => Directory.Exists(dir)
        ? Directory.GetFiles(dir).Where(f => SaveFiles.IsSyncedFile(Path.GetFileName(f))).ToList()
        : new();

    private static DateTimeOffset LocalTime(string path) => new(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);

    /// <summary>The two files that make up the save. Extra files a mod adds do not count as a difference.</summary>
    private static string Fingerprint(string slot, Func<string, byte[]?> sha1Of) =>
        string.Join("|", new[] { slot, SaveFiles.InfoFileName }.Select(n => Convert.ToHexString(sha1Of(n) ?? Array.Empty<byte>())));

    private static string? CloudFingerprint(string slot, List<CloudFileDescriptor> files) =>
        files.Any(f => f.Sha1.Length != 20) ? null
            : Fingerprint(slot, n => files.FirstOrDefault(f => SameName(f.BaseName, n))?.Sha1);
}

/// <summary>Remembers what each save looked like when both sides last matched. That is what makes a conflict visible.</summary>
public sealed class SyncRecord
{
    public Dictionary<string, string> LastSynced { get; set; } = new();

    private static string FilePath => Path.Combine(AppPaths.SteamState, "cloud-sync.json");
    private static string Key(string account, string slot) => $"{account}/{slot}".ToLowerInvariant();

    public string? Get(string account, string slot) => LastSynced.GetValueOrDefault(Key(account, slot));

    public static SyncRecord Load()
    {
        try { return JsonSerializer.Deserialize<SyncRecord>(File.ReadAllText(FilePath)) ?? new(); }
        catch { return new(); } // Missing or unreadable: saves count as never synced, which only adds warnings.
    }

    /// <summary>Never fails the sync that just succeeded. A null fingerprint forgets the save.</summary>
    public static void Update(string account, string slot, string? fingerprint)
    {
        try
        {
            var record = Load();
            if (fingerprint == null) record.LastSynced.Remove(Key(account, slot));
            else record.LastSynced[Key(account, slot)] = fingerprint;
            Directory.CreateDirectory(AppPaths.SteamState);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(record));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch { }
    }
}
