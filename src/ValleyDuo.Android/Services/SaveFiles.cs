using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Xml;

namespace ValleyDuo.Services;

/// <summary>
/// The only code that puts save folders into, or takes them out of, the live Saves folder.
/// A save is first built and checked in a staging folder, then swapped in with a rename, so an
/// interruption leaves either the old save or the new one, never a mixture of both.
/// </summary>
public static class SaveFiles
{
    public const string InfoFileName = "SaveGameInfo";
    private const string OldSuffix = "_old";
    private const string TempSuffix = "_STARDEWVALLEYSAVETMP";

    private static readonly object SwapLock = new();

    /// <summary>One pull, push, restore or import at a time.</summary>
    public static readonly SemaphoreSlim Gate = new(1, 1);

    private static string StagingRoot => Path.Combine(AppPaths.Internal, "save-staging");
    private static string PreviousRoot => Path.Combine(StagingRoot, "previous");
    private static string IncomingRoot => Path.Combine(StagingRoot, "incoming");

    /// <summary>False for the game's own "_old" copies, its half-written temp files, and dotfiles.</summary>
    public static bool IsSyncedFile(string name) =>
        !name.StartsWith('.')
        && !name.EndsWith(OldSuffix, StringComparison.OrdinalIgnoreCase)
        && !name.EndsWith(TempSuffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when a name from a zip or from the cloud is safe to use as one folder or file name.</summary>
    public static bool IsSafeName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name != "." && name != ".."
        && name.IndexOfAny(new[] { '/', '\\', ':', '\0' }) < 0;

    public static string SlotPath(string slot)
    {
        if (!IsSafeName(slot)) throw new InvalidDataException($"'{slot}' is not a valid save folder name.");
        return Path.Combine(AppPaths.Saves, slot);
    }

    public static bool HasFiles(string dir) =>
        Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any();

    /// <summary>Throws unless the folder holds a complete save: the main file and SaveGameInfo, both readable to the end.</summary>
    public static void Validate(string dir, string slot)
    {
        foreach (var name in new[] { slot, InfoFileName })
        {
            var path = Path.Combine(dir, name);
            if (!File.Exists(path))
                throw new InvalidDataException($"The save '{slot}' is incomplete: '{name}' is missing.");
            using var stream = File.OpenRead(path);
            ValidateContent(stream, slot, name);
        }
    }

    public static bool IsValid(string dir, string slot)
    {
        try { Validate(dir, slot); return true; }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Reads the whole XML document, so a file that was cut short is caught.</summary>
    public static void ValidateContent(Stream stream, string slot, string name)
    {
        try
        {
            int first = stream.ReadByte();
            stream.Position = 0;
            // The game also accepts zlib-compressed saves, which start with 'x'.
            using var inflated = first == 0x78 ? new ZLibStream(stream, CompressionMode.Decompress, leaveOpen: true) : null;
            using var reader = XmlReader.Create((Stream?)inflated ?? stream, new XmlReaderSettings
            {
                CheckCharacters = false,
                DtdProcessing = DtdProcessing.Prohibit
            });
            while (reader.Read()) { }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            throw new InvalidDataException($"The save '{slot}' is damaged: '{name}' is empty or cut short.", ex);
        }
    }

    /// <summary>Creates an empty staging folder for one save. Call only while holding <see cref="Gate"/>.</summary>
    public static string NewStagingFolder(string slot)
    {
        if (!IsSafeName(slot)) throw new InvalidDataException($"'{slot}' is not a valid save folder name.");
        var dir = Path.Combine(IncomingRoot, slot);
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static void ClearStaging()
    {
        try { if (Directory.Exists(IncomingRoot)) Directory.Delete(IncomingRoot, recursive: true); } catch { }
    }

    /// <summary>Swaps a finished staging folder in as the live save. Puts the old save back if that fails.</summary>
    public static void Install(string stagedDir, string slot)
    {
        lock (SwapLock)
        {
            RecoverInterruptedSwaps();
            var live = SlotPath(slot);
            var previous = Path.Combine(PreviousRoot, slot);
            Directory.CreateDirectory(PreviousRoot);
            Directory.CreateDirectory(AppPaths.Saves);

            bool hadLive = Directory.Exists(live);
            if (hadLive) Directory.Move(live, previous);
            try
            {
                Directory.Move(stagedDir, live);
            }
            catch
            {
                if (hadLive && !Directory.Exists(live)) Directory.Move(previous, live);
                throw;
            }
            if (hadLive) try { Directory.Delete(previous, recursive: true); } catch { }
        }
    }

    /// <summary>If the app died between the two renames in <see cref="Install"/>, puts the old save back.</summary>
    public static void RecoverInterruptedSwaps()
    {
        lock (SwapLock)
        {
            if (!Directory.Exists(PreviousRoot)) return;
            foreach (var previous in Directory.GetDirectories(PreviousRoot))
            {
                var live = Path.Combine(AppPaths.Saves, Path.GetFileName(previous));
                if (Directory.Exists(live)) Directory.Delete(previous, recursive: true);
                else Directory.Move(previous, live);
            }
        }
    }

    /// <summary>
    /// Zips save folders as "&lt;slot&gt;/&lt;file&gt;". The zip gets its final name only once it has been
    /// written and read back, so a half-written backup never shows up in the list.
    /// Returns null when there was nothing to back up.
    /// </summary>
    public static string? WriteBackup(string namePrefix, IEnumerable<(string Slot, string Dir)> folders)
    {
        AppPaths.EnsureDirectories();
        var files = folders
            .Where(f => Directory.Exists(f.Dir))
            .SelectMany(f => Directory.GetFiles(f.Dir, "*", SearchOption.AllDirectories)
                .Select(p => (Path: p, Entry: $"{f.Slot}/{Path.GetRelativePath(f.Dir, p).Replace('\\', '/')}")))
            .ToList();
        if (files.Count == 0) return null;

        var stem = $"{namePrefix}-{DateTime.Now:yyyyMMdd-HHmmss}";
        var final = Path.Combine(AppPaths.Backups, stem + ".zip");
        for (int n = 2; File.Exists(final); n++)
            final = Path.Combine(AppPaths.Backups, $"{stem}-{n}.zip");

        var partial = final + ".partial";
        try
        {
            using (var fs = File.Create(partial))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
                foreach (var (path, entry) in files)
                    zip.CreateEntryFromFile(path, entry, CompressionLevel.Fastest);

            using (var check = ZipFile.OpenRead(partial))
            {
                if (check.Entries.Count != files.Count)
                    throw new IOException("The safety backup could not be verified.");
                foreach (var entry in check.Entries)
                {
                    using var s = entry.Open();
                    s.CopyTo(Stream.Null);
                }
            }
            File.Move(partial, final);
            return final;
        }
        catch
        {
            try { File.Delete(partial); } catch { }
            throw;
        }
    }
}
