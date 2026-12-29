using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using SteamKit2;
using SteamKit2.Internal;

namespace ValleyDuo.Services;

public enum CloudSyncState
{
    InSync,
    CloudOnly,
    LocalOnly,
    CloudNewer,
    LocalNewer
}

public sealed class CloudFileDescriptor
{
    public string FileName { get; set; } = "";
    public string PathPrefix { get; set; } = "";
    public byte[] Sha1 { get; set; } = Array.Empty<byte>();
    public long SizeBytes { get; set; }
    public DateTimeOffset Timestamp { get; set; }

    public string FullPath
    {
        get
        {
            if (string.IsNullOrEmpty(PathPrefix)) return FileName;
            return PathPrefix.EndsWith("/") ? $"{PathPrefix}{FileName}" : $"{PathPrefix}/{FileName}";
        }
    }

    public string BaseName
    {
        get
        {
            var norm = FileName.Replace('\\', '/');
            int slash = norm.LastIndexOf('/');
            return slash >= 0 ? norm.Substring(slash + 1) : norm;
        }
    }

    public string? SaveFolderName
    {
        get
        {
            var parts = FullPath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            // Canonical path: "%WinAppDataRoaming%StardewValley/Saves/<SaveFolder>/<File>"
            return parts.Length >= 2 ? parts[^2] : null;
        }
    }
}

public sealed class CloudSaveSlotStatus
{
    public string FolderName { get; set; } = "";
    public CloudSyncState State { get; set; }
    public DateTimeOffset? CloudTimestamp { get; set; }
    public DateTimeOffset? LocalTimestamp { get; set; }
    public long CloudTotalBytes { get; set; }
    public long LocalTotalBytes { get; set; }
    public List<CloudFileDescriptor> CloudFiles { get; set; } = new();
    public string StateLabel => State switch
    {
        CloudSyncState.InSync => "In Sync",
        CloudSyncState.CloudOnly => "Cloud Only",
        CloudSyncState.LocalOnly => "Local Only",
        CloudSyncState.CloudNewer => "Cloud Newer",
        CloudSyncState.LocalNewer => "Local Newer",
        _ => "Unknown"
    };
}

/// <summary>
/// Full Stardew Valley (AppID 413150) Steam Cloud Save Sync using SteamKit2 CCloud Auto-Cloud protocol:
/// - Enumerates via Cloud.GetAppFileChangelist#1 (preserving exact %WinAppDataRoaming%StardewValley/Saves/ prefixes!)
/// - SHA-1 comparison + timestamp conflict detection
/// - Pull with automatic pre-overwrite ZIP backup and GZip/ZIP decompression for SDV 1.6+ XML saves
/// - Delta Push preserving canonical %WinAppDataRoaming%StardewValley/Saves/<Folder>/<File> paths so PC & Steam Deck see saves immediately!
/// </summary>
public static class SteamCloudSyncService
{
    private const uint StardewAppId = 413150;
    private const string CanonicalPrefix = "%WinAppDataRoaming%StardewValley/Saves";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    public static bool HasSavedSteamSession => SteamAuthService.IsSignedIn;

    private sealed class CloudSession : IDisposable
    {
        public SteamClient Client { get; }
        public SteamUnifiedMessages Unified { get; }
        private readonly CancellationTokenSource _pumpCts;
        private readonly Task _pumpTask;

        private CloudSession(SteamClient client, SteamUnifiedMessages unified, Task pumpTask, CancellationTokenSource pumpCts)
        {
            Client = client;
            Unified = unified;
            _pumpTask = pumpTask;
            _pumpCts = pumpCts;
        }

        public async Task<TResult> SendCloudAsync<TRequest, TResult>(string method, TRequest request)
            where TRequest : ProtoBuf.IExtensible, new()
            where TResult : ProtoBuf.IExtensible, new()
        {
            var job = Unified.SendMessage<TRequest, TResult>($"Cloud.{method}#1", request);
            var response = await job.ToTask().ConfigureAwait(false);
            if (response.Result != EResult.OK)
                throw new InvalidOperationException($"Cloud.{method} failed: {response.Result}");
            return response.Body;
        }

