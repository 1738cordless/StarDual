using ValleyDuo.Services;

namespace ValleyDuo.Tests;

[Collection("files")]
public sealed class SaveTests : LauncherFolder
{
    private static string SaveFile => Path.Combine(AppPaths.Saves, "Robin_123", "Robin_123");

    [Fact]
    public void Reads_the_details_shown_on_a_save_card()
    {
        Write(Path.Combine(AppPaths.Saves, "Robin_123", "SaveGameInfo"),
            "<Farmer><name>Robin</name><farmName>Oak</farmName><money>500</money><dayOfMonthForSaveGame>12</dayOfMonthForSaveGame>" +
            "<seasonForSaveGame>2</seasonForSaveGame><yearForSaveGame>3</yearForSaveGame><millisecondsPlayed>5400000</millisecondsPlayed></Farmer>");

        var save = Assert.Single(SaveManagerService.ListSaves());

        Assert.Equal(("Robin", "Oak Farm", "Fall", 12, 3, 500), (save.FarmerName, save.FarmName, save.Season, save.Day, save.Year, save.Money));
        Assert.Equal("1h 30m", save.PlayTimeFormatted);
    }

    [Fact]
    public void An_unreadable_save_is_still_listed()
    {
        Write(Path.Combine(AppPaths.Saves, "Robin_123", "SaveGameInfo"), "not xml");
        Assert.Equal("Robin", Assert.Single(SaveManagerService.ListSaves()).FarmerName);
    }

    [Fact]
    public async Task A_backup_brings_the_save_back()
    {
        const string good = "<SaveGame>good</SaveGame>";
        Write(SaveFile, good);
        Write(Path.Combine(AppPaths.Saves, "Robin_123", "SaveGameInfo"), "<Farmer><name>Robin</name></Farmer>");
        var zip = await SaveManagerService.BackupAllSavesAsync();
        Write(SaveFile, "damaged");

        await SaveManagerService.RestoreBackupAsync(zip);

        Assert.Equal(good, File.ReadAllText(SaveFile));
    }
}
