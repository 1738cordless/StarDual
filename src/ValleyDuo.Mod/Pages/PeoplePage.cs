using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Locations;
using SObject = StardewValley.Object;

namespace ValleyDuo;

/// <summary>Everyone you've met: hearts, gifts this week, where they are and what they love. The other half answers
/// "who wants this?" for whatever you're holding.</summary>
public sealed class PeoplePage : View, IForget
{
    bool holding;
    string pick;
    readonly Scroll list = new(), who = new();

    public void Forget() { pick = null; lovedFor = null; lovesFor = null; cache.Clear(); cachedAt = -999; list.Y = who.Y = 0; }

    public void Show(NPC npc) { pick = npc.Name; holding = false; S.Open("People"); ScrollTo = true; }
    bool ScrollTo;

    static readonly List<NPC> cache = new();
    static int cachedAt = -999;

    /// <summary>Villagers you've met. People you haven't are left out, so nobody is spoiled.</summary>
    public static List<NPC> Known()
    {
        if (Game1.ticks - cachedAt < 60 && Game1.ticks >= cachedAt) return cache;
        cachedAt = Game1.ticks;
        cache.Clear();
        Utility.ForEachVillager(n =>
        {
            if (n.CanSocialize && n.currentLocation != null && Game1.player.friendshipData.ContainsKey(n.Name) && !cache.Any(o => o.Name == n.Name)) cache.Add(n);
            return true;
        });
        return cache;
    }

    /// <summary>A place's name; rooms that only have an internal one ("HarveyRoom") get spaces.</summary>
    public static string Place(GameLocation loc)
    {
        if (loc == null) return "";
        // Mine floors are only called "UndergroundMine14" inside the game.
        if (loc is StardewValley.Locations.MineShaft shaft)
            return shaft.mineLevel == StardewValley.Locations.MineShaft.quarryMineShaft ? "Quarry Mine"
                : shaft.mineLevel > 120 ? $"Skull Cavern, floor {shaft.mineLevel - 120}" : $"The Mines, floor {shaft.mineLevel}";
        if (loc is StardewValley.Locations.VolcanoDungeon volcano) return $"Volcano, floor {volcano.level.Value}";
        string name = null;
        try { name = loc.DisplayName; } catch (Exception) { }
        if (string.IsNullOrWhiteSpace(name)) name = loc.Name ?? "";
        return System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ");
    }

    List<NPC> Sorted() => Known().OrderBy(n => n.currentLocation == Game1.currentLocation ? 0 : 1).ThenByDescending(Points).ThenBy(n => n.displayName, StringComparer.CurrentCulture).ToList();
    static int Points(NPC n) => Game1.player.friendshipData.TryGetValue(n.Name, out var f) ? f.Points : 0;

    public override void Key(ref HashCode h)
    {
        h.Add(holding); h.Add(pick); h.Add(Game1.player.ActiveObject?.QualifiedItemId); h.Add(Game1.player.friendshipData.Count());
        if (Game1.ticks % 30 != 0) { h.Add(slowKey); return; }
        var s = new HashCode();
        foreach (var n in Known()) { s.Add(n.currentLocation?.GetHashCode() ?? 0); if (Game1.player.friendshipData.TryGetValue(n.Name, out var f)) { s.Add(f.Points); s.Add(f.GiftsThisWeek); s.Add(f.GiftsToday); s.Add(f.TalkedToToday); } }
        slowKey = s.ToHashCode();
        h.Add(slowKey);
    }