        public static async Task<CloudSession> ConnectAndLogOnAsync(CancellationToken ct)
        {
            if (!SteamAuthService.IsSignedIn)
                throw new InvalidOperationException("Please sign in with Steam first.");

            var cfg = ConfigManager.Current;
            var steamCfg = SteamConfiguration.Create(b => b.WithProtocolTypes(ProtocolTypes.WebSocket));
            var client = new SteamClient(steamCfg);
            var callbacks = new CallbackManager(client);
            var steamUser = client.GetHandler<SteamUser>()!;
            var unified = client.GetHandler<SteamUnifiedMessages>()!;

            var connectedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var loggedOnTcs = new TaskCompletionSource<SteamUser.LoggedOnCallback>(TaskCreationOptions.RunContinuationsAsynchronously);

            callbacks.Subscribe<SteamClient.ConnectedCallback>(_ => connectedTcs.TrySetResult(true));
            callbacks.Subscribe<SteamClient.DisconnectedCallback>(_ =>
            {
                if (!connectedTcs.Task.IsCompleted)
                    connectedTcs.TrySetException(new Exception("Disconnected from Steam."));
            });
            callbacks.Subscribe<SteamUser.LoggedOnCallback>(cb => loggedOnTcs.TrySetResult(cb));

            var pumpCts = new CancellationTokenSource();
            var pumpTask = Task.Run(() =>
            {
                while (!pumpCts.Token.IsCancellationRequested)
                    callbacks.RunWaitCallbacks(TimeSpan.FromMilliseconds(100));
            }, pumpCts.Token);

            try
            {
                client.Connect();
                await connectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(20), ct);

                steamUser.LogOn(new SteamUser.LogOnDetails
                {
                    Username = cfg.SteamAccountName,
                    AccessToken = cfg.SteamRefreshToken,
                    ShouldRememberPassword = true
                });

                var logon = await loggedOnTcs.Task.WaitAsync(TimeSpan.FromSeconds(25), ct);
                if (logon.Result != EResult.OK)
                    throw new Exception($"Steam sign-in failed ({logon.Result}). Please re-authenticate in Settings.");

                return new CloudSession(client, unified, pumpTask, pumpCts);
            }
            catch
            {
                pumpCts.Cancel();
                try { client.Disconnect(); } catch { }
                try { await pumpTask; } catch { }
                throw;
            }
        }

        public async Task<List<CloudFileDescriptor>> ListCloudFilesAsync(CancellationToken ct)
        {
            var results = new List<CloudFileDescriptor>();
            try
            {
                var body = await SendCloudAsync<CCloud_GetAppFileChangelist_Request, CCloud_GetAppFileChangelist_Response>(
                    "GetAppFileChangelist",
                    new CCloud_GetAppFileChangelist_Request
                    {
                        appid = StardewAppId,
                        synced_change_number = 0
                    });

                var prefixes = body.path_prefixes ?? new List<string>();
                foreach (var f in body.files ?? Enumerable.Empty<CCloud_AppFileInfo>())
                {
                    // Skip deleted/forgotten entries
                    if (f.persist_state != ECloudStoragePersistState.k_ECloudStoragePersistStatePersisted)
                        continue;

                    string prefix = (int)f.path_prefix_index < prefixes.Count
                        ? prefixes[(int)f.path_prefix_index]
                        : "";

                    results.Add(new CloudFileDescriptor
                    {
                        FileName = (f.file_name ?? "").Replace('\\', '/'),
                        PathPrefix = prefix.Replace('\\', '/'),
                        Sha1 = f.sha_file ?? Array.Empty<byte>(),
                        SizeBytes = f.raw_file_size,
                        Timestamp = DateTimeOffset.FromUnixTimeSeconds((long)f.time_stamp)
                    });
                }
            }
            catch
            {
                // Fallback to EnumerateUserFiles if GetAppFileChangelist is unavailable
                uint startIndex = 0;
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    var body = await SendCloudAsync<CCloud_EnumerateUserFiles_Request, CCloud_EnumerateUserFiles_Response>(
                        "EnumerateUserFiles",
                        new CCloud_EnumerateUserFiles_Request
                        {
                            appid = StardewAppId,
                            start_index = startIndex,
                            count = 500
                        });
                    if (body.files == null || body.files.Count == 0) break;
                    foreach (var f in body.files)
                    {
                        results.Add(new CloudFileDescriptor
                        {
                            FileName = (f.filename ?? "").Replace('\\', '/'),
                            PathPrefix = "",
                            Sha1 = Array.Empty<byte>(),
                            SizeBytes = f.file_size,
                            Timestamp = DateTimeOffset.FromUnixTimeSeconds((long)f.timestamp)
                        });
                    }
                    startIndex += (uint)body.files.Count;
                    if (body.files.Count < 500) break;
                }
            }

