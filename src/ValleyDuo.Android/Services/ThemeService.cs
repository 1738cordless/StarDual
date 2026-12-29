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
/// Themes live in /storage/emulated/0/ValleyDuo/valleyduo-internal/themes/*.json
/// so power users can customize every token freely.
/// </summary>
public sealed class ValleyTheme
{
    public string Id { get; set; } = "cedar_night";
    public string Name { get; set; } = "Cedar Night";
    public string Description { get; set; } = "Warm dark timber and parchment ink crafted for OLED handhelds.";
    public bool IsDark { get; set; } = true;

    public string Background { get; set; } = "#171411";
    public string Surface { get; set; } = "#221D18";
    public string SurfaceElevated { get; set; } = "#2C251F";
    public string Border { get; set; } = "#3F352B";
    public string Primary { get; set; } = "#D9913B";      // Warm harvest amber
    public string PrimaryText { get; set; } = "#1A1208";
    public string Secondary { get; set; } = "#6C9A5B";    // Valley moss green
    public string TextPrimary { get; set; } = "#F4E9D8";  // Cream parchment ink
    public string TextSecondary { get; set; } = "#B8A894";
    public string TextMuted { get; set; } = "#827364";
    public string Success { get; set; } = "#6BA35A";
    public string Warning { get; set; } = "#E0A443";
    public string Danger { get; set; } = "#D15B4F";
    public string NavBackground { get; set; } = "#1C1814";
    public string HeroGradientStart { get; set; } = "#2D241B";
    public string HeroGradientEnd { get; set; } = "#1E261B";

    public Color Parse(string hex)
    {
        try { return Color.ParseColor(hex); }
        catch { return Color.ParseColor("#221D18"); }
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
        new()
        {
            Id = "cedar_night",
            Name = "Cedar Night",
            Description = "Warm dark cedar, harvest amber, and soft parchment ink.",
            IsDark = true,
            Background = "#171411",
            Surface = "#221D18",
            SurfaceElevated = "#2D2620",
            Border = "#41362C",
            Primary = "#DF9841",
            PrimaryText = "#1B1206",
            Secondary = "#74A562",
            TextPrimary = "#F5EAD8",
            TextSecondary = "#BCAE9A",
            TextMuted = "#857666",
            Success = "#74A562",
            Warning = "#E3A746",
            Danger = "#D45D51",
            NavBackground = "#1C1713",
            HeroGradientStart = "#31261B",
            HeroGradientEnd = "#1E281C"
        },
        new()
        {
            Id = "warm_parchment",
            Name = "Farmer's Almanac",
            Description = "Sunlit parchment paper, weathered wood borders, and deep brown ink.",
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
        },
        new()
        {
            Id = "moss_timber",
            Name = "Cindersap Moss",
            Description = "Deep forest slate, pine needles, and warm lantern gold.",
            IsDark = true,
            Background = "#111714",
            Surface = "#19221E",
            SurfaceElevated = "#222E28",
            Border = "#314239",
            Primary = "#82B86B",
            PrimaryText = "#0E1A0B",
            Secondary = "#D9A34A",
            TextPrimary = "#EBF2E8",
            TextSecondary = "#A9BAA6",
            TextMuted = "#728571",
            Success = "#74B865",
            Warning = "#E0AD4C",
            Danger = "#D66056",
            NavBackground = "#151D19",
            HeroGradientStart = "#1E2E24",
            HeroGradientEnd = "#2A271B"
        },
        new()
        {
            Id = "autumn_orchard",
            Name = "Autumn Orchard",
            Description = "Spiced cider mahogany, russet maple, and cream highlights.",
            IsDark = true,
            Background = "#191210",
            Surface = "#261B18",
            SurfaceElevated = "#332420",
            Border = "#4A352E",
            Primary = "#E07B42",
            PrimaryText = "#1F0D04",
            Secondary = "#D4AF5A",
            TextPrimary = "#F7EAE0",
            TextSecondary = "#C7ADA0",
            TextMuted = "#8C7368",
            Success = "#7CA65B",
            Warning = "#E5B047",
            Danger = "#E05A4F",
            NavBackground = "#1F1613",
            HeroGradientStart = "#3A2219",
            HeroGradientEnd = "#2B2118"
        },
        new()
        {
            Id = "oled_midnight",
            Name = "OLED Midnight",
            Description = "True black background for zero-bleed OLED battery savings.",
            IsDark = true,
            Background = "#000000",
            Surface = "#101010",
            SurfaceElevated = "#1A1918",
            Border = "#2A2825",
            Primary = "#E09A42",
            PrimaryText = "#120B03",
            Secondary = "#6EA65E",
            TextPrimary = "#F2ECE2",
            TextSecondary = "#ADA59B",
            TextMuted = "#736D65",
            Success = "#6BA65B",
            Warning = "#E3A746",
            Danger = "#D95D52",
            NavBackground = "#080808",
            HeroGradientStart = "#171410",
            HeroGradientEnd = "#101610"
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
