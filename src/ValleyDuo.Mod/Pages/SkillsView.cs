using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;

namespace ValleyDuo;

/// <summary>You: skills with how far the next level is, professions, and what you've earned.</summary>
public sealed class SkillsView : View
{
    // Farming, mining, foraging, fishing, combat: the game's own order on its skills page.
    static readonly (int skill, Rectangle icon)[] Skills =
        { (0, new(10, 428, 10, 10)), (3, new(30, 428, 10, 10)), (2, new(60, 428, 10, 10)), (1, new(20, 428, 10, 10)), (4, new(120, 428, 10, 10)) };

    public override void Key(ref HashCode h)
    {
        var p = Game1.player;
        foreach (int xp in p.experiencePoints) h.Add(xp);
        h.Add(p.professions.Count); h.Add(p.totalMoneyEarned); h.Add(Game1.netWorldState.Value.GoldenWalnuts); h.Add(p.QiGems); h.Add(Game1.stats.Get("MasteryExp"));
    }

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        var p = Game1.player;
        int topH = 168;
        var who = new Rectangle(r.X, r.Y, r.Width, topH);
        Ui.Card(b, who);
        try { p.FarmerRenderer.drawMiniPortrat(b, new Vector2(who.X + 28, who.Y + 24), 0.00011f, 7f, 2, p); } catch (Exception) { }
        Ui.Text(b, Ui.Fit(p.Name, 320), who.X + 164, who.Y + 26);
        Ui.Text(b, Ui.Fit(p.getTitle(), 320, Ui.Small), who.X + 166, who.Y + 76, Ui.Faint, Ui.Small);
        Ui.Text(b, Ui.Fit(Game1.content.LoadString("Strings\\UI:Inventory_FarmName", p.farmName.Value), 320, Ui.Small), who.X + 166, who.Y + 108, Ui.Faint, Ui.Small);
        int sx = who.X + 500, sw = who.Right - 32 - sx;
        void Stat(string label, string value, int row) { Ui.Text(b, label, sx, who.Y + 25 + row * 31, Ui.Faint, Ui.Small); Ui.Right(b, Ui.Fit(value, sw - 120, Ui.Small), sx + sw, who.Y + 25 + row * 31, null, Ui.Small); }
        Stat("Total earned", Utility.getNumberWithCommas((int)Math.Min(int.MaxValue, p.totalMoneyEarned)) + "g", 0);
        Stat("Days played", Utility.getNumberWithCommas((int)Game1.stats.DaysPlayed), 1);
        Stat("Mine level", p.deepestMineLevel > 120 ? $"120, cavern {p.deepestMineLevel - 120}" : p.deepestMineLevel.ToString(), 2);
        if (Game1.netWorldState.Value.GoldenWalnuts > 0 || p.QiGems > 0) Stat("Walnuts, Qi gems", $"{Game1.netWorldState.Value.GoldenWalnuts}, {p.QiGems}", 3);
        else Stat("Fish caught", Utility.getNumberWithCommas((int)Game1.stats.FishCaught), 3);

        int y = r.Y + topH + 10, h = (r.Bottom - y) / 5;
        for (int i = 0; i < Skills.Length; i++)
        {
            var (skill, icon) = Skills[i];
            DrawSkill(b, skill, icon, new Rectangle(r.X, y + i * h, r.Width, h - 8));
        }
    }

    void DrawSkill(SpriteBatch b, int skill, Rectangle icon, Rectangle r)
    {
        var p = Game1.player;
        int real = p.GetUnmodifiedSkillLevel(skill), level = p.GetSkillLevel(skill), xp = p.experiencePoints[skill];
        Ui.Card(b, r);
        int cy = r.Center.Y;
        Ui.Cursor(b, icon, r.X + 28, cy - 20);
        Ui.Name(b, Farmer.getSkillDisplayNameFromIndex(skill), r.X + 84, cy, 175);

        // The ten marks from the game's skills page, with the space between levels filling up underneath.
        int x = r.X + 266, top = cy - 27;
        for (int i = 0; i < 10; i++)
        {
            bool big = i % 5 == 4, on = real > i;
            Ui.Cursor(b, big ? new Rectangle(on ? 159 : 145, 338, 14, 9) : new Rectangle(on ? 137 : 129, 338, 8, 9), x + i * 36 + (i > 4 ? 24 : 0), top, 4, Color.White * (on ? 1f : 0.65f));
        }
        var track = new Rectangle(x, top + 42, 410, 12);
        Ui.Fill(b, track, Theme.Edge * 0.4f);
        if (real >= 10) Ui.Fill(b, track, Theme.Tone(new Color(255, 180, 40)));
        else
        {
            int from = real == 0 ? 0 : Farmer.getBaseExperienceForLevel(real), to = Farmer.getBaseExperienceForLevel(real + 1);
            float part = to > from ? Math.Clamp((xp - from) / (float)(to - from), 0f, 1f) : 0f;
            Ui.Fill(b, new Rectangle(track.X, track.Y, (int)(track.Width * part), track.Height), Theme.Tone(new Color(84, 176, 44)));
        }
        Ui.Text(b, level.ToString(), track.Right + 18, cy - 24, level > real ? Ui.Good : Ui.Ink);
        S.Hot(r, () => S.Say(real >= 10 ? $"Level 10{Titles(skill, ": ")}" : $"{Math.Max(0, Farmer.getBaseExperienceForLevel(real + 1) - xp)} experience to level {real + 1}{Titles(skill, ". ")}"));

        int px = r.Right - 26;
        foreach (int prof in Professions(skill).AsEnumerable().Reverse())
        {
            px -= 60;
            Ui.Cursor(b, new Rectangle(prof % 6 * 16, 624 + prof / 6 * 16, 16, 16), px, cy - 28, 3.5f);
        }
    }

    static List<int> Professions(int skill) => new[] { Game1.player.getProfessionForSkill(skill, 5), Game1.player.getProfessionForSkill(skill, 10) }.Where(n => n >= 0).ToList();

    static string Titles(int skill, string lead)
    {
        var names = Professions(skill).Select(LevelUpMenu.getProfessionTitleFromNumber).ToList();
        return names.Count > 0 ? lead + string.Join(", ", names) : "";
    }
}
