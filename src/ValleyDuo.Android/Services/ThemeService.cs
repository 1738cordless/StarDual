using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Android.Graphics;
using Path = System.IO.Path;

namespace ValleyDuo.Services;

/// <summary>
/// Handcrafted, external-storage-editable theme definitions for Valley Duo.
/// Includes 4 true-black OLED themes (zero pixel bleed on Retroid Pocket Duo AMOLED)
/// plus 4 clean modern dark & daylight console themes.
/// Stored in /storage/emulated/0/ValleyDuo/valleyduo-internal/themes/*.json
/// </summary>
public sealed class ValleyTheme
{
    public string Id { get; set; } = "oled_pure";
    public string Name { get; set; } = "OLED Pure Gold";
    public string Category { get; set; } = "OLED";
    public string Description { get; set; } = "True #000000 black canvas with warm harvest gold accents for AMOLED screens.";
    public bool IsDark { get; set; } = true;

    public string Background { get; set; } = "#000000";
    public string Surface { get; set; } = "#0C0C0E";
    public string SurfaceElevated { get; set; } = "#151519";
    public string Border { get; set; } = "#24242B";
    public string Primary { get; set; } = "#E5A243";
    public string PrimaryText { get; set; } = "#140D04";
    public string Secondary { get; set; } = "#63B86B";
    public string TextPrimary { get; set; } = "#F5F2EC";
    public string TextSecondary { get; set; } = "#A6A29A";
    public string TextMuted { get; set; } = "#6D6A64";
    public string Success { get; set; } = "#5DC46D";
    public string Warning { get; set; } = "#E8AF45";
    public string Danger { get; set; } = "#E05E54";
    public string NavBackground { get; set; } = "#060608";
    public string HeroGradientStart { get; set; } = "#18140E";
    public string HeroGradientEnd { get; set; } = "#0D1510";

    public Color Parse(string hex)
    {
        try { return Color.ParseColor(hex); }
        catch { return Color.ParseColor("#0C0C0E"); }
    }
}

