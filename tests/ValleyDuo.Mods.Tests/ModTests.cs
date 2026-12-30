using System.Text.Json;
using ValleyDuo.Services;
using ValleyDuo.Services.Mods;
using Xunit;

public class ModTests
{
    private static InstalledModInfo Mod(string id, string version = "1.0.0", string? needs = null, string? min = null, bool on = true) => new()
    {
        UniqueId = id, Name = id, Version = version, IsEnabled = on, FolderPath = "/Mods/" + id, FolderName = id,
        Dependencies = needs == null ? new() : new() { new ModDependency(needs, min, true) }
    };

    private static void Analyse(IReadOnlyList<InstalledModInfo> mods, List<KnownModStatus>? known = null,
        Dictionary<(string, string), string>? skipped = null, Func<InstalledModInfo, HashSet<string>>? assets = null)
        => ModCompatibility.Analyse(mods, known ?? new(), skipped ?? new(), assets ?? (_ => new()), "4.5.2.5", "1.6.15.24356");

    private static string TempFile(string name, string text)
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(dir, name), text);
        return Path.Combine(dir, name);
    }

    [Theory]
    [InlineData("1.2", "1.2.0", 0)]
    [InlineData("1.10.0", "1.9.9", 1)]
    [InlineData("1.2.0-beta", "1.2.0", -1)]
    [InlineData("1.2.0", "1.2.0-beta.2", 1)]
    [InlineData("1.2.0-beta.2", "1.2.0-beta.10", -1)]
    [InlineData("v2.0+build", "2.0.0", 0)]
    public void ComparesVersions(string a, string b, int expected) => Assert.Equal(expected, ModVersion.Compare(a, b));

    [Fact]
    public void ReportsEachKindOfRequirement()
    {
        var mods = new[] { Mod("ok"), Mod("old"), Mod("off", on: false), Mod("a", needs: "ok"), Mod("b", needs: "old", min: "2.0"), Mod("c", needs: "off"), Mod("d", needs: "gone") };
        Analyse(mods);
        Assert.Equal(new[] { RequirementState.Installed, RequirementState.TooOld, RequirementState.TurnedOff, RequirementState.Missing },
            mods.Skip(3).Select(m => m.Requirements.Single().State));
        Assert.Empty(mods[0].Requirements);
        Assert.All(mods, m => Assert.Empty(m.Problems));
    }

    [Fact]
    public void FlagsOnlyBrokenVersionsAndCarriesThroughTheChain()
    {
        var path = TempFile("metadata.json", """
            { /* note */ "ModData": { "Bad": { "Id": "bad", "~1.5.0 | Status": "AssumeBroken", "~1.5.0 | StatusReasonDetails": "it crashes", }, } }
            """);
        var known = ModCompatibility.LoadKnownStatuses(path);
        var broken = new[] { Mod("bad", "1.5.0"), Mod("x", needs: "bad"), Mod("y", needs: "x"), Mod("fine") };
        Analyse(broken, known);
        Assert.Contains("it crashes", broken[0].Problems.Single().Detail);
        Assert.Contains("Needs bad", broken[1].Problems.Single().Title);
        Assert.Contains("Needs x", broken[2].Problems.Single().Title);
        Assert.Empty(broken[3].Problems);

        var updated = new[] { Mod("bad", "1.5.1") };
        Analyse(updated, known);
        Assert.Empty(updated[0].Problems);
    }

    [Fact]
    public void FlagsCopiesAndNewerSmapi()
    {
        var mods = new[] { Mod("twin"), Mod("twin"), Mod("new") };
        mods[1].FolderName = "Other";
        mods[2].MinimumApiVersion = "4.6.0";
        Analyse(mods);
        Assert.Equal("Installed twice", mods[0].Problems.Single().Title);
        Assert.Contains("'Other'", mods[0].Problems.Single().Detail);
        Assert.Equal("Needs a newer SMAPI", mods[2].Problems.Single().Title);
    }

    [Fact]
    public void FindsPacksThatReplaceTheSameFile()
    {
        var path = TempFile("content.json", """
            { "Changes": [ // comment
              { "Action": "Load", "Target": "Portraits/Abigail, Portraits\\Sam", "FromFile": "a.png" },
              { "Action": "Load", "Target": "Maps/{{Season}}", "FromFile": "a.png" },
              { "Action": "Load", "Target": "Maps/Farm", "FromFile": "a.png", "When": { "Season": "spring" } },
              { "Action": "Load", "Target": "Maps/Town", "Priority": "Low", "FromFile": "a.png" },
              { "Action": "EditImage", "Target": "Portraits/Leah", "FromFile": "a.png" }, ] }
            """);
        var assets = ModCompatibility.ReadReplacedAssets(Path.GetDirectoryName(path)!);
        Assert.Equal(new[] { "Portraits/Abigail", "Portraits/Sam" }, assets.Order());

        var mods = new[] { Mod("Pathoschild.ContentPatcher"), Mod("a"), Mod("b"), Mod("c") };
        foreach (var m in mods.Skip(1)) m.ContentPackFor = "Pathoschild.ContentPatcher";
        Analyse(mods, assets: m => m.UniqueId == "c" ? new() : assets);
        Assert.Contains("Conflicts with b", mods[1].Problems.Single().Title);
        Assert.Contains("Conflicts with a", mods[2].Problems.Single().Title);
        Assert.Empty(mods[3].Problems);
    }

    [Fact]
    public void ReadsSkippedModsFromTheLog()
    {
        var skipped = ModCompatibility.ReadSkippedMods(new[]
        {
            "[10:00:00 ERROR SMAPI]    Skipped mods",
            "[10:00:00 ERROR SMAPI]    --------------------------------------------------",
            "[10:00:00 ERROR SMAPI]       - Some Mod 1.2.0 because its DLL couldn't be loaded.",
            "[10:00:00 INFO  SMAPI] Loaded 3 mods:",
            "[10:00:00 INFO  SMAPI]    - Fine 1.0 because reasons"
        });
        Assert.Equal("its DLL couldn't be loaded.", Assert.Single(skipped).Value);
        var mods = new[] { Mod("Some Mod", "1.2.0"), Mod("Some Mod 2", "1.2.0") };
        Analyse(mods, skipped: skipped);
        Assert.Single(mods[0].Problems);
        Assert.Empty(mods[1].Problems);
    }

    [Fact]
    public void KeepsEveryWordOfTheDescription()
    {
        var blocks = ModDescription.Parse("[size=5][b]Title[/b][/size]<br />\nUse a < b &amp; [notatag].[list][*]One[*]Two[/list][img]https://x.test/a.png[/img]After [url=https://x.test/]link[/url][line][url=javascript:alert(1)]bad[/url]");
        Assert.Equal(new[] { DescriptionBlockKind.Text, DescriptionBlockKind.Image, DescriptionBlockKind.Text, DescriptionBlockKind.Divider, DescriptionBlockKind.Text }, blocks.Select(b => b.Kind));
        Assert.Equal("<big><b>Title</b></big><br>Use a &lt; b &amp; [notatag].<br>•&nbsp;One<br>•&nbsp;Two", blocks[0].Content);
        Assert.Equal("https://x.test/a.png", blocks[1].Content);
        Assert.Equal("After <a href=\"https://x.test/\">link</a>", blocks[2].Content);
        Assert.Equal("bad", blocks[4].Content);
    }

    [Fact]
    public void ReadsWebsiteDownloadLinks()
    {
        Assert.Equal(new NxmLink(1915, 12, "a b", "99"), NexusCatalog.ParseNxmLink("nxm://stardewvalley/mods/1915/files/12?key=a%20b&expires=99&user_id=1"));
        Assert.Null(NexusCatalog.ParseNxmLink("nxm://skyrim/mods/1/files/2?key=a"));
    }

    [Fact]
    public void ReadsPicturesFromTheNexusPage()
    {
        using var doc = JsonDocument.Parse("""{"data":{"game_scoped_id":"5","name":"M","description":"d","stats":{"downloads":7},"primary_image":{"url":"https://p"},"gallery_images":[{"url":"https://p"},{"url":"https://q"}]}}""");
        var details = NexusCatalog.ParseDetails(doc.RootElement);
        Assert.Equal(new[] { "https://p", "https://q" }, details.Images);
        Assert.Equal(7, details.Summary.Downloads);
    }

    [Fact]
    public void SaysWhatAModStillNeeds()
    {
        var on = Mod("Content Patcher", "2.0"); on.NexusModId = 1915;
        var off = Mod("SpaceCore", "1.0"); off.IsEnabled = false;
        var needs = ModNeeds.FromNexus(new NexusRequirement[]
        {
            new(1915, "Content Patcher", "Required", ""), new(1348, "SpaceCore", "", ""), new(3231, "Farm Type Manager (FTM)", "Framework Mod", ""),
            new(9, "Extra Portraits", "Optional, for more faces", "")
        }, new[] { on, off });
        Assert.Equal(new[] { NeedState.TurnedOff, NeedState.Missing, NeedState.Ready, NeedState.Missing }, needs.Select(n => n.State));
        Assert.Equal(new[] { false, false, false, true }, needs.Select(n => n.Optional));
        Assert.Equal("", needs[2].Note);
        Assert.Equal("Framework Mod", needs[1].Note);
        Assert.Equal("2 other mods need your attention first", ModNeeds.Headline(needs));
        Assert.Equal("Turn on SpaceCore first", ModNeeds.Headline(needs.Take(1).ToList()));
        Assert.Equal("You have everything it needs", ModNeeds.Headline(needs.Skip(2).ToList()));
        Assert.Equal("No other mods needed", ModNeeds.Headline(needs.Skip(3).ToList()));
    }

    [Theory]
    [InlineData("Optional", true)]
    [InlineData("Not required, but recommended", true)]
    [InlineData("Highly recommended", true)]
    [InlineData("Required, not optional", false)]
    [InlineData("Required", false)]
    [InlineData("", false)]
    public void KnowsOptionalMods(string note, bool optional) => Assert.Equal(optional, ModNeeds.IsOptional(note));
}
