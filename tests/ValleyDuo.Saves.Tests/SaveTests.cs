using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using ValleyDuo.Services;
using Xunit;

namespace ValleyDuo.Saves.Tests;

public sealed class FakeCloud : ICloudStore
{
    public Dictionary<string, (byte[] Data, DateTimeOffset Time)> Files = new();
    public Func<string, byte[], byte[]> OnDownload = (_, d) => d;
    public bool LoseUploads, FailUploads;
    public int Uploads;

    public Task<List<CloudFileDescriptor>> ListAsync(CancellationToken ct) => Task.FromResult(Files.Select(f => new CloudFileDescriptor
    {
        FileName = f.Key, Sha1 = SHA1.HashData(f.Value.Data), SizeBytes = f.Value.Data.Length, Timestamp = f.Value.Time
    }).ToList());

    public Task<(byte[] Raw, byte[] Sha1)> DownloadAsync(CloudFileDescriptor file, CancellationToken ct) =>
        Task.FromResult((OnDownload(file.BaseName, Files[file.FullPath].Data), Array.Empty<byte>()));

    public Task UploadAsync(IReadOnlyList<CloudUpload> files, IProgress<string>? progress, CancellationToken ct)
    {
        if (FailUploads) throw new HttpRequestException("offline");
        foreach (var f in files) { Uploads++; if (!LoseUploads) Files[f.CloudPath] = (f.Data, f.Timestamp); }
        return Task.CompletedTask;
    }

    public void Dispose() { }
}

public sealed class SaveTests : IDisposable
{
    private const string Slot = "Robin_123456789";
    private const string CloudDir = "%WinAppDataRoaming%StardewValley/Saves/" + Slot;
    private static readonly DateTimeOffset Monday = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeCloud _cloud = new();

    public SaveTests()
    {
        AppPaths.Root = Directory.CreateTempSubdirectory("valleyduo-test").FullName;
        AppPaths.EnsureDirectories();
    }

    public void Dispose() => Directory.Delete(AppPaths.Root, true);

    private static string Xml(string day) => $"<SaveGame><day>{day}</day></SaveGame>";
    private static string Live(string file) => Path.Combine(AppPaths.Saves, Slot, file);
    private static string LocalDay => File.ReadAllText(Live(Slot));
    private string CloudDay => Encoding.UTF8.GetString(_cloud.Files[$"{CloudDir}/{Slot}"].Data);
    private static string[] Backups(string prefix) => Directory.GetFiles(AppPaths.Backups, prefix + "*.zip");

    private static void WriteLocal(string day, DateTimeOffset time)
    {
        Directory.CreateDirectory(Path.Combine(AppPaths.Saves, Slot));
        foreach (var name in new[] { Slot, "SaveGameInfo" })
        {
            File.WriteAllText(Live(name), Xml(day));
            File.SetLastWriteTimeUtc(Live(name), time.UtcDateTime);
        }
    }

    private void WriteCloud(string day, DateTimeOffset time)
    {
        foreach (var name in new[] { Slot, "SaveGameInfo" })
            _cloud.Files[$"{CloudDir}/{name}"] = (Encoding.UTF8.GetBytes(Xml(day)), time);
    }

    private async Task<CloudSaveSlotStatus> Check() => (await CloudSyncEngine.InspectAsync(_cloud, "me")).Single(s => s.FolderName == Slot);
    private async Task<string?> Push(CloudSaveSlotStatus? s = null) => await CloudSyncEngine.PushAsync(_cloud, "me", s ?? await Check());
    private async Task<string?> Pull(CloudSaveSlotStatus? s = null) => await CloudSyncEngine.PullAsync(_cloud, "me", s ?? await Check());

    private static string DayInBackup(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        using var r = new StreamReader(zip.GetEntry($"{Slot}/{Slot}")!.Open());
        return r.ReadToEnd();
    }

    [Fact]
    public async Task States_without_a_previous_sync_follow_the_dates()
    {
        WriteCloud("2", Monday.AddDays(1)); Assert.Equal(CloudSyncState.CloudOnly, (await Check()).State);
        WriteLocal("1", Monday); Assert.Equal(CloudSyncState.CloudNewer, (await Check()).State);
        WriteLocal("3", Monday.AddDays(2)); Assert.Equal(CloudSyncState.LocalNewer, (await Check()).State);
        WriteLocal("2", Monday.AddDays(2)); Assert.Equal(CloudSyncState.InSync, (await Check()).State);
        _cloud.Files.Clear(); Assert.Equal(CloudSyncState.LocalOnly, (await Check()).State);
    }

    [Fact]
    public async Task Different_saves_a_minute_apart_are_not_called_in_sync()
    {
        WriteCloud("2", Monday.AddSeconds(60)); WriteLocal("1", Monday);
        Assert.Equal(CloudSyncState.CloudNewer, (await Check()).State);
    }

