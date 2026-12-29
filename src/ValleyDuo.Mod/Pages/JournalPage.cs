using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Quests;

namespace ValleyDuo;

/// <summary>Your quests and special orders with what's left to do, and the Community Center's open bundles.</summary>
public sealed class JournalPage : View, IForget
{
    bool bundles;
    IQuest pick;
    readonly Scroll list = new(), detail = new(), rooms = new();
    List<BundleData.Bundle> open = new();
    string closed;
    int openedAt = -999;

    public void Forget() { bundles = false; pick = null; open.Clear(); openedAt = -999; list.Y = detail.Y = rooms.Y = 0; }
    public override void Opened() => openedAt = -999;

    static List<IQuest> Quests()
    {
        var quests = new List<IQuest>();
        foreach (var o in Game1.player.team.specialOrders) if (o != null && !o.IsHidden()) quests.Add(o);
        foreach (var q in Game1.player.questLog.Reverse()) if (q != null && !q.IsHidden()) quests.Add(q);
        return quests;
    }

    public override void Tick()
    {
        if (!bundles || Game1.ticks - openedAt < 120 && Game1.ticks >= openedAt) return;
        openedAt = Game1.ticks;
        closed = BundleData.Closed();
        open = closed == null ? BundleData.Open(icons: true) : new();
        S.Redraw();
    }

    public override void Key(ref HashCode h)
    {
        h.Add(bundles); h.Add(pick?.GetHashCode() ?? 0);
        if (Game1.ticks % 20 != 0) { h.Add(slow); return; }
        var s = new HashCode();
        foreach (var q in Quests()) { s.Add(q.GetName()); s.Add(q.ShouldDisplayAsComplete()); s.Add(q.ShouldDisplayAsNew()); if (q == pick) foreach (var line in q.GetObjectiveDescriptions()) s.Add(line); }
        slow = s.ToHashCode();
        h.Add(slow);
    }

