namespace ValleyDuo.Services;

/// <summary>Stands in for the Android version, pointing at a temporary folder.</summary>
public static class AppPaths
{
    public static string Root { get; set; } = "";
    public static string Saves => Path.Combine(Root, "desktop", "Saves");
    public static string Internal => Path.Combine(Root, "internal");
    public static string Backups => Path.Combine(Internal, "backups");
    public static string SteamState => Path.Combine(Internal, "steam");

    public static void EnsureDirectories()
    {
        foreach (var dir in new[] { Saves, Backups, SteamState }) Directory.CreateDirectory(dir);
    }
}
