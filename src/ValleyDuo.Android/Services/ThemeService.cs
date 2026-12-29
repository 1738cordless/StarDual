using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Android.Graphics;
using Path = System.IO.Path;

namespace ValleyDuo.Services;

/// <summary>
/// Minimal, calm, architectural theme definitions for Valley Duo (v0.17).
/// 4 true-black #000000 OLED palettes with muted natural tones,
/// plus 4 ultra-chill low-contrast matte console palettes.
/// Editable JSON stored in /storage/emulated/0/ValleyDuo/valleyduo-internal/themes/*.json
/// </summary>
public sealed class ValleyTheme
{
    public string Id { get; set; } = "oled_ink";
    public string Name { get; set; } = "OLED Ink";
    public string Category { get; set; } = "OLED";
    public string Description { get; set; } = "Pure #000000 black canvas with soft warm ivory and whisper hairline edges.";
    public bool IsDark { get; set; } = true;

    public string Background { get; set; } = "#000000";
    public string Surface { get; set; } = "#0B0B0D";
    public string SurfaceElevated { get; set; } = "#131317";
    public string Border { get; set; } = "#1F1F26";
    public string Primary { get; set; } = "#EAE6DF";
    public string PrimaryText { get; set; } = "#0D0D0F";
    public string Secondary { get; set; } = "#84A98C";
    public string TextPrimary { get; set; } = "#F2F1EE";
    public string TextSecondary { get; set; } = "#96959B";
    public string TextMuted { get; set; } = "#5E5E66";
    public string Success { get; set; } = "#84A98C";
    public string Warning { get; set; } = "#CBB084";
    public string Danger { get; set; } = "#C97C7C";
    public string NavBackground { get; set; } = "#060608";
    public string HeroGradientStart { get; set; } = "#141418";
    public string HeroGradientEnd { get; set; } = "#0C0D10";

    public Color Parse(string hex)
    {
        try { return Color.ParseColor(hex); }
        catch { return Color.ParseColor("#0B0B0D"); }
    }
}

public static class ThemeService
{
    private const int ThemePaletteRevision = 3;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly string[] ObsoleteBuiltInIds =
    {
        "oled_pure", "oled_glacier", "oled_ember",
        "obsidian_slate", "cedar_night", "nordic_mist", "warm_parchment",
        "oled_obsidian", "oled_sapphire", "oled_emerald", "oled_crimson",
        "midnight_slate", "nordic_frost", "stardew_pine", "ceramic_white"
    };

