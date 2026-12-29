using System.IO.Compression;
using ValleyDuo.Services;

namespace ValleyDuo.Tests;

[Collection("files")]
public sealed class ModManagerTests : LauncherFolder
{
    private static void AddMod(string folder, string manifest) =>
        Write(Path.Combine(AppPaths.Mods, folder, "manifest.json"), manifest);

    private static MemoryStream Zip(params (string Name, string Text)[] files)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in files)
                using (var w = new StreamWriter(zip.CreateEntry(name).Open()))
                    w.Write(text);
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void Reads_a_manifest_with_comments_and_trailing_commas()
    {
        AddMod("Lookup", """
            {
              // written by hand
              "Name": "Lookup Anything", /* block */
              "UniqueID": "Pathoschild.LookupAnything",
              "Version": "1.46.0",
              "UpdateKeys": [ "Nexus:541", ],
            }
            """);

        var mod = Assert.Single(ModManagerService.ScanInstalledMods());

        Assert.Equal("Lookup Anything", mod.Name);
        Assert.Equal("1.46.0", mod.Version);
        Assert.Equal(541, mod.NexusModId);
        Assert.True(mod.IsEnabled);
    }

    [Fact]
    public void Reports_only_required_mods_that_are_missing()
    {
        AddMod("Installed", """{ "Name": "A", "UniqueID": "a.installed" }""");
        AddMod("Pack", """
            {
              "Name": "Pack", "UniqueID": "my.pack",
              "ContentPackFor": { "UniqueID": "Pathoschild.ContentPatcher" },
              "Dependencies": [
                { "UniqueID": "A.Installed" },
                { "UniqueID": "b.optional", "IsRequired": false },
                { "UniqueID": "c.required", "IsRequired": true }
              ]
            }
            """);

        var pack = ModManagerService.ScanInstalledMods().Single(m => m.UniqueId == "my.pack");

        Assert.Equal(new[] { "Pathoschild.ContentPatcher", "c.required" }, pack.MissingDependencies);
    }

    [Fact]
    public void A_switched_off_mod_does_not_count_as_installed()
    {
        AddMod(".Framework", """{ "Name": "Framework", "UniqueID": "the.framework" }""");
        AddMod("User", """{ "Name": "User", "UniqueID": "the.user", "Dependencies": [ { "UniqueID": "the.framework" } ] }""");

        var mods = ModManagerService.ScanInstalledMods();

        Assert.False(mods.Single(m => m.UniqueId == "the.framework").IsEnabled);
        Assert.Equal(new[] { "the.framework" }, mods.Single(m => m.UniqueId == "the.user").MissingDependencies);
    }

    [Fact]
    public void Switching_a_mod_off_and_on_keeps_its_files()
    {
        AddMod("Thing", """{ "Name": "Thing", "UniqueID": "a.thing" }""");
        var mod = ModManagerService.ScanInstalledMods().Single();

        Assert.True(ModManagerService.ToggleModEnabled(mod));
        Assert.False(ModManagerService.ScanInstalledMods().Single().IsEnabled);
        Assert.True(ModManagerService.ToggleModEnabled(mod));
        Assert.True(ModManagerService.ScanInstalledMods().Single().IsEnabled);
        Assert.True(File.Exists(Path.Combine(AppPaths.Mods, "Thing", "manifest.json")));
    }

    [Fact]
    public async Task Updating_a_mod_keeps_the_players_config()
    {
        AddMod("Thing", """{ "Name": "Thing", "UniqueID": "a.thing", "Version": "1.0" }""");
        Write(Path.Combine(AppPaths.Mods, "Thing", "config.json"), "mine");

        await ModManagerService.InstallModArchiveAsync(Zip(
            ("Thing/manifest.json", """{ "Name": "Thing", "UniqueID": "a.thing", "Version": "2.0" }"""),
            ("Thing/config.json", "default")), "Thing.zip");

        Assert.Equal("2.0", ModManagerService.ScanInstalledMods().Single().Version);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(AppPaths.Mods, "Thing", "config.json")));
    }

    [Fact]
    public async Task An_archive_cannot_write_outside_the_mods_folder()
    {
        await ModManagerService.InstallModArchiveAsync(Zip(
            ("Thing/manifest.json", """{ "Name": "Thing", "UniqueID": "a.thing" }"""),
            ("Thing/../../../escaped.txt", "bad")), "Thing.zip");

        Assert.Empty(Directory.GetFiles(Temp, "escaped.txt", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task An_archive_without_a_mod_is_refused() =>
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ModManagerService.InstallModArchiveAsync(Zip(("readme.txt", "hi")), "x.zip"));

    private static Dictionary<string, bool> OnOff() => ModManagerService.ScanInstalledMods().ToDictionary(m => m.UniqueId, m => m.IsEnabled);

    [Fact]
    public void Turning_on_one_mod_in_a_switched_off_folder_leaves_the_others_off()
    {
        AddMod(".Group/Pack/Wanted", """{ "Name": "Wanted", "UniqueID": "a.wanted" }""");
        AddMod(".Group/Pack/Beside", """{ "Name": "Beside", "UniqueID": "a.beside" }""");
        AddMod(".Group/Other", """{ "Name": "Other", "UniqueID": "a.other" }""");
        AddMod("Alone", """{ "Name": "Alone", "UniqueID": "a.alone" }""");
        var mod = ModManagerService.ScanInstalledMods().Single(m => m.UniqueId == "a.wanted");

        Assert.True(ModManagerService.ToggleModEnabled(mod));

        Assert.True(mod.IsEnabled);
        Assert.Equal(Path.Combine(AppPaths.Mods, "Group", "Pack", "Wanted"), mod.FolderPath);
        Assert.Equal(new Dictionary<string, bool> { ["a.wanted"] = true, ["a.beside"] = false, ["a.other"] = false, ["a.alone"] = true }, OnOff());
    }

    [Fact]
    public void Turning_on_a_mod_that_is_off_twice_works()
    {
        AddMod(".Group/.Wanted", """{ "Name": "Wanted", "UniqueID": "a.wanted" }""");

        ModManagerService.ToggleModEnabled(Assert.Single(ModManagerService.ScanInstalledMods()));

        Assert.True(OnOff()["a.wanted"]);
    }

    [Fact]
    public void Two_folders_with_one_name_change_nothing()
    {
        AddMod(".Group/Wanted", """{ "Name": "Wanted", "UniqueID": "a.wanted" }""");
        AddMod(".Group/Beside", """{ "Name": "Beside", "UniqueID": "a.beside" }""");
        AddMod("Group/Other", """{ "Name": "Other", "UniqueID": "a.other" }""");
        var mod = ModManagerService.ScanInstalledMods().Single(m => m.UniqueId == "a.wanted");

        Assert.Throws<IOException>(() => ModManagerService.ToggleModEnabled(mod));

        Assert.Equal(new Dictionary<string, bool> { ["a.wanted"] = false, ["a.beside"] = false, ["a.other"] = true }, OnOff());
    }
}
