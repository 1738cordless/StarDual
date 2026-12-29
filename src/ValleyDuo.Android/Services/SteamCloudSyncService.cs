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

public sealed class CloudSaveSlotStatus
{
    public string FolderName { get; set; } = "";
    public CloudSyncState State { get; set; }
    public DateTimeOffset? CloudTimestamp { get; set; }
    public DateTimeOffset? LocalTimestamp { get; set; }
    public long CloudTotalBytes { get; set; }
    public long LocalTotalBytes { get; set; }
    public List<string> CloudFiles { get; set; } = new();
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
/// Steam Cloud Save Sync for Stardew Valley (AppID 413150) powered by SteamKit2 CCloud unified messages.
/// Supports enumerating cloud saves, conflict detection (Cloud vs Local timestamps), pulling from Steam Cloud
/// (with automatic local backup before overwrite), and pushing local saves back to Steam Cloud.
/// </summary>
public static class SteamCloudSyncService
{
    private const uint StardewAppId = 413150;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    public static bool HasSavedSteamSession =>
        !string.IsNullOrWhiteSpace(ConfigManager.Current.SteamAccountName) &&
        !string.IsNullOrWhiteSpace(ConfigManager.Current.SteamRefreshToken);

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
            var cfg = ConfigManager.Current;
            if (string.IsNullOrWhiteSpace(cfg.SteamAccountName) || string.IsNullOrWhiteSpace(cfg.SteamRefreshToken))
                throw new InvalidOperationException("Please sign in with Steam first (in Settings > Steam or Game Setup).");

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
                    throw new Exception($"Steam sign-in failed ({logon.Result}). Please re-authenticate in Settings > Steam.");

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

        public async Task<List<CCloud_UserFile>> EnumerateAllFilesAsync(CancellationToken ct)
        {
            var all = new List<CCloud_UserFile>();
            uint startIndex = 0;
            const uint pageSize = 500;

            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var body = await SendCloudAsync<CCloud_EnumerateUserFiles_Request, CCloud_EnumerateUserFiles_Response>(
                    "EnumerateUserFiles",
                    new CCloud_EnumerateUserFiles_Request
                    {
                        appid = StardewAppId,
                        start_index = startIndex,
                        count = pageSize
                    });

                if (body.files == null || body.files.Count == 0)
                    break;

                all.AddRange(body.files);
                startIndex += (uint)body.files.Count;
                if (body.files.Count < pageSize)
                    break;
            }
            return all;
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
        var cloudFiles = await session.EnumerateAllFilesAsync(ct);

        var cloudBySlot = new Dictionary<string, List<CCloud_UserFile>>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in cloudFiles)
        {
            var norm = (f.filename ?? "").Replace('\\', '/').TrimStart('/');
            if (norm.StartsWith("Saves/", StringComparison.OrdinalIgnoreCase))
                norm = norm.Substring(6);
            int slash = norm.IndexOf('/');
            if (slash <= 0) continue;

            var slot = norm.Substring(0, slash);
            if (!cloudBySlot.TryGetValue(slot, out var list))
                cloudBySlot[slot] = list = new();
            list.Add(f);
        }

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

            DateTimeOffset? cloudTs = hasCloud
                ? DateTimeOffset.FromUnixTimeSeconds(cFiles!.Max(x => (long)x.timestamp))
                : null;
            long cloudBytes = hasCloud ? cFiles!.Sum(x => (long)x.file_size) : 0;

            DateTimeOffset? localTs = null;
            long localBytes = 0;
            if (hasLocal)
            {
                var lFiles = Directory.GetFiles(localDir!, "*", SearchOption.AllDirectories);
                if (lFiles.Length > 0)
                {
                    localTs = lFiles.Select(f => new DateTimeOffset(File.GetLastWriteTimeUtc(f), TimeSpan.Zero)).Max();
                    localBytes = lFiles.Sum(f => new FileInfo(f).Length);
                }
            }