    private static readonly Dictionary<string, string> LegacyThemeIdMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["oled_pure"] = "oled_ink",
        ["oled_obsidian"] = "oled_ink",
        ["oled_glacier"] = "oled_dusk",
        ["oled_sapphire"] = "oled_dusk",
        ["oled_emerald"] = "oled_moss",
        ["oled_ember"] = "oled_stone",
        ["oled_crimson"] = "oled_stone",
        ["obsidian_slate"] = "quiet_graphite",
        ["midnight_slate"] = "quiet_graphite",
        ["nordic_frost"] = "rainy_morning",
        ["cedar_night"] = "warm_espresso",
        ["stardew_pine"] = "rainy_morning",
        ["nordic_mist"] = "soft_paper",
        ["warm_parchment"] = "soft_paper",
        ["ceramic_white"] = "soft_paper"
    };

    public static readonly ValleyTheme[] BuiltInThemes =
    {
        // ==================== OLED MINIMAL ====================
        new()
        {
            Id = "oled_ink",
            Name = "OLED Ink",
            Category = "OLED",
            Description = "True black monochrome canvas with soft ivory highlights and quiet borders.",
            IsDark = true,
            Background = "#000000",
            Surface = "#0B0B0D",
            SurfaceElevated = "#131317",
            Border = "#1F1F26",
            Primary = "#EAE6DF",
            PrimaryText = "#0D0D0F",
            Secondary = "#84A98C",
            TextPrimary = "#F2F1EE",
            TextSecondary = "#96959B",
            TextMuted = "#5E5E66",
            Success = "#84A98C",
            Warning = "#CBB084",
            Danger = "#C97C7C",
            NavBackground = "#060608",
            HeroGradientStart = "#141418",
            HeroGradientEnd = "#0C0D10"
        },
        new()
        {
            Id = "oled_stone",
            Name = "OLED Warm Stone",
            Category = "OLED",
            Description = "Pure black canvas softened with warm sand accents and muted olive.",
            IsDark = true,
            Background = "#000000",
            Surface = "#0D0C0B",
            SurfaceElevated = "#161412",
            Border = "#25221E",
            Primary = "#CBB89D",
            PrimaryText = "#14110D",
            Secondary = "#8C9E82",
            TextPrimary = "#F2EFEA",
            TextSecondary = "#9D978F",
            TextMuted = "#66615A",
            Success = "#8C9E82",
            Warning = "#CBB084",
            Danger = "#C77D76",
            NavBackground = "#070606",
            HeroGradientStart = "#191613",
            HeroGradientEnd = "#10100E"
        },
        new()
        {
            Id = "oled_dusk",
            Name = "OLED Dusk",
            Category = "OLED",
            Description = "True black canvas with calm evening mist blue and quiet slate.",
            IsDark = true,
            Background = "#000000",
            Surface = "#0A0C10",
            SurfaceElevated = "#12151C",
            Border = "#1F2430",
            Primary = "#9BB1C9",
            PrimaryText = "#0B1018",
            Secondary = "#7D9B9E",
            TextPrimary = "#EEF1F5",
            TextSecondary = "#9099A8",
            TextMuted = "#596170",
            Success = "#7FA696",
            Warning = "#C9B08A",
            Danger = "#C67C82",
            NavBackground = "#05070A",
            HeroGradientStart = "#101520",
            HeroGradientEnd = "#0B1014"
        },
        new()
        {
            Id = "oled_moss",
            Name = "OLED Moss",
            Category = "OLED",
            Description = "True black canvas with soft eucalyptus green and natural linen.",
            IsDark = true,
            Background = "#000000",
            Surface = "#090C0A",
            SurfaceElevated = "#111713",
            Border = "#1D2720",
            Primary = "#8FB39A",
            PrimaryText = "#0A130D",
            Secondary = "#C5BCAA",
            TextPrimary = "#EFF3F0",
            TextSecondary = "#8FA094",
            TextMuted = "#58685E",
            Success = "#8FB39A",
            Warning = "#C9B68D",
            Danger = "#C47D7B",
            NavBackground = "#050806",
            HeroGradientStart = "#0F1712",
            HeroGradientEnd = "#0D120F"
        },

        // ==================== MINIMAL & CHILL ====================
        new()
        {
            Id = "quiet_graphite",
            Name = "Quiet Graphite",
            Category = "Minimal",
            Description = "Matte charcoal canvas with bone white accents and subtle cedar warmth.",
            IsDark = true,
            Background = "#141517",
            Surface = "#1C1D20",
            SurfaceElevated = "#24262B",
            Border = "#2F3238",
            Primary = "#E4E2DD",
            PrimaryText = "#121315",
            Secondary = "#B89B7A",
            TextPrimary = "#F1F0EC",
            TextSecondary = "#9B9DA3",
            TextMuted = "#686A70",
            Success = "#89A990",
            Warning = "#C9B084",
            Danger = "#C97E7E",
            NavBackground = "#17181B",
            HeroGradientStart = "#1F2126",
            HeroGradientEnd = "#191B1E"
        },
        new()
        {
            Id = "rainy_morning",
            Name = "Rainy Morning",
            Category = "Minimal",
            Description = "Desaturated foggy slate with gentle sage and warm oat tones.",
            IsDark = true,
            Background = "#181C1E",
            Surface = "#202528",
            SurfaceElevated = "#293034",
            Border = "#353E43",
            Primary = "#9AB5A2",
            PrimaryText = "#101713",
            Secondary = "#C9BEA9",
            TextPrimary = "#EDF1F0",
            TextSecondary = "#98A4A6",
            TextMuted = "#667376",
            Success = "#9AB5A2",
            Warning = "#CBB78E",
            Danger = "#C78383",
            NavBackground = "#1B2023",
            HeroGradientStart = "#222A2D",
            HeroGradientEnd = "#1D2423"
        },
        new()
        {
            Id = "warm_espresso",
            Name = "Warm Espresso",
            Category = "Minimal",
            Description = "Cozy low-contrast dark walnut with soft cream and terracotta clay.",
            IsDark = true,
            Background = "#171412",
            Surface = "#201C19",
            SurfaceElevated = "#292420",
            Border = "#38312C",
            Primary = "#DFD3C3",
            PrimaryText = "#16120F",
            Secondary = "#B98B73",
            TextPrimary = "#F2ECE4",
            TextSecondary = "#A69B91",
            TextMuted = "#73685F",
            Success = "#8DA688",
            Warning = "#CCA97C",
            Danger = "#C47A72",
            NavBackground = "#1B1715",
            HeroGradientStart = "#26201B",
            HeroGradientEnd = "#1C1815"
        },
        new()
        {
            Id = "soft_paper",
            Name = "Soft Paper",
            Category = "Minimal",
            Description = "Restful warm off-white paper canvas with charcoal ink and muted pine.",
            IsDark = false,
            Background = "#F2F0EB",
            Surface = "#FAF9F6",
            SurfaceElevated = "#EAE6DF",
            Border = "#DAD4C9",
            Primary = "#242320",
            PrimaryText = "#FAF9F6",
            Secondary = "#5C7A65",
            TextPrimary = "#1E1D1B",
            TextSecondary = "#63605A",
            TextMuted = "#969188",
            Success = "#53755E",
            Warning = "#9E7A45",
            Danger = "#A85757",
            NavBackground = "#E9E6DF",
            HeroGradientStart = "#E6E2D8",
            HeroGradientEnd = "#DDE3DC"
        }
    };

    private static bool _themesRefreshedThisSession;

    public static void EnsureDefaultThemesExtracted()
    {
        if (_themesRefreshedThisSession) return;
        _themesRefreshedThisSession = true;

        try
        {
            AppPaths.EnsureDirectories();
            var revFile = Path.Combine(AppPaths.Themes, ".palette_rev");
            int diskRev = 0;
            if (File.Exists(revFile))
                int.TryParse(File.ReadAllText(revFile).Trim(), out diskRev);

            bool upgradingPalette = diskRev < ThemePaletteRevision;
            if (upgradingPalette)
            {
                foreach (var oldId in ObsoleteBuiltInIds)
                {
                    var oldPath = Path.Combine(AppPaths.Themes, $"{oldId}.json");
                    if (File.Exists(oldPath))
                        try { File.Delete(oldPath); } catch { }
                }
            }

            foreach (var t in BuiltInThemes)
            {
                var path = Path.Combine(AppPaths.Themes, $"{t.Id}.json");
                if (upgradingPalette || !File.Exists(path))
                    File.WriteAllText(path, JsonSerializer.Serialize(t, JsonOpts));
            }

            if (upgradingPalette)
                File.WriteAllText(revFile, ThemePaletteRevision.ToString());
        }
        catch { }
    }

    private static List<ValleyTheme>? _allThemes;
    private static string _themeFilesStamp = "";

    /// <summary>All themes. Gives back the same objects until a theme file changes, so screens can tell that nothing changed.</summary>
    public static List<ValleyTheme> GetAllThemes()
    {
        EnsureDefaultThemesExtracted();
        string stamp = "";
        try
        {
            if (Directory.Exists(AppPaths.Themes))
                stamp = string.Join("|", new DirectoryInfo(AppPaths.Themes).GetFiles("*.json")
                    .OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => $"{f.Name}:{f.Length}:{f.LastWriteTimeUtc.Ticks}"));
        }
        catch { }
        if (_allThemes == null || stamp != _themeFilesStamp)
        {
            _allThemes = ReadAllThemes();
            _themeFilesStamp = stamp;
        }
        return _allThemes.ToList();
    }

    private static List<ValleyTheme> ReadAllThemes()
    {
        var map = new Dictionary<string, ValleyTheme>(StringComparer.OrdinalIgnoreCase);
        foreach (var builtIn in BuiltInThemes)
            map[builtIn.Id] = builtIn;

        try
        {
            if (Directory.Exists(AppPaths.Themes))
            {
                foreach (var file in Directory.EnumerateFiles(AppPaths.Themes, "*.json"))
                {
                    try
                    {
                        var theme = JsonSerializer.Deserialize<ValleyTheme>(File.ReadAllText(file), JsonOpts);
                        if (theme != null && !string.IsNullOrWhiteSpace(theme.Id))
                            map[theme.Id] = theme;
                    }
                    catch { }
                }
            }
        }
        catch { }

        return map.Values.ToList();
    }

    public static ValleyTheme Active
    {
        get
        {
            var id = ConfigManager.Current.ActiveThemeId;
            if (!string.IsNullOrEmpty(id) && LegacyThemeIdMap.TryGetValue(id, out var mapped))
            {
                id = mapped;
                ConfigManager.Current.ActiveThemeId = mapped;
                ConfigManager.Save();
            }

            var all = GetAllThemes();
            return all.FirstOrDefault(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                   ?? BuiltInThemes[0];
        }
    }
}
