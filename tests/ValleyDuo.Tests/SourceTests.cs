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
}
