using Android.App;
using ValleyDuo.Services;

namespace ValleyDuo.Tests;

[Collection("files")]
public sealed class LogTests : LauncherFolder
{
    [Fact]
    public void Counts_problems_and_keeps_stack_traces_with_their_error()
    {
        Write(AppPaths.SmapiLatestLog, """
            [10:00:00 INFO  SMAPI] SMAPI 4.5.2 with Stardew Valley 1.6.15
            [10:00:01 WARN  SMAPI] Something looks odd
            [10:00:02 ERROR Some Mod] It broke
               at Some.Method()
            """);

        var log = LogService.ReadLatestLog();

        Assert.Equal(1, log.WarningCount);
        Assert.Equal(1, log.ErrorCount);
        Assert.Equal(3, log.Entries.Count);
        Assert.Equal("Some Mod", log.Entries[2].Source);
        Assert.Contains("at Some.Method()", log.Entries[2].Message);
    }

    [Fact]
    public void Finds_mod_updates_listed_by_SMAPI()
    {
        Write(AppPaths.SmapiLatestLog, """
            [10:00:00 ALERT SMAPI] You can update 1 mod:
            [10:00:00 ALERT SMAPI]    Lookup Anything 1.47.0: https://smapi.io/mods#Lookup_Anything (you have 1.46.0)
            [10:00:01 INFO  SMAPI] Type 'help' for help
            """);

        var update = Assert.Single(LogService.ParseModUpdatesFromLatestLog());

        Assert.Equal("Lookup Anything", update.Key);
        Assert.Equal("1.47.0", update.Value.Version);
    }

    [Fact]
    public void A_missing_log_is_not_an_error() => Assert.False(LogService.ReadLatestLog().Exists);

    [Theory]
    [InlineData("Stardew Valley.dll is damaged. BadImageFormatException: PE image", "A game file is damaged")]
    [InlineData("Your game files are Stardew Valley 1.5.6, but mods need 1.6.14 or later. Download", "Your game is too old for mods")]
    public void Bad_game_files_are_not_blamed_on_mods(string crash, string title)
        => Assert.Equal(title, LogExplainer.ExplainCrash(crash).Title);

    [Theory]
    [InlineData(ApplicationExitInfoReason.LowMemory, 0, "Android closed the game to free memory")]
    [InlineData(ApplicationExitInfoReason.Anr, 0, "The game froze and was closed")]
    [InlineData(ApplicationExitInfoReason.Crash, 0, "The game crashed while it was running")]
    [InlineData(ApplicationExitInfoReason.ExitSelf, 1, "The game crashed while it was running")]
    public void Says_why_the_game_closed_by_itself(ApplicationExitInfoReason reason, int status, string title)
    {
        GameExitLog.Report(GameExitLog.Describe(reason, status)!, DateTime.UtcNow);

        Assert.Equal(title, LogExplainer.ExplainCrash(File.ReadAllText(Path.Combine(AppPaths.Logs, "last-crash.txt"))).Title);
    }

    [Theory]
    [InlineData(ApplicationExitInfoReason.ExitSelf, 0)]
    [InlineData(ApplicationExitInfoReason.Signaled, 9)]
    [InlineData(ApplicationExitInfoReason.UserRequested, 0)]
    public void Closing_the_game_normally_is_not_a_crash(ApplicationExitInfoReason reason, int status)
        => Assert.Null(GameExitLog.Describe(reason, status));

    [Fact]
    public void A_crash_that_was_already_explained_is_left_alone()
    {
        var file = Path.Combine(AppPaths.Logs, "last-crash.txt");
        Write(file, "Stardew Valley.dll is damaged.");

        GameExitLog.Report("crashed", DateTime.UtcNow);

        Assert.Equal("Stardew Valley.dll is damaged.", File.ReadAllText(file));
    }
}
