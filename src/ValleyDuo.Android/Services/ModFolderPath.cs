using System;
using System.IO;

namespace ValleyDuo.Services;

/// <summary>Finds where a mod's file goes when the player may have switched the mod off, which adds a dot to its folder's name.</summary>
public static class ModFolderPath
{
    /// <summary>Turns "Group/Mod/file.dll" into a path under <paramref name="modsDir"/>, using "Group/.Mod" if only that exists.</summary>
    public static string Resolve(string modsDir, string relativePath)
    {
        var parts = relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        var path = modsDir;
        foreach (var part in parts)
        {
            var plain = Path.Combine(path, part);
            var off = Path.Combine(path, "." + part);
            path = !Directory.Exists(plain) && Directory.Exists(off) ? off : plain;
        }
        return path;
    }
}
