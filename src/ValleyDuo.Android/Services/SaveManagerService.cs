using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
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

public static class SaveManagerService
{
    public static List<SaveSlotInfo> ListSaves()
    {
        AppPaths.EnsureDirectories();
        var list = new List<SaveSlotInfo>();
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

    public static Task<string> BackupAllSavesAsync()
    {
        return Task.Run(() =>
        {
            AppPaths.EnsureDirectories();
            var name = $"ValleyDuo-Saves-{DateTime.Now:yyyyMMdd-HHmmss}.zip";
            var outPath = Path.Combine(AppPaths.Backups, name);
            if (File.Exists(outPath)) File.Delete(outPath);
            ZipFile.CreateFromDirectory(AppPaths.Saves, outPath, CompressionLevel.Optimal, includeBaseDirectory: false);
            return outPath;
        });
    }

    public static Task<string> BackupSingleSaveAsync(SaveSlotInfo save)
    {
        return Task.Run(() =>
        {
            AppPaths.EnsureDirectories();
            var name = $"{save.FolderName}-{DateTime.Now:yyyyMMdd-HHmmss}.zip";
            var outPath = Path.Combine(AppPaths.Backups, name);
            if (File.Exists(outPath)) File.Delete(outPath);
            ZipFile.CreateFromDirectory(save.FolderPath, outPath, CompressionLevel.Optimal, includeBaseDirectory: true);
            return outPath;
        });
    }

    public static Task RestoreBackupAsync(string backupZipPath)
    {
        return Task.Run(() =>
        {
            AppPaths.EnsureDirectories();
            ZipFile.ExtractToDirectory(backupZipPath, AppPaths.Saves, overwriteFiles: true);
        });
    }
}