    [Fact]
    public async Task Progress_on_both_devices_is_a_conflict_even_if_local_is_later()
    {
        WriteLocal("1", Monday); await Push();
        WriteCloud("PC", Monday.AddDays(1)); WriteLocal("Duo", Monday.AddDays(2));
        Assert.Equal(CloudSyncState.Conflict, (await Check()).State);
    }

    [Fact]
    public async Task One_side_moving_on_is_not_a_conflict()
    {
        WriteLocal("1", Monday); await Push();
        WriteLocal("2", Monday.AddDays(1)); Assert.Equal(CloudSyncState.LocalNewer, (await Check()).State);
        await Push(); Assert.Equal(CloudSyncState.InSync, (await Check()).State);
        WriteCloud("3", Monday.AddDays(2)); Assert.Equal(CloudSyncState.CloudNewer, (await Check()).State);
    }

    [Fact]
    public async Task Going_back_to_an_older_local_save_is_not_called_newer()
    {
        WriteLocal("5", Monday); await Push();
        WriteLocal("1", Monday.AddDays(-5));
        Assert.Equal(CloudSyncState.Conflict, (await Check()).State);
    }

    [Fact]
    public async Task Pull_replaces_the_save_and_backs_up_the_old_one()
    {
        WriteLocal("1", Monday); File.WriteAllText(Live(Slot + "_old"), "stale"); File.WriteAllText(Live("mod.json"), "{}");
        WriteCloud("2", Monday.AddDays(1));
        var backup = await Pull();
        Assert.Equal(Xml("2"), LocalDay);
        Assert.Equal(Xml("1"), DayInBackup(backup!));
        Assert.False(File.Exists(Live(Slot + "_old")));
        Assert.True(File.Exists(Live("mod.json")));
        Assert.Equal(CloudSyncState.InSync, (await Check()).State);
    }

    [Fact]
    public async Task Pull_leaves_the_save_alone_when_a_download_is_damaged_or_fails()
    {
        WriteLocal("1", Monday); WriteCloud("2", Monday.AddDays(1));
        _cloud.OnDownload = (n, d) => n == "SaveGameInfo" ? d[..^5] : d;
        await Assert.ThrowsAsync<InvalidDataException>(() => Pull());
        Assert.Equal(Xml("1"), LocalDay);
        _cloud.OnDownload = (n, d) => n == "SaveGameInfo" ? throw new HttpRequestException() : d;
        await Assert.ThrowsAsync<HttpRequestException>(() => Pull());
        Assert.Equal(Xml("1"), LocalDay);
        Assert.Equal(Xml("1"), File.ReadAllText(Live("SaveGameInfo")));
    }

