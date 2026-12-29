using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using SteamKit2;
using SteamKit2.Internal;

namespace ValleyDuo.Services;

/// <summary>
/// Steam Cloud saves for Stardew Valley (AppID 413150), over SteamKit2's CCloud service. This file only talks
/// to Steam. What to compare, back up and replace is decided in <see cref="CloudSyncEngine"/>.
/// </summary>
public static class SteamCloudSyncService
{
    private const uint StardewAppId = 413150;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    public static bool HasSavedSteamSession => SteamAuthService.IsSignedIn;

    // Task.Run: hashing and zipping saves on the UI thread would freeze the launcher.

    public static Task<List<CloudSaveSlotStatus>> InspectCloudSavesAsync(CancellationToken ct = default) =>
        WithStoreAsync((store, account) => CloudSyncEngine.InspectAsync(store, account, ct), ct);

    public static Task<string?> PullSaveFromCloudAsync(
        CloudSaveSlotStatus confirmed, IProgress<string>? progress = null, CancellationToken ct = default) =>
        WithStoreAsync((store, account) => CloudSyncEngine.PullAsync(store, account, confirmed, progress, ct), ct);

    public static Task<string?> PushSaveToCloudAsync(
        CloudSaveSlotStatus confirmed, IProgress<string>? progress = null, CancellationToken ct = default) =>
        WithStoreAsync((store, account) => CloudSyncEngine.PushAsync(store, account, confirmed, progress, ct), ct);

    private static Task<T> WithStoreAsync<T>(Func<ICloudStore, string, Task<T>> action, CancellationToken ct) =>
        Task.Run(async () =>
        {
            var account = SteamAuthService.SignedInAccount;
            using var store = new SteamCloudStore(await ResilientSteamSession.ConnectAndLogOnAsync(null, ct));
            return await action(store, account);
        }, ct);

    private sealed class SteamCloudStore : ICloudStore
    {
        private readonly ResilientSteamSession _session;

        public SteamCloudStore(ResilientSteamSession session) => _session = session;

        public void Dispose() => _session.Dispose();

        private async Task<TResult> SendAsync<TRequest, TResult>(string method, TRequest request, CancellationToken ct)
            where TRequest : ProtoBuf.IExtensible, new()
            where TResult : ProtoBuf.IExtensible, new()
        {
            var job = _session.Unified.SendMessage<TRequest, TResult>($"Cloud.{method}#1", request);
            job.Timeout = TimeSpan.FromSeconds(30);
            try
            {
                var response = await job.ToTask().WaitAsync(ct).ConfigureAwait(false);
                if (response.Result != EResult.OK) throw new SteamCloudException(method, response.Result);
                return response.Body;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException("Steam Cloud did not answer. Check your connection and try again.");
            }
        }

        public async Task<List<CloudFileDescriptor>> ListAsync(CancellationToken ct)
        {
            CCloud_GetAppFileChangelist_Response body;
            try
            {
                body = await SendAsync<CCloud_GetAppFileChangelist_Request, CCloud_GetAppFileChangelist_Response>(
                    "GetAppFileChangelist",
                    new CCloud_GetAppFileChangelist_Request { appid = StardewAppId, synced_change_number = 0 }, ct);
            }
            catch (SteamCloudException)
            {
                return await ListWithoutChecksumsAsync(ct);
            }
            // A partial list would make a cloud save look missing, and a push would then skip its warning.
            if (body.is_only_delta) return await ListWithoutChecksumsAsync(ct);

            return body.files
                .Where(f => f.persist_state == ECloudStoragePersistState.k_ECloudStoragePersistStatePersisted)
                .Select(f => new CloudFileDescriptor
                {
                    FileName = (f.file_name ?? "").Replace('\\', '/'),
                    PathPrefix = f.path_prefix_index < body.path_prefixes.Count
                        ? body.path_prefixes[(int)f.path_prefix_index].Replace('\\', '/')
                        : "",
                    Sha1 = f.sha_file ?? Array.Empty<byte>(),
                    SizeBytes = f.raw_file_size,
                    Timestamp = DateTimeOffset.FromUnixTimeSeconds((long)f.time_stamp)
                })
                .ToList();
        }

        private async Task<List<CloudFileDescriptor>> ListWithoutChecksumsAsync(CancellationToken ct)
        {
            var results = new List<CloudFileDescriptor>();
            while (true)
            {
                var body = await SendAsync<CCloud_EnumerateUserFiles_Request, CCloud_EnumerateUserFiles_Response>(
                    "EnumerateUserFiles",
                    new CCloud_EnumerateUserFiles_Request { appid = StardewAppId, start_index = (uint)results.Count, count = 500 }, ct);
                results.AddRange(body.files.Select(f => new CloudFileDescriptor
                {
                    FileName = (f.filename ?? "").Replace('\\', '/'),
                    SizeBytes = f.file_size,
                    Timestamp = DateTimeOffset.FromUnixTimeSeconds((long)f.timestamp)
                }));
                if (body.files.Count < 500) return results;
            }
        }

        public async Task<(byte[] Raw, byte[] Sha1)> DownloadAsync(CloudFileDescriptor file, CancellationToken ct)
        {
            var body = await SendAsync<CCloud_ClientFileDownload_Request, CCloud_ClientFileDownload_Response>(
                "ClientFileDownload",
                new CCloud_ClientFileDownload_Request { appid = StardewAppId, filename = file.FullPath }, ct);
            if (string.IsNullOrWhiteSpace(body.url_host))
                throw new HttpRequestException($"Steam Cloud gave no download link for '{file.BaseName}'.");
            if (body.encrypted)
                throw new NotSupportedException($"'{file.BaseName}' is stored encrypted in Steam Cloud and can't be read here.");

            using var req = new HttpRequestMessage(HttpMethod.Get, Url(body.use_https, body.url_host, body.url_path));
            foreach (var h in body.request_headers)
                req.Headers.TryAddWithoutValidation(h.name, h.value);
            using var resp = await Http.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
            return (await resp.Content.ReadAsByteArrayAsync(ct), body.sha_file ?? Array.Empty<byte>());
        }

