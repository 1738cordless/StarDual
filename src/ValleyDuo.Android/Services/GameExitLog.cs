using System;
using System.IO;
using System.Linq;
using Android.App;
using Android.Content;
using Android.OS;

namespace ValleyDuo.Services;

/// <summary>
/// Finds out why the game closed when nobody closed it. The game runs in its own process, so when that dies it can't say
/// anything itself. Android remembers the reason (since Android 11), and the launcher turns it into last-crash.txt.
/// </summary>
public static class GameExitLog
{
    private const string Store = "game-exits", LastSeen = "last-seen";

    /// <summary>The exception that is about to end the game, written by the game itself.</summary>
    private static string DetailsFile => Path.Combine(AppPaths.Logs, "crash-details.txt");
    private static string CrashFile => Path.Combine(AppPaths.Logs, "last-crash.txt");

    /// <summary>Call in the game's process, so an exception that nothing handles is kept for the launcher.</summary>
    public static void KeepUnhandledExceptions()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => KeepDetails(e.ExceptionObject);
        Android.Runtime.AndroidEnvironment.UnhandledExceptionRaiser += (_, e) => KeepDetails(e.Exception);
    }

    private static void KeepDetails(object? exception)
    {
        try { File.WriteAllText(DetailsFile, $"{exception}"); } catch { }
    }

    /// <summary>Call in the launcher. Looks at the newest time the game closed, once.</summary>
    public static void Check(Context context)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.R) return;
        try
        {
            var manager = (ActivityManager?)context.GetSystemService(Context.ActivityService);
            var exit = manager?.GetHistoricalProcessExitReasons(null, 0, 0).FirstOrDefault(e => e.ProcessName?.EndsWith(":game", StringComparison.Ordinal) == true);

            var store = context.GetSharedPreferences(Store, FileCreationMode.Private)!;
            long seen = store.GetLong(LastSeen, -1), newest = exit?.Timestamp ?? 0;
            if (newest == seen) return;
            store.Edit()!.PutLong(LastSeen, newest)!.Apply();
            // The first look after installing this version: whatever happened before is old news.
            if (seen < 0 || exit == null) return;

            var when = DateTimeOffset.FromUnixTimeMilliseconds(newest).UtcDateTime;
            if (Describe((ApplicationExitInfoReason)exit.Reason, exit.Status) is { } what) Report(what, when);
        }
        catch (Exception ex) { Android.Util.Log.Warn("ValleyDuo.Exit", $"Couldn't read why the game closed: {ex.Message}"); }
    }

    /// <summary>What to write down for a way of closing, or null for a normal one. The game always ends its own process
    /// with a signal, so that isn't a crash. LogExplainer looks for these words.</summary>
    internal static string? Describe(ApplicationExitInfoReason reason, int status) => reason switch
    {
        ApplicationExitInfoReason.LowMemory => "out of memory",
        ApplicationExitInfoReason.Anr => "stopped answering",
        ApplicationExitInfoReason.Crash or ApplicationExitInfoReason.CrashNative => "crashed",
        ApplicationExitInfoReason.ExitSelf when status != 0 => "crashed",
        _ => null
    };

    internal static void Report(string what, DateTime whenUtc)
    {
        // The game already explained this one itself.
        if (File.Exists(CrashFile) && File.GetLastWriteTimeUtc(CrashFile) > whenUtc.AddMinutes(-1)) return;

        var details = what == "crashed" && File.Exists(DetailsFile) && File.GetLastWriteTimeUtc(DetailsFile) > whenUtc.AddMinutes(-1)
            ? File.ReadAllText(DetailsFile) : "";
        File.WriteAllText(CrashFile, $"{whenUtc.ToLocalTime():O}\nThe game closed by itself: {what}\n{details}");
        File.SetLastWriteTimeUtc(CrashFile, whenUtc);
    }
}