            return results;
        }

        public void Dispose()
        {
            _pumpCts.Cancel();
            try { Client.Disconnect(); } catch { }
            try { _pumpTask.Wait(1500); } catch { }
            _pumpCts.Dispose();
        }
    }

    public static async Task<List<CloudSaveSlotStatus>> InspectCloudSavesAsync(CancellationToken ct = default)
    {
        AppPaths.EnsureDirectories();
        using var session = await CloudSession.ConnectAndLogOnAsync(ct);
        var allCloudFiles = await session.ListCloudFilesAsync(ct);

        // Group by save folder name & deduplicate preferring canonical %WinAppDataRoaming% prefix
        var cloudBySlot = allCloudFiles
            .Where(f => !string.IsNullOrWhiteSpace(f.SaveFolderName)
                && !f.SaveFolderName!.Equals("Saves", StringComparison.OrdinalIgnoreCase)
                && !f.SaveFolderName!.Equals("StardewValley", StringComparison.OrdinalIgnoreCase))
            .GroupBy(f => f.SaveFolderName!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.GroupBy(x => x.BaseName, StringComparer.OrdinalIgnoreCase)
                    .Select(dupes => dupes.FirstOrDefault(d => d.FullPath.Contains("%WinAppDataRoaming%", StringComparison.OrdinalIgnoreCase))
                                     ?? dupes.OrderByDescending(d => d.Timestamp).First())
                    .ToList(),
                StringComparer.OrdinalIgnoreCase);

        var localSlots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(AppPaths.Saves))
        {
            foreach (var dir in Directory.EnumerateDirectories(AppPaths.Saves))
                localSlots[Path.GetFileName(dir)] = dir;
        }

        var allSlotNames = new HashSet<string>(cloudBySlot.Keys, StringComparer.OrdinalIgnoreCase);
        foreach (var l in localSlots.Keys) allSlotNames.Add(l);

        var results = new List<CloudSaveSlotStatus>();
        foreach (var slot in allSlotNames.OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
        {
            bool hasCloud = cloudBySlot.TryGetValue(slot, out var cFiles) && cFiles.Count > 0;
            bool hasLocal = localSlots.TryGetValue(slot, out var localDir) && Directory.Exists(localDir);

            DateTimeOffset? cloudTs = hasCloud ? cFiles!.Max(x => x.Timestamp) : null;
            long cloudBytes = hasCloud ? cFiles!.Sum(x => x.SizeBytes) : 0;

            DateTimeOffset? localTs = null;
            long localBytes = 0;
            bool shaExactMatch = false;

            if (hasLocal)
            {
                var lFiles = Directory.GetFiles(localDir!, "*", SearchOption.TopDirectoryOnly)
                    .Where(f => !Path.GetFileName(f).EndsWith("_old", StringComparison.OrdinalIgnoreCase))
                    .ToArray();

                if (lFiles.Length > 0)
                {
                    localTs = lFiles.Select(f => new DateTimeOffset(File.GetLastWriteTimeUtc(f), TimeSpan.Zero)).Max();
                    localBytes = lFiles.Sum(f => new FileInfo(f).Length);

                    // Check exact SHA-1 match against cloud SaveGameInfo + main save file
                    if (hasCloud && cFiles!.All(cf => cf.Sha1.Length == 20))
                    {
                        var localByBase = lFiles.ToDictionary(Path.GetFileName, f => f, StringComparer.OrdinalIgnoreCase);
                        shaExactMatch = cFiles!.All(cf =>
                            localByBase.TryGetValue(cf.BaseName, out var lp) &&
                            SHA1.HashData(File.ReadAllBytes(lp)).SequenceEqual(cf.Sha1));
                    }
                }
            }

            CloudSyncState state;
            if (hasCloud && !hasLocal) state = CloudSyncState.CloudOnly;
            else if (!hasCloud && hasLocal) state = CloudSyncState.LocalOnly;
            else if (shaExactMatch) state = CloudSyncState.InSync;
            else if (cloudTs.HasValue && localTs.HasValue)
            {
                var diff = (cloudTs.Value - localTs.Value).TotalSeconds;
                if (Math.Abs(diff) <= 120) state = CloudSyncState.InSync;
                else if (diff > 0) state = CloudSyncState.CloudNewer;
                else state = CloudSyncState.LocalNewer;
            }
            else state = CloudSyncState.InSync;

            results.Add(new CloudSaveSlotStatus
            {
                FolderName = slot,
                State = state,
                CloudTimestamp = cloudTs,
                LocalTimestamp = localTs,
                CloudTotalBytes = cloudBytes,
                LocalTotalBytes = localBytes,
                CloudFiles = hasCloud ? cFiles! : new()
            });
        }

        return results.OrderByDescending(r => r.CloudTimestamp ?? r.LocalTimestamp ?? DateTimeOffset.MinValue).ToList();
    }

    public static async Task PullSaveFromCloudAsync(
        CloudSaveSlotStatus slot,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        AppPaths.EnsureDirectories();

        var localDir = Path.Combine(AppPaths.Saves, slot.FolderName);
        if (Directory.Exists(localDir))
        {
            progress?.Report($"Creating safety backup of local {slot.FolderName}...");
            var backupPath = Path.Combine(AppPaths.Backups, $"pre-cloud-pull-{slot.FolderName}-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
            ZipFile.CreateFromDirectory(localDir, backupPath, CompressionLevel.Fastest, includeBaseDirectory: true);
        }

        using var session = await CloudSession.ConnectAndLogOnAsync(ct);
        Directory.CreateDirectory(localDir);

        int idx = 0;
        foreach (var cf in slot.CloudFiles)
        {
            ct.ThrowIfCancellationRequested();
            idx++;
            progress?.Report($"Pulling {idx}/{slot.CloudFiles.Count}: {cf.BaseName}...");

            var body = await session.SendCloudAsync<CCloud_ClientFileDownload_Request, CCloud_ClientFileDownload_Response>(
                "ClientFileDownload",
                new CCloud_ClientFileDownload_Request
                {
                    appid = StardewAppId,
                    filename = cf.FullPath
                });
            if (string.IsNullOrWhiteSpace(body.url_host)) continue;

            var scheme = body.use_https ? "https" : "http";
            var url = $"{scheme}://{body.url_host}{body.url_path}";

            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            foreach (var h in body.request_headers)
                req.Headers.TryAddWithoutValidation(h.name, h.value);

            using var httpResp = await Http.SendAsync(req, ct);
            httpResp.EnsureSuccessStatusCode();
            var data = await httpResp.Content.ReadAsByteArrayAsync(ct);

            data = DecompressIfNeeded(data);

            var destPath = Path.Combine(localDir, cf.BaseName);
            await File.WriteAllBytesAsync(destPath, data, ct);

            try { File.SetLastWriteTimeUtc(destPath, cf.Timestamp.UtcDateTime); } catch { }
        }

        progress?.Report($"Pulled '{slot.FolderName}' from Steam Cloud!");
    }

    public static async Task PushSaveToCloudAsync(
        string folderName,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var localDir = Path.Combine(AppPaths.Saves, folderName);
        if (!Directory.Exists(localDir))
            throw new DirectoryNotFoundException($"Local save folder '{folderName}' not found.");

        var localFiles = Directory.GetFiles(localDir, "*", SearchOption.TopDirectoryOnly)
            .Where(f => !Path.GetFileName(f).EndsWith("_old", StringComparison.OrdinalIgnoreCase)
                     && !Path.GetFileName(f).StartsWith(".", StringComparison.Ordinal))
            .ToList();

        if (localFiles.Count == 0)
            throw new InvalidOperationException("No save files found inside this folder.");

        using var session = await CloudSession.ConnectAndLogOnAsync(ct);
        var existingAll = await session.ListCloudFilesAsync(ct);

        // Match Cinderbox-Companion's CloudUploadPlan: preserve canonical %WinAppDataRoaming%StardewValley/Saves/<Folder>/<File>
        var existingInSlot = existingAll
            .Where(f => string.Equals(f.SaveFolderName, folderName, StringComparison.OrdinalIgnoreCase))
            .GroupBy(f => f.BaseName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.FirstOrDefault(x => x.FullPath.Contains("%WinAppDataRoaming%", StringComparison.OrdinalIgnoreCase)) ?? g.First(),
                StringComparer.OrdinalIgnoreCase);

        var targetDirectory = existingInSlot.Values
            .FirstOrDefault(x => x.FullPath.Contains("%WinAppDataRoaming%", StringComparison.OrdinalIgnoreCase))
            ?.FullPath is string canonPath && canonPath.Contains('/')
                ? canonPath.Substring(0, canonPath.LastIndexOf('/'))
                : $"{CanonicalPrefix}/{folderName}";

        var uploadPlan = new List<(string LocalPath, string CloudFullPath, byte[] Data, byte[] Sha1)>();
        foreach (var filePath in localFiles)
        {
            var baseName = Path.GetFileName(filePath);
            var bytes = await File.ReadAllBytesAsync(filePath, ct);
            var sha = SHA1.HashData(bytes);

            if (existingInSlot.TryGetValue(baseName, out var remote) && remote.Sha1.SequenceEqual(sha))
                continue; // Already identical on Steam Cloud!

            var cloudFullPath = remote?.FullPath ?? $"{targetDirectory}/{baseName}";
            uploadPlan.Add((filePath, cloudFullPath, bytes, sha));
        }

        if (uploadPlan.Count == 0)
        {
            progress?.Report($"'{folderName}' is already up to date on Steam Cloud!");
            return;
        }

        ulong batchId = 0;
        var batchReq = new CCloud_BeginAppUploadBatch_Request
        {
            appid = StardewAppId,
            machine_name = "ValleyDuo-Android"
        };
        foreach (var item in uploadPlan)
            batchReq.files_to_upload.Add(item.CloudFullPath);

        var batchResp = await session.SendCloudAsync<CCloud_BeginAppUploadBatch_Request, CCloud_BeginAppUploadBatch_Response>(
            "BeginAppUploadBatch", batchReq);
        batchId = batchResp.batch_id;

        bool batchOk = false;
        try
        {
            int idx = 0;
            foreach (var (localPath, cloudFullPath, bytes, sha1) in uploadPlan)
            {
                ct.ThrowIfCancellationRequested();
                idx++;
                progress?.Report($"Pushing {idx}/{uploadPlan.Count}: {Path.GetFileName(localPath)}...");

                var ts = (ulong)new DateTimeOffset(File.GetLastWriteTimeUtc(localPath), TimeSpan.Zero).ToUnixTimeSeconds();
                var beginReq = new CCloud_ClientBeginFileUpload_Request
                {
                    appid = StardewAppId,
                    filename = cloudFullPath,
                    file_size = (uint)bytes.Length,
                    raw_file_size = (uint)bytes.Length,
                    file_sha = sha1,
                    time_stamp = ts,
                    can_encrypt = false,
                    is_shared_file = false,
                    upload_batch_id = batchId
                };

                CCloud_ClientBeginFileUpload_Response beginBody;
                try
                {
                    beginBody = await session.SendCloudAsync<CCloud_ClientBeginFileUpload_Request, CCloud_ClientBeginFileUpload_Response>(
                        "ClientBeginFileUpload", beginReq);
                }
                catch (InvalidOperationException ex) when (ex.Message.Contains("DuplicateRequest", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                bool fileOk = false;
                try
                {
                    foreach (var block in beginBody.block_requests)
                    {
                        var scheme = block.use_https ? "https" : "http";
                        var url = $"{scheme}://{block.url_host}{block.url_path}";
                        var method = block.http_method == 2 ? HttpMethod.Post : HttpMethod.Put;

                        byte[] payload = block.explicit_body_data?.Length > 0
                            ? block.explicit_body_data
                            : bytes[(int)block.block_offset..((int)block.block_offset + (int)block.block_length)];

                        using var req = new HttpRequestMessage(method, url)
                        {
                            Content = new ByteArrayContent(payload)
                        };
                        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                        req.Content.Headers.ContentLength = payload.Length;
                        foreach (var h in block.request_headers)
                            req.Headers.TryAddWithoutValidation(h.name, h.value);

                        using var httpResp = await Http.SendAsync(req, ct);
                        httpResp.EnsureSuccessStatusCode();
                    }
                    fileOk = true;
                }
                finally
                {
                    await session.SendCloudAsync<CCloud_ClientCommitFileUpload_Request, CCloud_ClientCommitFileUpload_Response>(
                        "ClientCommitFileUpload",
                        new CCloud_ClientCommitFileUpload_Request
                        {
                            transfer_succeeded = fileOk,
                            appid = StardewAppId,
                            file_sha = sha1,
                            filename = cloudFullPath
                        });
                }
            }

            batchOk = true;
            progress?.Report($"Pushed '{folderName}' ({uploadPlan.Count} changed file(s)) to Steam Cloud!");
        }
        finally
        {
            if (batchId != 0)
            {
                try
                {
                    await session.SendCloudAsync<CCloud_CompleteAppUploadBatch_Request, CCloud_CompleteAppUploadBatch_Response>(
                        "CompleteAppUploadBatchBlocking",
                        new CCloud_CompleteAppUploadBatch_Request
                        {
                            appid = StardewAppId,
                            batch_id = batchId,
                            batch_eresult = (uint)(batchOk ? EResult.OK : EResult.Fail)
                        });
                }
                catch { }
            }
        }
    }

    private static byte[] DecompressIfNeeded(byte[] raw)
    {
        if (raw.Length < 4) return raw;

        // GZip magic header: 1F 8B (Stardew Valley 1.6+ Steam Cloud saves)
        if (raw[0] == 0x1F && raw[1] == 0x8B)
        {
            try
            {
                using var ms = new MemoryStream(raw);
                using var gz = new GZipStream(ms, CompressionMode.Decompress);
                using var outMs = new MemoryStream();
                gz.CopyTo(outMs);
                return outMs.ToArray();
            }
            catch { return raw; }
        }

        // ZIP magic header: PK\x03\x04
        if (raw[0] == 0x50 && raw[1] == 0x4B && raw[2] == 0x03 && raw[3] == 0x04)
        {
            try
            {
                using var ms = new MemoryStream(raw);
                using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
                var entry = zip.Entries.FirstOrDefault();
                if (entry != null)
                {
                    using var es = entry.Open();
                    using var outMs = new MemoryStream();
                    es.CopyTo(outMs);
                    return outMs.ToArray();
                }
            }
            catch { return raw; }
        }

        return raw;
    }
}
