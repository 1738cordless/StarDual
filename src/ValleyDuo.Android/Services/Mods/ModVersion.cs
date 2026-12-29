using System;

namespace ValleyDuo.Services.Mods;

/// <summary>Compares mod versions the way SMAPI does: 1.2 equals 1.2.0, and 1.2.0-beta comes before 1.2.0.</summary>
public static class ModVersion
{
    public static int Compare(string? a, string? b)
    {
        var (numsA, preA) = Split(a);
        var (numsB, preB) = Split(b);
        for (int i = 0; i < Math.Max(numsA.Length, numsB.Length); i++)
        {
            long x = i < numsA.Length ? numsA[i] : 0, y = i < numsB.Length ? numsB[i] : 0;
            if (x != y) return x < y ? -1 : 1;
        }
        if (preA.Length == 0 || preB.Length == 0) return preB.Length.CompareTo(preA.Length) switch { 0 => 0, > 0 => 1, _ => -1 };

        var tagsA = preA.Split('.', '-');
        var tagsB = preB.Split('.', '-');
        for (int i = 0; i < Math.Max(tagsA.Length, tagsB.Length); i++)
        {
            if (i >= tagsA.Length) return -1;
            if (i >= tagsB.Length) return 1;
            int c = long.TryParse(tagsA[i], out var na) && long.TryParse(tagsB[i], out var nb)
                ? na.CompareTo(nb)
                : string.Compare(tagsA[i], tagsB[i], StringComparison.OrdinalIgnoreCase);
            if (c != 0) return Math.Sign(c);
        }
        return 0;
    }

    private static (long[] Numbers, string Prerelease) Split(string? raw)
    {
        var s = (raw ?? "").Trim().TrimStart('v', 'V');
        int plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];
        int dash = s.IndexOf('-');
        var pre = dash >= 0 ? s[(dash + 1)..] : "";
        if (dash >= 0) s = s[..dash];
        return (Array.ConvertAll(s.Split('.'), p => long.TryParse(p, out var n) ? n : 0), pre);
    }
}