        public async Task UploadAsync(IReadOnlyList<CloudUpload> files, IProgress<string>? progress, CancellationToken ct)
        {
            var begin = new CCloud_BeginAppUploadBatch_Request { appid = StardewAppId, machine_name = "ValleyDuo-Android" };
            begin.files_to_upload.AddRange(files.Select(f => f.CloudPath));
            var batchId = (await SendAsync<CCloud_BeginAppUploadBatch_Request, CCloud_BeginAppUploadBatch_Response>(
                "BeginAppUploadBatch", begin, ct)).batch_id;

            try
            {
                for (int i = 0; i < files.Count; i++)
                {
                    progress?.Report($"Uploading {i + 1}/{files.Count}: {files[i].CloudPath[(files[i].CloudPath.LastIndexOf('/') + 1)..]}...");
                    await UploadFileAsync(files[i], batchId, ct);
                }
            }
            catch
            {
                try { await CompleteBatchAsync(batchId, EResult.Fail, CancellationToken.None); } catch { }
                throw;
            }
            await CompleteBatchAsync(batchId, EResult.OK, ct);
        }

        private Task CompleteBatchAsync(ulong batchId, EResult result, CancellationToken ct) =>
            SendAsync<CCloud_CompleteAppUploadBatch_Request, CCloud_CompleteAppUploadBatch_Response>(
                "CompleteAppUploadBatchBlocking",
                new CCloud_CompleteAppUploadBatch_Request { appid = StardewAppId, batch_id = batchId, batch_eresult = (uint)result }, ct);

        private async Task UploadFileAsync(CloudUpload file, ulong batchId, CancellationToken ct)
        {
            CCloud_ClientBeginFileUpload_Response begin;
            try
            {
                begin = await SendAsync<CCloud_ClientBeginFileUpload_Request, CCloud_ClientBeginFileUpload_Response>(
                    "ClientBeginFileUpload",
                    new CCloud_ClientBeginFileUpload_Request
                    {
                        appid = StardewAppId,
                        filename = file.CloudPath,
                        file_size = (uint)file.Data.Length,
                        raw_file_size = (uint)file.Data.Length,
                        file_sha = file.Sha1,
                        time_stamp = (ulong)file.Timestamp.ToUnixTimeSeconds(),
                        can_encrypt = false,
                        is_shared_file = false,
                        upload_batch_id = batchId
                    }, ct);
            }
            catch (SteamCloudException ex) when (ex.Result == EResult.DuplicateRequest)
            {
                return; // Steam already holds exactly this file.
            }

            try
            {
                foreach (var block in begin.block_requests)
                    await UploadBlockAsync(block, file.Data, ct);
            }
            catch
            {
                try { await CommitAsync(file, false, CancellationToken.None); } catch { }
                throw;
            }
            if (!(await CommitAsync(file, true, ct)).file_committed)
                throw new HttpRequestException("Steam Cloud did not accept the upload. Please push again.");
        }

        private Task<CCloud_ClientCommitFileUpload_Response> CommitAsync(CloudUpload file, bool succeeded, CancellationToken ct) =>
            SendAsync<CCloud_ClientCommitFileUpload_Request, CCloud_ClientCommitFileUpload_Response>(
                "ClientCommitFileUpload",
                new CCloud_ClientCommitFileUpload_Request
                {
                    transfer_succeeded = succeeded,
                    appid = StardewAppId,
                    file_sha = file.Sha1,
                    filename = file.CloudPath
                }, ct);

        private static async Task UploadBlockAsync(ClientCloudFileUploadBlockDetails block, byte[] data, CancellationToken ct)
        {
            var content = block.explicit_body_data?.Length > 0
                ? new ByteArrayContent(block.explicit_body_data)
                : new ByteArrayContent(data, checked((int)block.block_offset), checked((int)block.block_length));
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

            // Steam's EHTTPMethod: 3 is POST, 4 is PUT.
            using var req = new HttpRequestMessage(block.http_method == 3 ? HttpMethod.Post : HttpMethod.Put,
                Url(block.use_https, block.url_host, block.url_path)) { Content = content };
            foreach (var h in block.request_headers)
            {
                // Content-Type and similar belong on the content. .NET refuses them on the request itself.
                if (req.Headers.TryAddWithoutValidation(h.name, h.value)) continue;
                content.Headers.Remove(h.name);
                content.Headers.TryAddWithoutValidation(h.name, h.value);
            }
            using var resp = await Http.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }

        private static string Url(bool https, string host, string path) => $"{(https ? "https" : "http")}://{host}{path}";
    }

    private sealed class SteamCloudException : Exception
    {
        public EResult Result { get; }

        public SteamCloudException(string method, EResult result)
            : base(result switch
            {
                EResult.LimitExceeded or EResult.DiskFull => "Your Steam Cloud space for Stardew Valley is full.",
                EResult.AccessDenied => "Steam refused access. Check that this account owns Stardew Valley.",
                EResult.TooManyPending or EResult.Busy => "Steam Cloud is busy with another device. Try again in a minute.",
                _ => $"Steam Cloud reported a problem ({method}: {result})."
            }) => Result = result;
    }
}
