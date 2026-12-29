using System.IO.Compression;
using ValleyDuo.Services;

namespace ValleyDuo.Tests;

/// <summary>SMAPI loads neither copy of a mod that is installed twice, so most of these check that an update replaces the old one.</summary>
[Collection("files")]
public sealed class ModInstallerTests : LauncherFolder
{
    private static string Mod(string path) => Path.Combine(AppPaths.Mods, path);

    private static string Manifest(string id, bool pack = false) =>
        $$"""{ "Name": "{{id}}", "UniqueID": "{{id}}", "Version": "1.0.0" {{(pack ? """, "ContentPackFor": { "UniqueID": "Pathoschild.ContentPatcher" }""" : "")}} }""";

    private static Task<ModInstallResult> Install(string name, params (string Path, string Text)[] files)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, text) in files)
                using (var w = new StreamWriter(zip.CreateEntry(path).Open()))
                    w.Write(text);
        ms.Position = 0;
        return ModManagerService.InstallModArchiveDetailedAsync(ms, name);
    }

    [Fact]
    public async Task An_update_with_another_folder_name_replaces_the_old_version()
    {
        await Install("a.zip", ("ModA/manifest.json", Manifest("x.a")), ("ModA/A.dll", "v1"), ("ModA/A.pdb", "v1"));
        Write(Mod("ModA/config.json"), "mine");
        Write(Mod("ModA/data/save.json"), "progress");

        await Install("a2.zip", ("ModA 2.0/manifest.json", Manifest("X.A")), ("ModA 2.0/A.dll", "v2"), ("ModA 2.0/config.json", "default"));

        Assert.Equal(Mod("ModA"), Assert.Single(Directory.GetDirectories(AppPaths.Mods)));
        Assert.Equal("v2", File.ReadAllText(Mod("ModA/A.dll")));
        Assert.Equal("mine", File.ReadAllText(Mod("ModA/config.json")));
        Assert.Equal("progress", File.ReadAllText(Mod("ModA/data/save.json")));
        Assert.False(File.Exists(Mod("ModA/A.pdb")));
    }

    [Fact]
    public async Task A_switched_off_mod_in_a_group_is_updated_where_it_is()
    {
        Write(Mod("Group/.Mine/manifest.json"), Manifest("x.a"));

        var result = await Install("a.zip", ("ModA/manifest.json", Manifest("x.a")), ("ModA/A.dll", "v2"));

        Assert.True(File.Exists(Mod("Group/.Mine/A.dll")));
        Assert.False(Directory.Exists(Mod("ModA")));
        Assert.Single(result.Notes);
    }

    [Fact]
    public async Task A_second_copy_is_moved_to_the_backups()
    {
        Write(Mod("ModA/manifest.json"), Manifest("x.a"));
        Write(Mod("ModA copy/manifest.json"), Manifest("x.a"));

        await Install("a.zip", ("ModA/manifest.json", Manifest("x.a")));

        Assert.Single(Directory.GetDirectories(AppPaths.Mods));
        Assert.Single(Directory.GetDirectories(AppPaths.ReplacedMods));
    }

    [Fact]
    public async Task Files_dropped_by_a_content_pack_are_kept_in_the_backups()
    {
        await Install("p.zip", ("P/manifest.json", Manifest("x.p", pack: true)), ("P/old.png", "old"));
        await Install("p.zip", ("P/manifest.json", Manifest("x.p", pack: true)));

        Assert.False(File.Exists(Mod("P/old.png")));
        Assert.Single(Directory.GetFiles(AppPaths.ReplacedMods, "old.png", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Only_one_of_several_versions_is_installed()
    {
        var result = await Install("v.zip", ("Option A/V/manifest.json", Manifest("x.v")), ("Option B/V/manifest.json", Manifest("x.v")));

        Assert.Single(Directory.GetDirectories(AppPaths.Mods));
        Assert.Single(result.Notes);
    }

    [Fact]
    public async Task Two_mods_with_the_same_folder_name_are_both_kept()
    {
        await Install("a.zip", ("Mod/manifest.json", Manifest("x.a")));
        await Install("b.zip", ("Mod/manifest.json", Manifest("x.b")));

        Assert.Equal(2, Directory.GetDirectories(AppPaths.Mods).Length);
    }

    [Theory]
    [InlineData("Characters/Abigail.xnb", "XNB")]
    [InlineData("preset.fx", "ReShade")]
    [InlineData("SMAPI/install on Windows.bat", "already includes")]
    [InlineData("Mod/manifest.json", "damaged")]
    public async Task Explains_what_can_not_be_installed(string file, string reason)
    {
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => Install("x.zip", (file, "x")));

        Assert.Contains(reason, error.Message);
        Assert.Empty(Directory.GetDirectories(AppPaths.Mods));
    }

    [Fact]
    public void Settings_saved_by_the_game_are_read_back()
    {
        ConfigManager.Load();
        ConfigManager.Save();
        Assert.False(ConfigManager.ReloadIfChangedByGame());

        var text = File.ReadAllText(AppPaths.LauncherConfigFile);
        File.WriteAllText(AppPaths.LauncherConfigFile, text);
        File.SetLastWriteTimeUtc(AppPaths.LauncherConfigFile, DateTime.UtcNow.AddSeconds(5));

        Assert.True(ConfigManager.ReloadIfChangedByGame());
        Assert.False(ConfigManager.ReloadIfChangedByGame());
    }
}