    int slow;

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        S.Switch(b, new Rectangle(r.X, r.Y, r.Width + 4, 72), new[] { "Quests", "Bundles" }, bundles ? 1 : 0, i => { bundles = i == 1; openedAt = -999; });
        var rest = new Rectangle(r.X, r.Y + 84, r.Width, r.Height - 84);
        if (bundles) DrawBundles(b, rest); else DrawQuests(b, rest);
    }

    void DrawQuests(SpriteBatch b, Rectangle r)
    {
        var quests = Quests();
        if (quests.Count == 0)
        {
            Ui.Wrap(b, "No quests right now. Letters and the board outside Pierre's bring new ones.", r.X + 14, r.Y + 14, r.Width - 28, 3, Ui.Faint);
            return;
        }
        if (pick == null || !quests.Contains(pick)) pick = quests[0];
        const int rowH = 88;
        var view = new Rectangle(r.X, r.Y, 372, r.Height);
        S.List(b, list, view, quests.Count * rowH, off =>
        {
            for (int i = 0; i < quests.Count; i++)
            {
                var q = quests[i];
                var row = new Rectangle(view.X, view.Y + i * rowH - off, view.Width - 4, rowH - 6);
                if (!S.Visible(row)) continue;
                Ui.Card(b, row, q == pick ? Color.White : Ui.Off);
                bool done = q.ShouldDisplayAsComplete();
                // The journal's own markers: exclamation for new or finished, and the quill for the rest.
                if (done || q.ShouldDisplayAsNew()) Ui.Cursor(b, new Rectangle(done ? 341 : 317, 410, 23, 9), row.X + 24, row.Y + 27, 3);
                else Ui.Cursor(b, q.IsTimedQuest() ? new Rectangle(410, 501, 9, 9) : new Rectangle(395, 497, 3, 8), row.X + (q.IsTimedQuest() ? 40 : 52), row.Y + 24);
                Ui.Name(b, q.GetName(), row.X + 104, row.Center.Y, row.Width - 130, done ? Ui.Good : Ui.Ink);
                S.Hot(row, () => { pick = q; detail.Y = 0; Game1.playSound("smallSelect"); });
            }
        });

        var card = new Rectangle(r.X + 384, r.Y, r.Width - 384, r.Height);
        Ui.Card(b, card);
        bool claim = pick.ShouldDisplayAsComplete();
        var inner = new Rectangle(card.X + 30, card.Y + 26, card.Width - 56, card.Height - 50 - (claim ? 84 : 0));
        int height = (int)Detail(b, inner, 0, draw: false);
        S.List(b, detail, inner, height, off => Detail(b, inner, off, draw: true));
        if (claim)
            S.Button(b, new Rectangle(card.X + 14, card.Bottom - 90, card.Width - 28, 76), "Collect reward", () =>
            {
                // The reward comes from the game's own journal, so nothing about it can go wrong here.
                if (S.CanAct()) { Game1.activeClickableMenu = new QuestLog(); Game1.playSound("bigSelect"); }
            }, on: true);
    }

    float Detail(SpriteBatch b, Rectangle r, int off, bool draw)
    {
        float y = r.Y - off;
        void Block(string s, Color c, SpriteFont font)
        {
            foreach (string line in Ui.Lines(s, r.Width - 8, font)) { if (draw) Ui.Text(b, line.TrimEnd(), r.X, y, c, font); y += font.LineSpacing; }
        }
        Block(pick.GetName(), Ui.Ink, Ui.Big);
        if (pick.IsTimedQuest() && pick.GetDaysLeft() > 0) Block(pick.GetDaysLeft() == 1 ? "Last day" : $"{pick.GetDaysLeft()} days left", pick.GetDaysLeft() <= 2 ? Ui.Bad : Ui.Faint, Ui.Small);
        y += 8;
        Block(pick.GetDescription(), Ui.Faint, Ui.Small);
        y += 12;
        if (pick.ShouldDisplayAsComplete()) Block("Done!", Ui.Good, Ui.Big);
        else
        {
            var steps = pick.GetObjectiveDescriptions();
            var order = pick as StardewValley.SpecialOrders.SpecialOrder;
            for (int i = 0; i < steps.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(steps[i])) continue;
                bool done = order != null && i < order.objectives.Count && order.objectives[i].IsComplete();
                if (draw) Ui.Cursor(b, done ? Ui.CheckOn : Ui.CheckOff, r.X, y + 6, 3);
                foreach (string line in Ui.Lines(steps[i], r.Width - 48, Ui.Big)) { if (draw) Ui.Text(b, line.TrimEnd(), r.X + 40, y, done ? Ui.Good : Ui.Ink); y += Ui.Big.LineSpacing; }
                if (order != null && i < order.objectives.Count && order.objectives[i].GetMaxCount() > 1)
                {
                    if (draw) Ui.Text(b, $"{order.objectives[i].GetCount()} / {order.objectives[i].GetMaxCount()}", r.X + 40, y, Ui.Faint, Ui.Small);
                    y += Ui.Small.LineSpacing + 4;
                }
            }
        }
        if (pick.HasMoneyReward() && pick.GetMoneyReward() > 0)
        {
            y += 12;
            if (draw) Ui.Money(b, pick.GetMoneyReward(), r.X, y);
            y += Ui.Big.LineSpacing;
        }
        return y - r.Y + off;
    }

    void DrawBundles(SpriteBatch b, Rectangle r)
    {
        if (closed != null || open.Count == 0)
        {
            Ui.Wrap(b, closed ?? "Looking...", r.X + 14, r.Y + 14, r.Width - 28, 4, Ui.Faint);
            return;
        }
        // Everything you're carrying that a bundle would take lights up green.
        int slot = 72, cols = (r.Width - 52) / slot, y0 = 0;
        var tops = new int[open.Count + 1];
        for (int i = 0; i < open.Count; i++) { tops[i] = y0; y0 += 78 + (open[i].Needs.Count + cols - 1) / cols * slot + 24; }
        S.List(b, rooms, r, y0, off =>
        {
            for (int i = 0; i < open.Count; i++)
            {
                var bundle = open[i];
                int h = 70 + (bundle.Needs.Count + cols - 1) / cols * slot + 20;
                var card = new Rectangle(r.X, r.Y + tops[i] - off, r.Width, h);
                if (!S.Visible(card)) continue;
                Ui.Card(b, card);
                Ui.Text(b, Ui.Fit(bundle.Name, 460), card.X + 28, card.Y + 20);
                Ui.Right(b, $"{bundle.Room}   {bundle.Given}/{bundle.Pick}", card.Right - 32, card.Y + 28, Ui.Faint, Ui.Small);
                for (int n = 0; n < bundle.Needs.Count; n++)
                {
                    var need = bundle.Needs[n];
                    var c = new Rectangle(card.X + 26 + n % cols * slot, card.Y + 66 + n / cols * slot, 64, 64);
                    if (need.Id == "-1") { Ui.Money(b, need.Count, c.X, c.Y + 8, Ui.Ink); continue; }
                    bool have = !need.Done && Game1.player.Items.Any(it => BundleData.Takes(need, it));
                    Ui.SlotFrame(b, c);
                    if (need.Icon != null)
                    {
                        var icon = need.Icon;
                        Shell.DrawStack(b, icon, c, 0.85f, need.Done ? 0.35f : 1f);
                        S.Hot(c, () => S.ShowInfo(icon));
                    }
                    if (need.Done) Ui.Cursor(b, Ui.CheckOn, c.Right - 34, c.Bottom - 34, 3);
                    else if (have) Ui.Frame(b, c, Ui.Good);
                }
            }
        });
    }
}