    int slowKey;

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        S.Switch(b, new Rectangle(r.X, r.Y, r.Width + 4, 72), new[] { "People", "Who wants this?" }, holding ? 1 : 0, i => holding = i == 1);
        var rest = new Rectangle(r.X, r.Y + 84, r.Width, r.Height - 84);
        if (holding) DrawHolding(b, rest); else DrawPeople(b, rest);
    }

    void DrawPeople(SpriteBatch b, Rectangle r)
    {
        var people = Sorted();
        if (people.Count == 0) { Ui.Wrap(b, "Nobody yet. Say hello to someone in town and they'll show up here.", r.X + 12, r.Y + 12, r.Width - 24, 3, Ui.Faint); return; }
        var npc = people.FirstOrDefault(n => n.Name == pick) ?? people[0];

        const int rowH = 92;
        var view = new Rectangle(r.X, r.Y, 340, r.Height);
        if (ScrollTo) { ScrollTo = false; list.Y = people.IndexOf(npc) * rowH; }
        S.List(b, list, view, people.Count * rowH, off =>
        {
            for (int i = 0; i < people.Count; i++)
            {
                var n = people[i];
                var row = new Rectangle(view.X, view.Y + i * rowH - off, view.Width - 4, rowH - 6);
                if (!S.Visible(row)) continue;
                Ui.Card(b, row, n == npc ? Color.White : Ui.Off);
                Ui.Head(b, n, row.X + 24, row.Y + 19, 3);
                Ui.Text(b, Ui.Fit(n.displayName, row.Width - 120), row.X + 88, row.Y + 12, n.currentLocation == Game1.currentLocation ? Ui.Good : Ui.Ink);
                Ui.Hearts(b, Points(n) / 250, Math.Max(10, Math.Min(14, Points(n) / 250)), row.X + 90, row.Y + 58, 2);
                if (n.isBirthday()) Ui.Cursor(b, Ui.Gift, row.Right - 46, row.Y + 12, 2);
                S.Hot(row, () => { pick = n.Name; Game1.playSound("smallSelect"); });
            }
        });
        DrawPerson(b, npc, new Rectangle(r.X + 352, r.Y, r.Width - 352, r.Height));
    }

    void DrawPerson(SpriteBatch b, NPC npc, Rectangle r)
    {
        Ui.Card(b, r);
        int x = r.X + 28, y = r.Y + 26, w = r.Width - 56;
        Ui.Portrait(b, npc, x, y);
        int tx = x + 160, tw = r.Right - 20 - tx;
        Ui.Text(b, Ui.Fit(npc.displayName, tw), tx, y);
        Game1.player.friendshipData.TryGetValue(npc.Name, out var f);
        int hearts = (f?.Points ?? 0) / 250, max = Math.Max(hearts, Utility.GetMaximumHeartsForCharacter(npc));
        float hs = max * 24 <= tw ? 3f : 2f;
        Ui.Hearts(b, hearts, max, tx, y + 50, hs);
        Ui.Text(b, "Gifts this week", tx, y + 82, Ui.Faint, Ui.Small);
        bool married = f?.IsMarried() == true;
        float gx = tx + Ui.Size("Gifts this week", Ui.Small).X + 14;
        for (int i = 0; i < 2 && !married; i++) Ui.Cursor(b, (f?.GiftsThisWeek ?? 0) > i ? Ui.CheckOn : Ui.CheckOff, gx + i * 36, y + 82, 3);
        Ui.Text(b, npc.isBirthday() ? "Birthday today!" : f?.TalkedToToday == true ? "Talked to today" : "Not talked to today", tx, y + 112, npc.isBirthday() ? Ui.Bad : f?.TalkedToToday == true ? Ui.Good : Ui.Faint, Ui.Small);

        y += 160;
        var where = new Rectangle(x - 4, y, w + 8, 72);
        S.Button(b, where, Place(npc.currentLocation), () => S.PageAs<MapView>("Map").Show(npc), icon: (sb, ix, iy) => Ui.Cursor(sb, new Rectangle(48, 368, 16, 16), ix, iy, 3));
        y += 84;
        Ui.Text(b, "Loves", x, y, Ui.Faint, Ui.Small);
        y += 28;
        if (lovesFor != npc.Name) { lovesFor = npc.Name; loves = Loves(npc); who.Y = 0; }
        int size = 68, cols = Math.Max(1, w / size), rows = (loves.Count + cols - 1) / cols;
        var view = new Rectangle(x, y, cols * size, r.Bottom - 18 - y);
        if (loves.Count == 0) { Ui.Text(b, "Nothing in particular", x, y); return; }
        S.List(b, who, view, rows * size, off =>
        {
            for (int i = 0; i < loves.Count; i++)
            {
                var c = new Rectangle(view.X + i % cols * size, view.Y + i / cols * size - off, 64, 64);
                if (!S.Visible(c)) continue;
                var item = loves[i];
                Ui.SlotFrame(b, c);
                Ui.Item(b, item, c.X + 6, c.Y + 6, 52);
                if (Game1.player.Items.CountId(item.QualifiedItemId) > 0) Ui.Cursor(b, Ui.CheckOn, c.Right - 24, c.Bottom - 24, 2);
                S.Hot(c, () => S.ShowInfo(item));
            }
        });
    }

    string lovesFor;
    List<Item> loves = new();

    static List<Item> Loves(NPC npc)
    {
        var list = new List<Item>();
        if (!Game1.NPCGiftTastes.TryGetValue(npc.Name, out var data)) return list;
        var fields = data.Split('/');
        if (fields.Length < 2) return list;
        foreach (string id in ArgUtility.SplitBySpace(fields[1]).Distinct())
            // Negative numbers are whole categories, not items.
            if (!id.StartsWith('-') && ItemRegistry.Create(id, allowNull: true) is Item item) list.Add(item);
        return list;
    }

    // ---------- who wants what you're holding ----------

    string lovedFor;
    readonly List<NPC> lovedBy = new(), likedBy = new();
    List<string> bundles = new();

    void Look(SObject held)
    {
        string key = held.QualifiedItemId + held.Quality + Known().Count;
        if (key == lovedFor) return;
        lovedFor = key;
        lovedBy.Clear(); likedBy.Clear();
        foreach (var n in Known())
        {
            if (!n.CanReceiveGifts()) continue;
            int t = n.getGiftTasteForThisItem(held);
            if (t == NPC.gift_taste_love) lovedBy.Add(n); else if (t == NPC.gift_taste_like) likedBy.Add(n);
        }
        bundles = BundleData.Needing(held);
    }

    void DrawHolding(SpriteBatch b, Rectangle r)
    {
        Ui.Card(b, r);
        var held = Game1.player.ActiveObject;
        if (held == null || held.bigCraftable.Value)
        {
            Ui.Wrap(b, "Pick something from your toolbar to see who would love it as a gift.", r.X + 28, r.Y + 28, r.Width - 56, 3, Ui.Faint);
            return;
        }
        Look(held);
        Ui.SlotFrame(b, new Rectangle(r.X + 24, r.Y + 24, 96, 96));
        Ui.Item(b, held, r.X + 32, r.Y + 32, 80);
        Ui.Text(b, Ui.Fit(held.DisplayName, r.Width - 170), r.X + 140, r.Y + 26);
        if (held.sellToStorePrice() > 0) Ui.Money(b, held.sellToStorePrice(), r.X + 140, r.Y + 72, Ui.Faint);
        int y = r.Y + 140;
        Faces(b, "Loves it", Ui.HeartFull, lovedBy, r, ref y);
        Faces(b, "Likes it", Ui.HeartEmpty, likedBy, r, ref y);
        if (bundles.Count > 0 && y < r.Bottom - 80)
        {
            Ui.Text(b, "Needed for", r.X + 28, y, Ui.Faint, Ui.Small);
            Ui.Wrap(b, string.Join(", ", bundles), r.X + 28, y + 26, r.Width - 56, Math.Max(1, (r.Bottom - 16 - y - 26) / Ui.Big.LineSpacing), Ui.Good);
        }
    }

    void Faces(SpriteBatch b, string label, Rectangle heart, List<NPC> people, Rectangle r, ref int y)
    {
        Ui.Cursor(b, heart, r.X + 28, y + 4, 3);
        Ui.Text(b, label, r.X + 58, y, Ui.Faint, Ui.Small);
        y += 32;
        if (people.Count == 0) { Ui.Text(b, "Nobody you've met", r.X + 28, y, Ui.Faint); y += 62; return; }
        int cols = (r.Width - 48) / 68, n = Math.Min(people.Count, cols * 3);
        for (int i = 0; i < n; i++)
        {
            var npc = people[i];
            var c = new Rectangle(r.X + 24 + i % cols * 68, y + i / cols * 68, 64, 64);
            Ui.Head(b, npc, c.X, c.Y);
            S.Hot(c, () => Show(npc));
        }
        if (people.Count > n) Ui.Right(b, $"+{people.Count - n}", r.Right - 24, y - 32, Ui.Faint, Ui.Small);
        y += (n + cols - 1) / cols * 68 + 14;
    }
}
