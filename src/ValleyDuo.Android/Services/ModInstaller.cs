using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json.Linq;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace ValleyDuo.Services;

public sealed class ModInstallResult
{
    /// <summary>The names of the mods that were installed or updated.</summary>
    public List<string> Installed { get; } = new();

    /// <summary>Things the player should know, in plain words.</summary>
    public List<string> Notes { get; } = new();
}

/// <summary>
/// Puts a downloaded mod archive into the Mods folder the way SMAPI expects to find it.
/// The rule that matters most: SMAPI refuses to load *any* copy of a mod it finds twice. So a mod is recognised by the
/// UniqueID in its manifest, not by its folder name, and an update always goes where the old version is, even if that
/// folder was renamed, put inside another folder, or switched off with a leading dot.
/// Has no Android code, so it can be tested on a PC.
/// </summary>
public static class ModInstaller
{
    private sealed record ModFolder(string Path, string Name, string UniqueId, bool IsContentPack, bool IsDisabled);

    private static readonly string[] ArchiveExtensions = { ".zip", ".7z", ".rar" };

    /// <summary>Installs every mod in an archive.</summary>
    /// <param name="archivePath">The archive on disk.</param>
    /// <param name="displayName">The archive's own file name, used to name a mod that has no folder of its own.</param>
    /// <param name="modsDir">The game's Mods folder.</param>
    /// <param name="workDir">An empty scratch folder on the same drive as <paramref name="modsDir"/>. The caller removes it.</param>
    /// <param name="keepDir">Where files that an update would otherwise throw away are kept.</param>
    public static ModInstallResult Install(
        string archivePath,
        string displayName,
        string modsDir,
        string workDir,
        string keepDir,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        var result = new ModInstallResult();
        var extracted = Path.Combine(workDir, "extracted");
        Directory.CreateDirectory(extracted);
        Directory.CreateDirectory(modsDir);

        progress?.Report($"Extracting {displayName}...");
        Extract(archivePath, extracted, ct);

        var incoming = FindMods(extracted, includeDisabled: false);
        if (incoming.Count == 0 && ExtractInnerArchives(extracted, ct))
            incoming = FindMods(extracted, includeDisabled: false);
        if (incoming.Count == 0)
            throw new InvalidDataException(ExplainNoMods(extracted));

        // Some downloads hold several versions of one mod to choose from. Only one of them can be installed.
        var chosen = new List<ModFolder>();
        foreach (var group in incoming.GroupBy(m => m.UniqueId, StringComparer.OrdinalIgnoreCase))
        {
            var options = group.OrderBy(m => Depth(m.Path)).ThenBy(m => m.Path, StringComparer.OrdinalIgnoreCase).ToList();
            chosen.Add(options[0]);
            if (options.Count > 1)
                result.Notes.Add($"This download has {options.Count} versions of {options[0].Name}, and only one can be used at a time. Installed the one in \"{Path.GetRelativePath(extracted, options[0].Path)}\".");
        }

        var existing = FindMods(modsDir, includeDisabled: true);
        int number = 0;
        foreach (var mod in chosen)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"Installing {mod.Name}...");
            var copies = existing.Where(e => e.UniqueId.Equals(mod.UniqueId, StringComparison.OrdinalIgnoreCase)).ToList();
            InstallOne(mod, copies, extracted, displayName, modsDir, Path.Combine(workDir, "swap" + number++), keepDir, result);
            result.Installed.Add(mod.Name);
        }

        progress?.Report($"Installed {result.Installed.Count} mod(s): {string.Join(", ", result.Installed)}");
        return result;
    }

    /// <summary>Moves a folder out of the way without losing it.</summary>
    /// <returns>The folder's new place.</returns>
    public static string MoveAside(string folder, string keepDir)
    {
        Directory.CreateDirectory(keepDir);
        var name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)).TrimStart('.');
        var target = FreePath(keepDir, name);
        Directory.Move(folder, target);
        return target;
    }

    /// <summary>Finds every mod in a folder, including the ones that are switched off.</summary>
    public static List<(string Path, string UniqueId)> GetMods(string dir)
        => FindMods(dir, includeDisabled: true).Select(m => (m.Path, m.UniqueId)).ToList();

    // ==================== Installing one mod ====================

    private static void InstallOne(ModFolder mod, List<ModFolder> copies, string extracted, string displayName, string modsDir, string swapDir, string keepDir, ModInstallResult result)
    {
        var current = copies.OrderBy(c => c.IsDisabled).ThenBy(c => Depth(c.Path)).FirstOrDefault();

        string target;
        if (current != null)
        {
            target = current.Path;
            CarryOver(current, mod, keepDir, result);
        }
        else
        {
            var name = SamePath(mod.Path, extracted)
                ? CleanName(Path.GetFileNameWithoutExtension(displayName), mod.UniqueId)
                : Path.GetFileName(mod.Path);
            // Another mod can already be using this folder name.
            target = Path.Combine(modsDir, name);
            if (Directory.Exists(target) || File.Exists(target))
                target = FreePath(modsDir, $"{name} ({CleanName(mod.UniqueId, "mod")})");
        }

        // Swap the folders, so that a failure half way leaves the old version working.
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (current != null)
        {
            File.WriteAllText(swapDir + SwapNote, target);
            Directory.Move(target, swapDir);
        }
        try
        {
            Directory.Move(mod.Path, target);
        }
        catch
        {
            if (current != null && !Directory.Exists(target)) Directory.Move(swapDir, target);
            throw;
        }

        // Extra copies that are switched on would stop both from loading.
        foreach (var extra in copies.Where(c => c != current && !c.IsDisabled && Directory.Exists(c.Path)))
        {
            MoveAside(extra.Path, keepDir);
            result.Notes.Add($"{mod.Name} was installed twice, which stops it from loading. The extra copy, \"{Path.GetRelativePath(modsDir, extra.Path)}\", was moved to Valley Duo's backups.");
        }

        if (current?.IsDisabled == true)
            result.Notes.Add($"{mod.Name} was updated and is still switched off.");
    }

    private const string SwapNote = ".txt";

    /// <summary>Puts back every old version in a work folder whose place in Mods is empty, because the update was cut short
    /// or failed. Returns false if one could not be put back, so the caller must keep the folder.</summary>
    public static bool RestoreUnfinishedSwaps(string workDir)
    {
        bool safe = true;
        foreach (var old in Directory.GetDirectories(workDir, "swap*"))
        {
            try
            {
                var target = File.ReadAllText(old + SwapNote);
                if (Directory.Exists(target)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                Directory.Move(old, target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { safe = false; }
        }
        return safe;
    }

    /// <summary>Copies the player's settings and data from the installed version into the new one.</summary>
    private static void CarryOver(ModFolder old, ModFolder updated, string keepDir, ModInstallResult result)
    {
        var shipped = new HashSet<string>(
            FilesIn(updated.Path).Select(f => Path.GetRelativePath(updated.Path, f)),
            StringComparer.OrdinalIgnoreCase);
        string? leftovers = null;

        foreach (var file in FilesIn(old.Path))
        {
            var rel = Path.GetRelativePath(old.Path, file);
            if (rel.Equals("config.json", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var theirs in Directory.GetFiles(updated.Path).Where(f => Path.GetFileName(f).Equals("config.json", StringComparison.OrdinalIgnoreCase)))
                    File.Delete(theirs);
                File.Copy(file, Path.Combine(updated.Path, "config.json"));
                continue;
            }
            if (shipped.Contains(rel)) continue;

            // Code from the old version must go: an old .pdb no longer matches, and an old library can shadow a new one.
            if (Path.GetExtension(file).ToLowerInvariant() is ".dll" or ".pdb") continue;

            if (!old.IsContentPack)
            {
                // Mods with code keep data next to their files.
                CopyFile(file, Path.Combine(updated.Path, rel));
                continue;
            }

            // Frameworks such as Alternative Textures load whatever is in a content pack, so files the new version
            // dropped would come back. The player may have added them by hand, though, so they are kept elsewhere.
            leftovers ??= FreePath(keepDir, Path.GetFileName(old.Path).TrimStart('.') + " - old files");
            CopyFile(file, Path.Combine(leftovers, rel));
        }

        if (leftovers != null)
            result.Notes.Add($"The new version of {updated.Name} no longer uses some old files. They were saved in Valley Duo's backups as \"{Path.GetFileName(leftovers)}\".");
    }

    // ==================== Finding mods ====================

    /// <summary>Finds mods the way SMAPI does: a folder with a manifest is a mod, and nothing inside it is looked at.</summary>
    private static List<ModFolder> FindMods(string root, bool includeDisabled)
    {
        var found = new List<ModFolder>();
        Search(root, false);
        return found;

        void Search(string dir, bool disabled)
        {
            string? manifest;
            string[] subs;
            try
            {
                manifest = Directory.EnumerateFiles(dir).FirstOrDefault(f => Path.GetFileName(f).Equals("manifest.json", StringComparison.OrdinalIgnoreCase));
                subs = Directory.GetDirectories(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }

            if (manifest != null && ReadManifest(dir, manifest, disabled) is { } mod)
            {
                found.Add(mod);
                return;
            }

            foreach (var sub in subs.OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(sub);
                if (name.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase)) continue;
                bool off = disabled || name.StartsWith('.');
                if (off && !includeDisabled) continue;
                Search(sub, off);
            }
        }
    }

    private static ModFolder? ReadManifest(string dir, string manifestPath, bool disabled)
    {
        try
        {
            // The same JSON reader as SMAPI, so it accepts the same comments and trailing commas.
            var json = JObject.Parse(File.ReadAllText(manifestPath));
            var id = Text(json, "UniqueID");
            if (string.IsNullOrWhiteSpace(id)) return null;
            bool pack = json.GetValue("ContentPackFor", StringComparison.OrdinalIgnoreCase) is JObject;
            return new ModFolder(dir, Text(json, "Name") ?? Path.GetFileName(dir), id.Trim(), pack, disabled);
        }
        catch (Exception ex) when (ex is Newtonsoft.Json.JsonException or IOException or UnauthorizedAccessException) { return null; }

        static string? Text(JObject o, string name)
            => o.GetValue(name, StringComparison.OrdinalIgnoreCase) is JValue { Value: string s } ? s : null;
    }

    private static string ExplainNoMods(string extracted)
    {
        var names = FilesIn(extracted).Select(f => Path.GetFileName(f)!).ToList();
        bool Has(string name) => names.Contains(name, StringComparer.OrdinalIgnoreCase);
        bool HasType(params string[] ext) => names.Any(n => ext.Contains(Path.GetExtension(n), StringComparer.OrdinalIgnoreCase));

        if (Has("install on Windows.bat") || Has("install on Linux.sh"))
            return "This is the PC installer for SMAPI. Valley Duo already includes its own SMAPI, so you don't need it.";
        if (Has("manifest.json"))
            return "This mod's manifest.json is damaged or has no UniqueID, so SMAPI could not load it. Try downloading the mod again.";
        if (HasType(".fx", ".fxh", ".addonfx"))
            return "This is a ReShade preset. ReShade is a Windows program, so it can't run on Android.";
        if (HasType(".xnb"))
            return "This is an old XNB mod that replaces game files. SMAPI can't load it. Look for a Content Patcher version of it instead.";
        return "There is no SMAPI mod in this file (no manifest.json was found). Check the mod's page for a different download.";
    }

    // ==================== Extracting ====================

    private static void Extract(string archivePath, string destination, CancellationToken ct)
    {
        try
        {
            using var archive = ArchiveFactory.OpenArchive(archivePath, new ReaderOptions());

            if (archive.Type is ArchiveType.GZip or ArchiveType.Tar)
            {
                // A .tar.gz opened as an archive is a single file: the .tar.
                using var file = File.OpenRead(archivePath);
                using var tar = ReaderFactory.OpenReader(file, new ReaderOptions());
                ReadAll(tar, destination, ct);
            }
            else if (archive.IsSolid || archive.Type == ArchiveType.SevenZip)
            {
                // Files here are packed together. Opening them one at a time unpacks everything before each of them again.
                using var reader = archive.ExtractAllEntries();
                ReadAll(reader, destination, ct);
            }
            else
            {
                foreach (var entry in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (entry.IsDirectory || EntryPath(entry.Key, destination) is not { } path) continue;
                    using var source = entry.OpenEntryStream();
                    Save(source, path);
                }
            }
        }
        catch (SharpCompress.Common.CryptographicException)
        {
            throw new InvalidDataException("This archive is locked with a password. Unpack it first, then install it without the password.");
        }
        catch (Exception ex) when (ex is SharpCompressException or InvalidOperationException or EndOfStreamException or IndexOutOfRangeException)
        {
            throw new InvalidDataException("This file could not be opened. The download may be incomplete, or it isn't a .zip, .7z or .rar file.", ex);
        }
    }

    private static void ReadAll(IReader reader, string destination, CancellationToken ct)
    {
        while (reader.MoveToNextEntry())
        {
            ct.ThrowIfCancellationRequested();
            if (reader.Entry.IsDirectory || EntryPath(reader.Entry.Key, destination) is not { } path) continue;
            using var source = reader.OpenEntryStream();
            Save(source, path);
        }
    }

    /// <summary>Unpacks archives that were put inside the archive.</summary>
    private static bool ExtractInnerArchives(string extracted, CancellationToken ct)
    {
        bool any = false;
        foreach (var file in FilesIn(extracted).Where(f => ArchiveExtensions.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList())
        {
            Extract(file, FreePath(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file)), ct);
            any = true;
        }
        return any;
    }

    /// <summary>Where an archive entry goes, or null if it should be skipped or tries to leave the folder.</summary>
    private static string? EntryPath(string? key, string destination)
    {
        var rel = (key ?? "").Replace('\\', '/').TrimStart('/');
        if (rel.Length == 0 || rel.EndsWith('/')) return null;
        var parts = rel.Split('/');
        // Only a whole ".." is a step up. File names like "wait...png" are fine.
        if (parts.Any(p => p == ".." || p.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase))) return null;

        var root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(destination, rel));
        return full.StartsWith(root, StringComparison.Ordinal) ? full : null;
    }

    private static void Save(Stream source, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var target = File.Create(path);
        source.CopyTo(target);
    }

    // ==================== Small helpers ====================

    private static string[] FilesIn(string dir) => Directory.GetFiles(dir, "*", SearchOption.AllDirectories);

    private static void CopyFile(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Copy(from, to, overwrite: true);
    }

    private static int Depth(string path) => path.Count(c => c == Path.DirectorySeparatorChar);

    private static bool SamePath(string a, string b)
        => Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar) == Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar);

    private static string CleanName(string name, string fallback)
    {
        // A leading dot would switch the mod off, and Android's shared storage refuses the characters Windows does.
        var clean = Regex.Replace(name, @"[<>:""/\\|?*\x00-\x1f]", "_").Trim().TrimStart('.').TrimEnd('.', ' ');
        return clean.Length > 0 ? clean : Regex.Replace(fallback, @"[<>:""/\\|?*\x00-\x1f]", "_").TrimStart('.');
    }

    private static string FreePath(string dir, string name)
    {
        var path = Path.Combine(dir, name);
        for (int i = 2; Directory.Exists(path) || File.Exists(path); i++)
            path = Path.Combine(dir, $"{name} ({i})");
        return path;
    }
}
