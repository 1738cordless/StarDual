using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Android.Graphics;
using Path = System.IO.Path;

namespace ValleyDuo.Services;

/// <summary>
/// Curated, designer-grade theme definitions for Valley Duo (v0.13).
/// 4 true-black #000000 OLED palettes crafted for twin 120Hz AMOLED displays,
/// plus 4 refined console dark & daylight palettes.
/// Editable JSON stored in /storage/emulated/0/ValleyDuo/valleyduo-internal/themes/*.json
/// </summary>
public sealed class ValleyTheme
{
    public string Id { get; set; } = "oled_obsidian";
    public string Name { get; set; } = "OLED Obsidian";
    public string Category { get; set; } = "OLED";
    public string Description { get; set; } = "Pure #000000 AMOLED black with luminous harvest gold accents.";
    public bool IsDark { get; set; } = true;

    public string Background { get; set; } = "#000000";
    public string Surface { get; set; } = "#0D0E12";
    public string SurfaceElevated { get; set; } = "#161820";
    public string Border { get; set; } = "#242836";
    public string Primary { get; set; } = "#F4B942";
    public string PrimaryText { get; set; } = "#140D02";
    public string Secondary { get; set; } = "#4AD295";
    public string TextPrimary { get; set; } = "#F5F7FA";
    public string TextSecondary { get; set; } = "#9AA2B2";
    public string TextMuted { get; set; } = "#636B7C";
    public string Success { get; set; } = "#4AD295";
    public string Warning { get; set; } = "#F4B942";
    public string Danger { get; set; } = "#F2646D";
    public string NavBackground { get; set; } = "#07080B";
    public string HeroGradientStart { get; set; } = "#19150E";
    public string HeroGradientEnd { get; set; } = "#0C1514";

    public Color Parse(string hex)
    {
        try { return Color.ParseColor(hex); }
        catch { return Color.ParseColor("#0D0E12"); }
    }
}

public static class ThemeService
{
    private const int ThemePaletteRevision = 2;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly string[] ObsoleteBuiltInIds =
    {
        "oled_pure", "oled_glacier", "oled_ember",
        "obsidian_slate", "cedar_night", "nordic_mist", "warm_parchment"
    };