            CloudSyncState state;
            if (hasCloud && !hasLocal) state = CloudSyncState.CloudOnly;
            else if (!hasCloud && hasLocal) state = CloudSyncState.LocalOnly;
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
                CloudFiles = hasCloud ? cFiles!.Select(x => x.filename).ToList() : new()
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
        foreach (var cloudFileName in slot.CloudFiles)
        {
            ct.ThrowIfCancellationRequested();
            idx++;
            progress?.Report($"Pulling {idx}/{slot.CloudFiles.Count}: {Path.GetFileName(cloudFileName)}...");

            var body = await session.SendCloudAsync<CCloud_ClientFileDownload_Request, CCloud_ClientFileDownload_Response>(
                "ClientFileDownload",
                new CCloud_ClientFileDownload_Request
                {
                    appid = StardewAppId,
                    filename = cloudFileName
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

            if (body.raw_file_size > 0 && body.raw_file_size != body.file_size
                && data.Length >= 4 && data[0] == 0x50 && data[1] == 0x4B && data[2] == 0x03 && data[3] == 0x04)
            {
                using var ms = new MemoryStream(data);
                using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
                var entry = zip.Entries.FirstOrDefault();
                if (entry != null)
                {
                    using var es = entry.Open();
                    using var outMs = new MemoryStream();
                    es.CopyTo(outMs);
                    data = outMs.ToArray();
                }
            }

            var norm = cloudFileName.Replace('\\', '/').TrimStart('/');
            if (norm.StartsWith("Saves/", StringComparison.OrdinalIgnoreCase))
                norm = norm.Substring(6);

            var destPath = Path.Combine(AppPaths.Saves, norm.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            await File.WriteAllBytesAsync(destPath, data, ct);

            if (slot.CloudTimestamp.HasValue)
            {
                try { File.SetLastWriteTimeUtc(destPath, slot.CloudTimestamp.Value.UtcDateTime); } catch { }
            }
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

        var files = Directory.GetFiles(localDir, "*", SearchOption.AllDirectories)
            .Where(f => !Path.GetFileName(f).EndsWith("_old", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (files.Count == 0)
            throw new InvalidOperationException("No files found inside this save folder.");

        using var session = await CloudSession.ConnectAndLogOnAsync(ct);

        var existing = await session.EnumerateAllFilesAsync(ct);
        bool useSavesPrefix = existing.Any(f => (f.filename ?? "").StartsWith("Saves/", StringComparison.OrdinalIgnoreCase));

        var uploadItems = files.Select(f =>
        {
            var rel = Path.GetRelativePath(AppPaths.Saves, f).Replace('\\', '/');
            var cloudPath = useSavesPrefix ? $"Saves/{rel}" : rel;
            return (LocalPath: f, CloudPath: cloudPath);
        }).ToList();

        ulong batchId = 0;
        try
        {
            var batchReq = new CCloud_BeginAppUploadBatch_Request
            {
                appid = StardewAppId,
                machine_name = "ValleyDuo-Android"
            };
            foreach (var item in uploadItems)
                batchReq.files_to_upload.Add(item.CloudPath);

            var batchResp = await session.SendCloudAsync<CCloud_BeginAppUploadBatch_Request, CCloud_BeginAppUploadBatch_Response>(
                "BeginAppUploadBatch", batchReq);
            batchId = batchResp.batch_id;
        }
        catch { }

        int idx = 0;
        foreach (var (localPath, cloudPath) in uploadItems)
        {
            ct.ThrowIfCancellationRequested();
            idx++;
            progress?.Report($"Pushing {idx}/{uploadItems.Count}: {Path.GetFileName(localPath)}...");

            var bytes = await File.ReadAllBytesAsync(localPath, ct);
            var sha1 = SHA1.HashData(bytes);
            var ts = (ulong)new DateTimeOffset(File.GetLastWriteTimeUtc(localPath), TimeSpan.Zero).ToUnixTimeSeconds();

            var beginReq = new CCloud_ClientBeginFileUpload_Request
            {
                appid = StardewAppId,
                filename = cloudPath,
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

            bool ok = false;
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
                ok = true;
            }
            finally
            {
                try
                {
                    await session.SendCloudAsync<CCloud_ClientCommitFileUpload_Request, CCloud_ClientCommitFileUpload_Response>(
                        "ClientCommitFileUpload",
                        new CCloud_ClientCommitFileUpload_Request
                        {
                            transfer_succeeded = ok,
                            appid = StardewAppId,
                            file_sha = sha1,
                            filename = cloudPath
                        });
                }
                catch { }
            }
        }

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
                        batch_eresult = (uint)EResult.OK
                    });
            }
            catch { }
        }

        progress?.Report($"Pushed '{folderName}' to Steam Cloud!");
    }
}
