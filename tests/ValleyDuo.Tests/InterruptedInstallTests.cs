using ValleyDuo.Services;

namespace ValleyDuo.Tests;

/// <summary>What the launcher finds at the next start after it was closed in the middle of something.</summary>
[Collection("files")]
public sealed class InterruptedInstallTests : LauncherFolder
{
    private static void AddGame()
    {
        foreach (var dll in new[] { "Stardew Valley.dll", "StardewValley.GameData.dll", "xTile.dll" })
            Write(Path.Combine(AppPaths.GameFiles, dll), "dll");
        Directory.CreateDirectory(AppPaths.GameContent);
    }

    [Fact]
    public void A_half_finished_game_download_is_not_ready_to_play()
    {
        AddGame();
        Assert.True(AppPaths.HasValidGameFiles);

        Write(AppPaths.GameFilesUnfinished, "");

        Assert.False(AppPaths.HasValidGameFiles);
    }

    [Fact]
    public async Task Importing_again_makes_an_unfinished_game_playable()
    {
        AddGame();
        Write(AppPaths.GameFilesUnfinished, "");
        var pc = Path.Combine(Temp, "pc");
        Write(Path.Combine(pc, "Stardew Valley.dll"), "new");
        Write(Path.Combine(pc, "Content", "a.xnb"), "x");

        await SetupService.ImportGameFilesFromFolderAsync(pc);

        Assert.True(AppPaths.HasValidGameFiles);
        Assert.Equal("new", File.ReadAllText(Path.Combine(AppPaths.GameFiles, "Stardew Valley.dll")));
    }

    [Fact]
    public async Task Importing_the_game_folder_into_itself_leaves_it_playable()
    {
        AddGame();

        await Assert.ThrowsAsync<IOException>(() => SetupService.ImportGameFilesFromFolderAsync(AppPaths.GameFiles + "/"));

        Assert.True(AppPaths.HasValidGameFiles);
    }

    [Fact]
    public void A_mod_lost_in_the_middle_of_an_update_comes_back()
    {
        var target = Path.Combine(AppPaths.Mods, "Group", "ModA");
        var work = Path.Combine(AppPaths.Updates, "mod_stage_1");
        Write(Path.Combine(work, "swap0", "config.json"), "mine");
        Write(Path.Combine(work, "swap0.txt"), target);

        ModManagerService.CleanUpInterruptedInstalls();

        Assert.Equal("mine", File.ReadAllText(Path.Combine(target, "config.json")));
        Assert.False(Directory.Exists(work));
    }

    [Fact]
    public void A_finished_update_is_not_undone()
    {
        var target = Path.Combine(AppPaths.Mods, "ModA");
        var work = Path.Combine(AppPaths.Updates, "mod_stage_1");
        Write(Path.Combine(target, "a.dll"), "v2");
        Write(Path.Combine(work, "swap0", "a.dll"), "v1");
        Write(Path.Combine(work, "swap0.txt"), target);

        ModManagerService.CleanUpInterruptedInstalls();

        Assert.Equal("v2", File.ReadAllText(Path.Combine(target, "a.dll")));
        Assert.False(Directory.Exists(work));
    }

    [Fact]
    public void An_old_version_that_cannot_be_put_back_is_kept()
    {
        var work = Path.Combine(AppPaths.Updates, "mod_stage_1");
        Write(Path.Combine(work, "swap0", "a.dll"), "v1"); // no note saying where it belongs

        ModManagerService.CleanUpInterruptedInstalls();

        Assert.True(File.Exists(Path.Combine(work, "swap0", "a.dll")));
    }

    [Fact]
    public void Unreadable_settings_are_kept_before_defaults_replace_them()
    {
        Write(AppPaths.LauncherConfigFile, "{ broken");

        ConfigManager.Load();
        ConfigManager.Save();

        Assert.Equal("{ broken", File.ReadAllText(AppPaths.LauncherConfigFile + ".unreadable"));
        Assert.Empty(Directory.GetFiles(AppPaths.Internal, "*.tmp"));
    }
}
