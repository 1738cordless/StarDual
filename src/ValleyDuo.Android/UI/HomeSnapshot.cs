using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ValleyDuo.Services;

namespace ValleyDuo.UI;

/// <summary>
/// Everything the home screen shows that has to be read from storage: mods, saves, the log and the setup state.
/// Reading it takes long enough with many mods to make going back to the home screen stutter, so the last result is
/// shown straight away while a fresh one is read in the background.
/// </summary>
public sealed record HomeSnapshot(
    bool IsReadyToPlay,
    bool HasGameFiles,
    bool HasSmapi,
    bool HasEssentialPack,
    bool HasCompanionMod,
    bool HasCinderboxData,
    int ModsOn,
    int ModsInstalled,
    int ModUpdates,
    int Farms,
    string? FarmName,
    string? FarmDate,
    string? FarmDetails,
    bool HasLog,
    bool HasCrash,
    int LogErrors,
    int LogWarnings)
{
    private static HomeSnapshot? _last;
    private static Action? _whenChanged;
    private static bool _reading;
    private static bool _again;

    /// <summary>The last known state. When the app opens, that is what it showed before it was closed.</summary>
    public static HomeSnapshot Latest => _last ??= ReadSaved() ?? Read();

    private static string SavedFile => Path.Combine(Android.App.Application.Context.CacheDir!.AbsolutePath, "home.json");

    private static HomeSnapshot? ReadSaved()
    {
        try
        {
            if (!File.Exists(SavedFile) || JsonSerializer.Deserialize<HomeSnapshot>(File.ReadAllText(SavedFile)) is not { } saved) return null;
            // These decide what the Play button does, and are quick to check.
            var setup = SetupService.Inspect();
            return saved with
            {
                IsReadyToPlay = setup.IsReadyToPlay, HasGameFiles = setup.HasGameFiles, HasSmapi = setup.HasSmapi,
                HasEssentialPack = setup.HasEssentialPack, HasCompanionMod = setup.HasValleyDuoMod, HasCinderboxData = setup.HasCinderboxData
            };
        }
        catch { return null; }
    }

    private static void KeepForNextTime(HomeSnapshot snapshot)
    {
        try { File.WriteAllText(SavedFile, JsonSerializer.Serialize(snapshot)); } catch { }
    }

    /// <summary>
    /// Reads everything again off the main thread, and calls back only if something is different. Call it on the main
    /// thread; the callback runs there too. A call during a read makes it read once more, to not miss a change.
    /// </summary>
    public static async void Refresh(Action onChanged)
    {
        _whenChanged -= onChanged;
        _whenChanged += onChanged;
        _again = true;
        if (_reading) return;
        _reading = true;

        var before = _last;
        try
        {
            while (_again)
            {
                _again = false;
                _last = await Task.Run(() =>
                {
                    var now = Read();
                    if (now != before || !File.Exists(SavedFile)) KeepForNextTime(now);
                    return now;
                });
            }
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("ValleyDuo.Home", $"Home screen refresh failed: {ex.Message}");
        }
        _reading = false;

        var callbacks = _whenChanged;
        _whenChanged = null;
        if (_last != before) callbacks?.Invoke();
    }

    private static HomeSnapshot Read()
    {
        var setup = SetupService.Inspect();
        var mods = ModManagerService.ScanInstalledMods();
        var saves = SaveManagerService.ListSaves();
        var log = LogService.ReadLatestLog(400);
        GameExitLog.Check(Android.App.Application.Context);
        var farm = saves.FirstOrDefault();
        string? date = farm == null ? null : $"{Capitalised(farm.Season)} {farm.Day}, Year {farm.Year}";

        return new HomeSnapshot(
            setup.IsReadyToPlay, setup.HasGameFiles, setup.HasSmapi, setup.HasEssentialPack, setup.HasValleyDuoMod, setup.HasCinderboxData,
            mods.Count(m => m.IsEnabled),
            mods.Count,
            mods.Count(m => !string.IsNullOrEmpty(m.AvailableUpdateVersion)),
            saves.Count,
            farm?.FarmName,
            date,
            farm == null ? null : string.Join("  •  ", new[]
            {
                farm.FarmerName,
                date,
                string.IsNullOrEmpty(farm.PlayTimeFormatted) ? null : $"{farm.PlayTimeFormatted} played",
                farm.Money > 0 ? $"{farm.Money:N0}g" : null
            }.Where(part => !string.IsNullOrEmpty(part))),
            log.Exists,
            File.Exists(Path.Combine(AppPaths.Logs, "last-crash.txt")),
            log.ErrorCount,
            log.WarningCount);
    }

    private static string Capitalised(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