public static class ThemeService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static readonly ValleyTheme[] BuiltInThemes =
    {
        // ==================== TRUE OLED THEMES ====================
        new()
        {
            Id = "oled_pure",
            Name = "OLED Pure Gold",
            Category = "OLED",
            Description = "True #000000 black AMOLED canvas with warm harvest amber accents.",
            IsDark = true,
            Background = "#000000",
            Surface = "#0C0C0E",
            SurfaceElevated = "#16161A",
            Border = "#25252C",
            Primary = "#E5A243",
            PrimaryText = "#140D04",
            Secondary = "#63B86B",
            TextPrimary = "#F6F3ED",
            TextSecondary = "#A6A29A",
            TextMuted = "#6C6963",
            Success = "#5DC46D",
            Warning = "#E8AF45",
            Danger = "#E05E54",
            NavBackground = "#050507",
            HeroGradientStart = "#1A140D",
            HeroGradientEnd = "#0D1610"
        },
        new()
        {
            Id = "oled_emerald",
            Name = "OLED Valley Emerald",
            Category = "OLED",
            Description = "True black AMOLED canvas with crisp meadow green highlights.",
            IsDark = true,
            Background = "#000000",
            Surface = "#0A0E0C",
            SurfaceElevated = "#121A16",
            Border = "#203028",
            Primary = "#62C974",
            PrimaryText = "#07170A",
            Secondary = "#E2A64B",
            TextPrimary = "#EFF5F0",
            TextSecondary = "#9DB0A2",
            TextMuted = "#627366",
            Success = "#62C974",
            Warning = "#E5AE4B",
            Danger = "#E06058",
            NavBackground = "#040705",
            HeroGradientStart = "#0D1C12",
            HeroGradientEnd = "#121810"
        },
        new()
        {
            Id = "oled_glacier",
            Name = "OLED Twilight Sky",
            Category = "OLED",
            Description = "True black AMOLED canvas with crisp moonlight blue accents.",
            IsDark = true,
            Background = "#000000",
            Surface = "#0A0D12",
            SurfaceElevated = "#121822",
            Border = "#212B3D",
            Primary = "#66B8F5",
            PrimaryText = "#07131E",
            Secondary = "#8CE0A0",
            TextPrimary = "#EEF3FA",
            TextSecondary = "#9BA8BD",
            TextMuted = "#626E82",
            Success = "#63C982",
            Warning = "#E8B44C",
            Danger = "#E56360",
            NavBackground = "#05070A",
            HeroGradientStart = "#0D1626",
            HeroGradientEnd = "#0E1A1F"
        },
        new()
        {
            Id = "oled_ember",
            Name = "OLED Autumn Ember",
            Category = "OLED",
            Description = "True black AMOLED canvas with warm coral-terracotta accents.",
            IsDark = true,
            Background = "#000000",
            Surface = "#100B0B",
            SurfaceElevated = "#1B1212",
            Border = "#302020",
            Primary = "#EC7656",
            PrimaryText = "#1D0904",
            Secondary = "#E8B85B",
            TextPrimary = "#F7EFEC",
            TextSecondary = "#B8A29C",
            TextMuted = "#7A6660",
            Success = "#6EC274",
            Warning = "#EBAD48",
            Danger = "#EA5A52",
            NavBackground = "#070505",
            HeroGradientStart = "#21110E",
            HeroGradientEnd = "#17120E"
        },

        // ==================== CLEAN CONSOLE & DAYLIGHT THEMES ====================
        new()
        {
            Id = "obsidian_slate",
            Name = "Obsidian Console",
            Category = "Clean Dark",
            Description = "Refined matte gunmetal charcoal with subtle elevated cards and crisp borders.",
            IsDark = true,
            Background = "#101217",
            Surface = "#181B22",
            SurfaceElevated = "#212630",
            Border = "#2E3442",
            Primary = "#E5A548",
            PrimaryText = "#170F04",
            Secondary = "#66BC75",
            TextPrimary = "#F2F4F8",
            TextSecondary = "#A1A9B8",
            TextMuted = "#6B7384",
            Success = "#60C472",
            Warning = "#EAB34B",
            Danger = "#E0625A",
            NavBackground = "#14171D",
            HeroGradientStart = "#1E222D",
            HeroGradientEnd = "#182420"
        },
        new()
        {
            Id = "cedar_night",
            Name = "Cedar Night",
            Category = "Warm Dark",
            Description = "Cozy dark timber, soft parchment ink, and warm lantern amber.",
            IsDark = true,
            Background = "#161310",
            Surface = "#211C17",
            SurfaceElevated = "#2C251F",
            Border = "#3F352B",
            Primary = "#DF9841",
            PrimaryText = "#1B1206",
            Secondary = "#74A562",
            TextPrimary = "#F5EAD8",
            TextSecondary = "#BCAE9A",
            TextMuted = "#857666",
            Success = "#74A562",
            Warning = "#E3A746",
            Danger = "#D45D51",
            NavBackground = "#1B1612",
            HeroGradientStart = "#2E2318",
            HeroGradientEnd = "#1C261A"
        },
        new()
        {
            Id = "nordic_mist",
            Name = "Nordic Mist",
            Category = "Clean Light",
            Description = "Ultra-clean daylight slate with crisp white tiles and forest green accents.",
            IsDark = false,
            Background = "#F1F4F8",
            Surface = "#FFFFFF",
            SurfaceElevated = "#F7F9FC",
            Border = "#D8DFE8",
            Primary = "#2B7A4B",
            PrimaryText = "#FFFFFF",
            Secondary = "#C77D28",
            TextPrimary = "#161B24",
            TextSecondary = "#525D6E",
            TextMuted = "#8591A3",
            Success = "#2B7A4B",
            Warning = "#C77D1E",
            Danger = "#C9443C",
            NavBackground = "#E7ECF3",
            HeroGradientStart = "#DCE8E0",
            HeroGradientEnd = "#DCE4F0"
        },
        new()
        {
            Id = "warm_parchment",
            Name = "Farmer's Almanac",
            Category = "Warm Light",
            Description = "Sunlit cream parchment, oak hairline borders, and deep brown ink.",
            IsDark = false,
            Background = "#F3E8D2",
            Surface = "#FBF4E6",
            SurfaceElevated = "#FFFDF7",
            Border = "#D4BE98",
            Primary = "#B85D1F",
            PrimaryText = "#FFF9F0",
            Secondary = "#4E7A42",
            TextPrimary = "#2F1E12",
            TextSecondary = "#664C38",
            TextMuted = "#947A62",
            Success = "#3F7A38",
            Warning = "#B87314",
            Danger = "#B83B32",
            NavBackground = "#E9DABF",
            HeroGradientStart = "#E8D3AE",
            HeroGradientEnd = "#DCE4C9"
        }
    };

    public static void EnsureDefaultThemesExtracted()
    {
        try
        {
            AppPaths.EnsureDirectories();
            foreach (var t in BuiltInThemes)
            {
                var path = Path.Combine(AppPaths.Themes, $"{t.Id}.json");
                if (!File.Exists(path))
                    File.WriteAllText(path, JsonSerializer.Serialize(t, JsonOpts));
            }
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
            var all = GetAllThemes();
            return all.FirstOrDefault(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                   ?? BuiltInThemes[0];
        }
    }
}
