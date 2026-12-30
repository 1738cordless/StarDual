using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ValleyDuo.Tests;

public sealed class SourceTests
{
    private static readonly string Root = FindRoot();

    private static string FindRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    /// <summary>
    /// GitHub can't compile the dual-screen mod, because that needs the game's own files.
    /// This catches broken syntax only. Wrong names and types still need a build on the PC.
    /// </summary>
    [Fact]
    public void The_dual_screen_mod_has_no_syntax_errors()
    {
        var options = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: ["ANDROID_SCREEN"]);
        var files = Directory.GetFiles(Path.Combine(Root, "src", "ValleyDuo.Mod"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj)[\\/]")).ToList();

        var errors = files
            .SelectMany(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), options, f).GetDiagnostics())
            .Where(d => d.Severity == DiagnosticSeverity.Error);

        Assert.NotEmpty(files);
        Assert.Empty(errors);
    }

    [Fact]
    public void The_mod_has_the_same_version_in_both_places()
    {
        var mod = Path.Combine(Root, "src", "ValleyDuo.Mod");
        var manifest = Regex.Match(File.ReadAllText(Path.Combine(mod, "manifest.json")), "\"Version\": \"([^\"]+)\"").Groups[1].Value;
        var project = Regex.Match(File.ReadAllText(Path.Combine(mod, "ValleyDuo.Mod.csproj")), "<Version>([^<]+)</Version>").Groups[1].Value;

        Assert.NotEqual("", manifest);
        Assert.Equal(manifest, project);
    }

    /// <summary>With singleTask, Android closes the running game when the app icon is tapped, and the day is lost.</summary>
    [Fact]
    public void Opening_the_launcher_does_not_close_the_running_game()
    {
        var app = Path.Combine(Root, "src", "ValleyDuo.Android");
        var manifest = System.Xml.Linq.XDocument.Load(Path.Combine(app, "Properties", "AndroidManifest.xml"));
        System.Xml.Linq.XNamespace android = "http://schemas.android.com/apk/res/android";
        var launcher = manifest.Descendants("activity")
            .Single(a => a.Attribute(android + "name")!.Value.EndsWith(".MainActivity"));

        Assert.Equal("singleTop", launcher.Attribute(android + "launchMode")!.Value);
        Assert.Contains("LaunchMode = LaunchMode.SingleTop", File.ReadAllText(Path.Combine(app, "MainActivity.cs")));
        Assert.DoesNotContain("ActivityFlags.ClearTop", File.ReadAllText(Path.Combine(app, "Services", "KeepAliveService.cs")));
    }

    /// <summary>Better Keyboard trusts the sizes of any type with this name, so a stand-in moves its letters off their keys.</summary>
    [Fact]
    public void The_app_does_not_pretend_to_have_the_keyboard_font_helper()
    {
        var bridge = File.ReadAllText(Path.Combine(Root, "src", "ValleyDuo.Android", "GameHost", "CinderboxCompatBridge.cs"));

        Assert.DoesNotContain("class FontHelper", bridge);
    }
}
