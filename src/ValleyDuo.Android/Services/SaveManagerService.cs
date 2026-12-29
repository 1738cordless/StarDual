using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace ValleyDuo.Services;

public sealed class SaveSlotInfo
{
    public string FolderName { get; set; } = "";
    public string FolderPath { get; set; } = "";
    public string FarmerName { get; set; } = "";
    public string FarmName { get; set; } = "";
    public string Season { get; set; } = "Spring";
    public int Day { get; set; } = 1;
    public int Year { get; set; } = 1;
    public int Money { get; set; }
    public string PlayTimeFormatted { get; set; } = "";
    public DateTime LastModified { get; set; }
}

public sealed class SaveBackupInfo
{
    public string FileName { get; set; } = "";
    public string FilePath { get; set; } = "";
    public long SizeBytes { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed record RestorePreview(List<string> Slots, List<string> Replaces);

public sealed record RestoreResult(List<string> Restored, List<string> Skipped, string? SafetyBackupPath);

public static class SaveManagerService
{
    public static List<SaveSlotInfo> ListSaves()
    {
        AppPaths.EnsureDirectories();
        var list = new List<SaveSlotInfo>();
        try { SaveFiles.RecoverInterruptedSwaps(); } catch { }
        if (!Directory.Exists(AppPaths.Saves)) return list;

        foreach (var dir in Directory.EnumerateDirectories(AppPaths.Saves))
        {
            var infoFile = Path.Combine(dir, "SaveGameInfo");
            var slot = new SaveSlotInfo
            {
                FolderName = Path.GetFileName(dir),
                FolderPath = dir,
                FarmerName = Path.GetFileName(dir).Split('_')[0],
                FarmName = "Farm",
                LastModified = Directory.GetLastWriteTime(dir)
            };

            if (File.Exists(infoFile))
            {
                try
                {
                    slot.LastModified = File.GetLastWriteTime(infoFile);
                    var doc = XDocument.Load(infoFile);
                    var root = doc.Root;
                    if (root != null)
                    {
                        slot.FarmerName = root.Element("name")?.Value ?? slot.FarmerName;
                        slot.FarmName = (root.Element("farmName")?.Value ?? "Valley") + " Farm";
                        if (int.TryParse(root.Element("dayOfMonthForSaveGame")?.Value, out int day)) slot.Day = day;
                        if (int.TryParse(root.Element("yearForSaveGame")?.Value, out int year)) slot.Year = year;
                        if (int.TryParse(root.Element("money")?.Value, out int money)) slot.Money = money;
                        slot.Season = root.Element("seasonForSaveGame")?.Value switch
                        {
                            "0" => "Spring",
                            "1" => "Summer",
                            "2" => "Fall",
                            "3" => "Winter",
                            string s when !string.IsNullOrWhiteSpace(s) => s,
                            _ => "Spring"
                        };
                        if (long.TryParse(root.Element("millisecondsPlayed")?.Value, out long ms))
                        {
                            var ts = TimeSpan.FromMilliseconds(ms);
                            slot.PlayTimeFormatted = $"{(int)ts.TotalHours}h {ts.Minutes:D2}m";
                        }
                    }
                }
                catch { }
            }

            list.Add(slot);
        }

        return list.OrderByDescending(s => s.LastModified).ToList();
    }

    public static List<SaveBackupInfo> ListBackups()
    {
        AppPaths.EnsureDirectories();
        if (!Directory.Exists(AppPaths.Backups)) return new();
        return Directory.EnumerateFiles(AppPaths.Backups, "*.zip")
            .Select(f =>
            {
                var fi = new FileInfo(f);
                return new SaveBackupInfo
                {
                    FileName = fi.Name,
                    FilePath = fi.FullName,
                    SizeBytes = fi.Length,
                    CreatedAt = fi.LastWriteTime
                };
            })
            .OrderByDescending(b => b.CreatedAt)
            .ToList();
    }

    public static Task<string> BackupAllSavesAsync() => Task.Run(() =>
        SaveFiles.WriteBackup("ValleyDuo-Saves",
            Directory.GetDirectories(AppPaths.Saves).Select(d => (Path.GetFileName(d), d)))
        ?? throw new InvalidOperationException("There are no saves to back up yet."));

    public static Task<string> BackupSingleSaveAsync(SaveSlotInfo save) => Task.Run(() =>
        SaveFiles.WriteBackup(save.FolderName, new[] { (save.FolderName, save.FolderPath) })
        ?? throw new InvalidOperationException("This save folder is empty."));

    /// <summary>Names the saves in a backup, and which of them would replace a save that exists now.</summary>
    public static Task<RestorePreview> PreviewRestoreAsync(string backupZipPath) => Task.Run(() =>
    {
        using var zip = ZipFile.OpenRead(backupZipPath);
        var slots = SaveEntries(zip).Select(e => e.Slot).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (slots.Count == 0) throw new InvalidDataException("This backup has no saves in it.");
        return new RestorePreview(slots, slots.Where(s => SaveFiles.HasFiles(SaveFiles.SlotPath(s))).ToList());
    });

    /// <summary>
    /// Restores every complete save in the zip. The saves it replaces are backed up first, and each save is
    /// swapped in whole, so files from two different points in time never end up in one folder.
    /// </summary>
    public static Task<RestoreResult> RestoreBackupAsync(string backupZipPath) => Task.Run(async () =>
    {
        await SaveFiles.Gate.WaitAsync();
        try
        {
            AppPaths.EnsureDirectories();
            SaveFiles.RecoverInterruptedSwaps();
            var staged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var zip = ZipFile.OpenRead(backupZipPath))
            {
                foreach (var (slot, relative, entry) in SaveEntries(zip))
                {
                    if (!staged.TryGetValue(slot, out var dir))
                        staged[slot] = dir = SaveFiles.NewStagingFolder(slot);
                    var target = Path.Combine(dir, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    entry.ExtractToFile(target, overwrite: true);
                }
            }

            var good = staged.Where(s => SaveFiles.IsValid(s.Value, s.Key)).ToList();
            var skipped = staged.Keys.Except(good.Select(g => g.Key)).ToList();
            if (good.Count == 0)
                throw new InvalidDataException("This backup has no complete save in it. Your current saves were not changed.");

            var safety = SaveFiles.WriteBackup("before-restore", good.Select(g => (g.Key, SaveFiles.SlotPath(g.Key))));
            foreach (var (slot, dir) in good)
                SaveFiles.Install(dir, slot);
            return new RestoreResult(good.Select(g => g.Key).ToList(), skipped, safety);
        }
        finally
        {
            SaveFiles.ClearStaging();
            SaveFiles.Gate.Release();
        }
    });

    /// <summary>
    /// Copies saves from another Saves folder. A save that already exists here is left alone. Returns the
    /// names of those that were left alone although the other copy is different.
    /// </summary>
    public static async Task<List<string>> ImportMissingSavesAsync(
        string sourceSaves, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        await SaveFiles.Gate.WaitAsync(ct);
        try
        {
            AppPaths.EnsureDirectories();
            SaveFiles.RecoverInterruptedSwaps();
            var keptExisting = new List<string>();
            foreach (var source in Directory.GetDirectories(sourceSaves))
            {
                ct.ThrowIfCancellationRequested();
                var slot = Path.GetFileName(source);
                if (!SaveFiles.IsValid(source, slot)) continue;

                var live = SaveFiles.SlotPath(slot);
                if (SaveFiles.IsValid(live, slot))
                {
                    if (!File.ReadAllBytes(Path.Combine(source, slot)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(live, slot))))
                        keptExisting.Add(slot);
                    continue;
                }

                progress?.Report($"Importing {slot}...");
                var staged = SaveFiles.NewStagingFolder(slot);
                foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                {
                    var target = Path.Combine(staged, Path.GetRelativePath(source, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(file, target);
                }
                SaveFiles.Validate(staged, slot);
                SaveFiles.WriteBackup($"before-import-{slot}", new[] { (slot, live) });
                SaveFiles.Install(staged, slot);
            }
            return keptExisting;
        }
        finally
        {
            SaveFiles.ClearStaging();
            SaveFiles.Gate.Release();
        }
    }

    /// <summary>Files stored as "&lt;slot&gt;/&lt;path&gt;". Anything else, or a path that climbs out of its folder, is ignored.</summary>
    private static IEnumerable<(string Slot, string Relative, ZipArchiveEntry Entry)> SaveEntries(ZipArchive zip)
    {
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            var parts = entry.FullName.Replace('\\', '/').Split('/');
            if (parts.Length < 2 || !parts.All(SaveFiles.IsSafeName)) continue;
            yield return (parts[0], Path.Combine(parts[1..]), entry);
        }
    }
}