    [Fact]
    public async Task Pull_refuses_an_incomplete_cloud_save()
    {
        WriteLocal("1", Monday); WriteCloud("2", Monday.AddDays(1)); _cloud.Files.Remove($"{CloudDir}/{Slot}");
        await Assert.ThrowsAsync<InvalidDataException>(() => Pull());
        Assert.Equal(Xml("1"), LocalDay);
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task Pull_unpacks_compressed_downloads(bool gzip)
    {
        WriteCloud("2", Monday);
        _cloud.OnDownload = (_, d) =>
        {
            var ms = new MemoryStream();
            if (gzip) { using var gz = new GZipStream(ms, CompressionMode.Compress); gz.Write(d); }
            else { using var zip = new ZipArchive(ms, ZipArchiveMode.Create); using var e = zip.CreateEntry("z").Open(); e.Write(d); }
            return ms.ToArray();
        };
        await Pull();
        Assert.Equal(Xml("2"), LocalDay);
    }

    [Fact]
    public async Task Push_backs_up_the_cloud_copy_it_replaces()
    {
        WriteCloud("1", Monday); WriteLocal("2", Monday.AddDays(1));
        var backup = await Push();
        Assert.Equal(Xml("2"), CloudDay);
        Assert.Equal(Xml("1"), DayInBackup(backup!));
    }

    [Fact]
    public async Task Push_uploads_nothing_if_the_cloud_copy_cannot_be_backed_up()
    {
        WriteCloud("1", Monday); WriteLocal("2", Monday.AddDays(1));
        _cloud.OnDownload = (_, _) => throw new HttpRequestException();
        await Assert.ThrowsAsync<IOException>(() => Push());
        Assert.Equal(0, _cloud.Uploads);
    }

    [Fact]
    public async Task Push_and_pull_stop_if_the_cloud_changed_after_the_question()
    {
        WriteCloud("1", Monday); WriteLocal("2", Monday.AddDays(1));
        var confirmed = await Check();
        WriteCloud("PC", Monday.AddDays(2));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Push(confirmed));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Pull(confirmed));
        Assert.Equal(Xml("PC"), CloudDay);
        Assert.Equal(Xml("2"), LocalDay);
    }

    [Fact]
    public async Task Push_refuses_a_damaged_local_save()
    {
        WriteCloud("1", Monday); WriteLocal("2", Monday.AddDays(1));
        File.WriteAllText(Live(Slot), "<SaveGame><day>");
        await Assert.ThrowsAsync<InvalidDataException>(() => Push());
        File.WriteAllText(Live(Slot), "");
        await Assert.ThrowsAsync<InvalidDataException>(() => Push());
        Assert.Equal(0, _cloud.Uploads);
    }

    [Fact]
    public async Task Push_reports_an_upload_steam_did_not_keep_and_does_not_record_a_sync()
    {
        WriteLocal("1", Monday); _cloud.LoseUploads = true;
        await Assert.ThrowsAsync<IOException>(() => Push());
        Assert.False((await Check()).SyncedBefore);
    }

    [Fact]
    public async Task Push_skips_game_leftovers_and_uses_the_folder_the_pc_reads()
    {
        WriteLocal("1", Monday);
        File.WriteAllText(Live(Slot + "_old"), "x"); File.WriteAllText(Live(Slot + "_STARDEWVALLEYSAVETMP"), "x");
        _cloud.Files[$"{Slot}/{Slot}"] = (Encoding.UTF8.GetBytes(Xml("0")), Monday.AddDays(-1));
        _cloud.Files[$"{Slot}/SaveGameInfo"] = (Encoding.UTF8.GetBytes(Xml("0")), Monday.AddDays(-1));
        await Push();
        Assert.Equal(2, _cloud.Uploads);
        Assert.Equal(Xml("1"), CloudDay);
    }

    [Fact]
    public async Task Restore_can_be_undone_and_does_not_mix_saves()
    {
        WriteLocal("1", Monday);
        var first = await SaveManagerService.BackupAllSavesAsync();
        WriteLocal("9", Monday.AddDays(3)); File.WriteAllText(Live("later.json"), "{}");
        Assert.Equal(new[] { Slot }, (await SaveManagerService.PreviewRestoreAsync(first)).Replaces);
        var result = await SaveManagerService.RestoreBackupAsync(first);
        Assert.Equal(Xml("1"), LocalDay);
        Assert.False(File.Exists(Live("later.json")));
        await SaveManagerService.RestoreBackupAsync(result.SafetyBackupPath!);
        Assert.Equal(Xml("9"), LocalDay);
    }

    [Fact]
    public async Task Restore_of_an_incomplete_backup_changes_nothing()
    {
        WriteLocal("9", Monday);
        var bad = Path.Combine(AppPaths.Backups, "bad.zip");
        using (var zip = ZipFile.Open(bad, ZipArchiveMode.Create))
        {
            zip.CreateEntry($"{Slot}/SaveGameInfo");
            zip.CreateEntry("../../escape.txt");
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => SaveManagerService.RestoreBackupAsync(bad));
        Assert.Equal(Xml("9"), LocalDay);
    }

    [Fact]
    public void Old_save_comes_back_if_the_app_died_during_the_swap()
    {
        WriteLocal("1", Monday);
        var previous = Path.Combine(AppPaths.Internal, "save-staging", "previous");
        Directory.CreateDirectory(previous);
        Directory.Move(Path.Combine(AppPaths.Saves, Slot), Path.Combine(previous, Slot));
        Assert.Single(SaveManagerService.ListSaves());
        Assert.Equal(Xml("1"), LocalDay);
    }

    [Fact]
    public async Task Import_keeps_an_existing_save_and_says_so()
    {
        WriteLocal("cinderbox", Monday);
        var source = Path.Combine(AppPaths.Root, "cb");
        Directory.CreateDirectory(source);
        Directory.Move(Path.Combine(AppPaths.Saves, Slot), Path.Combine(source, Slot));
        Assert.Empty(await SaveManagerService.ImportMissingSavesAsync(source));
        Assert.Equal(Xml("cinderbox"), LocalDay);
        WriteLocal("duo", Monday);
        Assert.Equal(new[] { Slot }, await SaveManagerService.ImportMissingSavesAsync(source));
        Assert.Equal(Xml("duo"), LocalDay);
    }

    [Theory]
    [InlineData("%WinAppDataRoaming%StardewValley/Saves/", "A_1/A_1", "A_1")]
    [InlineData("%WinAppDataRoaming%", "StardewValley/Saves/A_1/SaveGameInfo", "A_1")]
    [InlineData("", "A_1/A_1", "A_1")]
    [InlineData("%WinAppDataRoaming%StardewValley", "startup_preferences", null)]
    [InlineData("%WinAppDataRoaming%StardewValley/Saves", "steam_autocloud.vdf", null)]
    [InlineData("%WinAppDataRoaming%StardewValley/Saves", "../x", null)]
    public void Cloud_paths_map_to_the_right_save(string prefix, string name, string? slot) =>
        Assert.Equal(slot, new CloudFileDescriptor { PathPrefix = prefix, FileName = name }.SaveFolderName);
}