    private static readonly Dictionary<string, string> LegacyThemeIdMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["oled_pure"] = "oled_obsidian",
        ["oled_glacier"] = "oled_sapphire",
        ["oled_ember"] = "oled_crimson",
        ["obsidian_slate"] = "midnight_slate",
        ["cedar_night"] = "stardew_pine",
        ["nordic_mist"] = "ceramic_white",
        ["warm_parchment"] = "ceramic_white"
    };

    public static readonly ValleyTheme[] BuiltInThemes =
    {
        // ==================== OLED TRUE BLACK ====================
        new()
        {
            Id = "oled_obsidian",
            Name = "OLED Obsidian",
            Category = "OLED",
            Description = "True #000000 AMOLED black with crisp obsidian cards and warm gold.",
            IsDark = true,
            Background = "#000000",
            Surface = "#0D0E12",
            SurfaceElevated = "#161820",
            Border = "#242836",
            Primary = "#F4B942",
            PrimaryText = "#140D02",
            Secondary = "#4AD295",
            TextPrimary = "#F5F7FA",
            TextSecondary = "#9AA2B2",
            TextMuted = "#636B7C",
            Success = "#4AD295",
            Warning = "#F4B942",
            Danger = "#F2646D",
            NavBackground = "#07080B",
            HeroGradientStart = "#1C170F",
            HeroGradientEnd = "#0C1514"
        },
        new()
        {
            Id = "oled_sapphire",
            Name = "OLED Sapphire",
            Category = "OLED",
            Description = "True black canvas paired with deep indigo surfaces and electric blue.",
            IsDark = true,
            Background = "#000000",
            Surface = "#0A0E16",
            SurfaceElevated = "#121927",
            Border = "#1E2B42",
            Primary = "#4EA8FF",
            PrimaryText = "#04111F",
            Secondary = "#5CE1E6",
            TextPrimary = "#F0F5FC",
            TextSecondary = "#93A4BE",
            TextMuted = "#5B6B84",
            Success = "#4BD497",
            Warning = "#F2BD4B",
            Danger = "#F2666F",
            NavBackground = "#05080D",
            HeroGradientStart = "#0D182C",
            HeroGradientEnd = "#0A1B22"
        },
        new()
        {
            Id = "oled_emerald",
            Name = "OLED Emerald",
            Category = "OLED",
            Description = "True black AMOLED with deep pine tiles and vibrant jade accents.",
            IsDark = true,
            Background = "#000000",
            Surface = "#090F0C",
            SurfaceElevated = "#111C16",
            Border = "#1D3025",
            Primary = "#3DD68C",
            PrimaryText = "#04180D",
            Secondary = "#F2C96B",
            TextPrimary = "#EFF7F2",
            TextSecondary = "#91AE9E",
            TextMuted = "#587364",
            Success = "#3DD68C",
            Warning = "#F2C050",
            Danger = "#F06468",
            NavBackground = "#050907",
            HeroGradientStart = "#0B1E14",
            HeroGradientEnd = "#121B11"
        },
        new()
        {
            Id = "oled_crimson",
            Name = "OLED Crimson",
            Category = "OLED",
            Description = "True black canvas with dark velvet surfaces and rose-coral highlights.",
            IsDark = true,
            Background = "#000000",
            Surface = "#100B0E",
            SurfaceElevated = "#1A1217",
            Border = "#2E1E28",
            Primary = "#F46B84",
            PrimaryText = "#1D050A",
            Secondary = "#F6B07B",
            TextPrimary = "#FAF1F4",
            TextSecondary = "#B59CA6",
            TextMuted = "#755F68",
            Success = "#4ED196",
            Warning = "#F4B852",
            Danger = "#F45D6A",
            NavBackground = "#080507",
            HeroGradientStart = "#241019",
            HeroGradientEnd = "#1A1210"
        },

        // ==================== CONSOLE DARK & LIGHT ====================
        new()
        {
            Id = "midnight_slate",
            Name = "Midnight Slate",
            Category = "Console",
            Description = "Modern Tokyo-Night console slate with calm periwinkle and teal highlights.",
            IsDark = true,
            Background = "#10131C",
            Surface = "#171C29",
            SurfaceElevated = "#202739",
            Border = "#2D364F",
            Primary = "#7AA2F7",
            PrimaryText = "#091121",
            Secondary = "#73DACA",
            TextPrimary = "#EEF2FA",
            TextSecondary = "#9AA5C2",
            TextMuted = "#626E8C",
            Success = "#73DACA",
            Warning = "#E0AF68",
            Danger = "#F7768E",
            NavBackground = "#131722",
            HeroGradientStart = "#1A2238",
            HeroGradientEnd = "#142429"
        },
        new()
        {
            Id = "nordic_frost",
            Name = "Nordic Frost",
            Category = "Console",
            Description = "Refined arctic graphite with frosted cyan highlights and soft sage.",
            IsDark = true,
            Background = "#161B24",
            Surface = "#1E2532",
            SurfaceElevated = "#273041",
            Border = "#37435A",
            Primary = "#88C0D0",
            PrimaryText = "#0C181F",
            Secondary = "#A3BE8C",
            TextPrimary = "#ECEFF4",
            TextSecondary = "#A5B1C4",
            TextMuted = "#6E7B91",
            Success = "#A3BE8C",
            Warning = "#EBCB8B",
            Danger = "#BF616A",
            NavBackground = "#1A202B",
            HeroGradientStart = "#222E3F",
            HeroGradientEnd = "#1E2B2A"
        },
        new()
        {
            Id = "stardew_pine",
            Name = "Stardew Pine",
            Category = "Console",
            Description = "Deep woodland Everforest tones with warm golden lantern accents.",
            IsDark = true,
            Background = "#131A16",
            Surface = "#1B241E",
            SurfaceElevated = "#243028",
            Border = "#34463A",
            Primary = "#E6B450",
            PrimaryText = "#1B1203",
            Secondary = "#83C092",
            TextPrimary = "#F2EFE7",
            TextSecondary = "#A8B5A9",
            TextMuted = "#6F7F72",
            Success = "#83C092",
            Warning = "#E6B450",
            Danger = "#E67E80",
            NavBackground = "#161F1A",
            HeroGradientStart = "#212D1E",
            HeroGradientEnd = "#182924"
        },
        new()
        {
            Id = "ceramic_white",
            Name = "Ceramic White",
            Category = "Console",
            Description = "Ultra-clean daylight canvas with crisp white tiles and cobalt accents.",
            IsDark = false,
            Background = "#F3F5F9",
            Surface = "#FFFFFF",
            SurfaceElevated = "#EAEFF6",
            Border = "#D6DFEC",
            Primary = "#3B6EF5",
            PrimaryText = "#FFFFFF",
            Secondary = "#1FA866",
            TextPrimary = "#121722",
            TextSecondary = "#525D73",
            TextMuted = "#8592AA",
            Success = "#1FA866",
            Warning = "#D48817",
            Danger = "#DC454F",
            NavBackground = "#E9EEF6",
            HeroGradientStart = "#D9E4F5",
            HeroGradientEnd = "#DCEEE6"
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
                // Clean up obsolete legacy built-in JSONs so users see the crisp new v0.13 palette immediately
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

    public static List<ValleyTheme> GetAllThemes()
    {
        EnsureDefaultThemesExtracted();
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
