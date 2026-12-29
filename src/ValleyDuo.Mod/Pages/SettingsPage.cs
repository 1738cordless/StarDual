using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyDuo;

/// <summary>Which pages show and in what order, what the bumpers do, and what moves off the top screen.</summary>
public sealed class SettingsPage : View
{
    public static readonly string[] BumperModes = { "Pages", "PagesOnly", "ToolbarRows" };
    public static string BumperName(string mode) => mode switch { "PagesOnly" => "Pages only", "ToolbarRows" => "Toolbar rows", _ => "Pages + rows" };

    bool screens;
    readonly Scroll list = new(), opts = new();

    public override void Key(ref HashCode h) => h.Add(screens);

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        S.Switch(b, new Rectangle(r.X, r.Y, r.Width + 4, 72), new[] { "Controls & top screen", "Pages" }, screens ? 1 : 0, i => screens = i == 1);
        var rest = new Rectangle(r.X, r.Y + 84, r.Width, r.Height - 84);
        if (screens) DrawPages(b, rest); else DrawOptions(b, rest);
    }

    void DrawOptions(SpriteBatch b, Rectangle r)
    {
        var c = S.Config;
        var rows = new (string label, Func<bool> get, Action<bool> set)[]
        {
            ("Swipe sideways to turn the page", () => c.SwipePages, v => c.SwipePages = v),
            ("Dim the screen when you're away", () => c.ProtectScreen, v => c.ProtectScreen = v),
            ("Move the toolbar down here", () => c.MoveToolbar, v => c.MoveToolbar = v),
            ("Move the clock and gold down here", () => c.MoveClock, v => c.MoveClock = v),
            ("Move energy and health down here", () => c.MoveBars, v => c.MoveBars = v),
            ("Move buff icons down here", () => c.MoveBuffs, v => c.MoveBuffs = v),
            ("Hide SoManyToolbars' bag bar on top", () => c.MoveModToolbars, v => c.MoveModToolbars = v),
            ("Faster, softer picture", () => c.HalfResolution, v => c.HalfResolution = v),
        };
        const int rowH = 78;
        S.List(b, opts, r, 328 + rows.Length * rowH, off =>
        {
            int y = r.Y - off;
            Ui.Text(b, "LB and RB while you play", r.X + 10, y + 2, Ui.Faint, Ui.Small);
            S.Switch(b, new Rectangle(r.X, y + 32, r.Width, 72), BumperModes.Select(BumperName).ToArray(), Math.Max(0, Array.IndexOf(BumperModes, c.Bumpers)), i => { c.Bumpers = BumperModes[i]; S.SaveConfig(); });
            Ui.Text(b, c.Bumpers switch
            {
                "PagesOnly" => "Turns the page the moment you press.",
                "ToolbarRows" => "Swaps the toolbar row, like the game without this mod.",
                _ => "Tap to turn the page, hold to swap the toolbar row.",
            }, r.X + 10, y + 112, null, Ui.Small);
            y += 156;
            Ui.Text(b, "Colours down here", r.X + 10, y + 2, Ui.Faint, Ui.Small);
            S.Switch(b, new Rectangle(r.X, y + 32, r.Width, 72), Theme.Modes.Select(Theme.ModeName).ToArray(), Math.Max(0, Array.IndexOf(Theme.Modes, c.Colours)), i => { c.Colours = Theme.Modes[i]; S.SaveConfig(); });
            Ui.Text(b, c.Colours switch
            {
                "Game" => "Uses the menu art exactly as the game has it.",
                "Earthy" => "Soft wood, parchment and moss, to go with an earthy world.",
                "Night" => "Dark wood and light letters, easy on the eyes and the battery.",
                _ => $"Follows your recolour mods. Right now: {Theme.Now}.",
            }, r.X + 10, y + 112, null, Ui.Small);
            y += 156;
            foreach (var (label, get, set) in rows)
            {
                var row = new Rectangle(r.X, y, r.Width - 4, rowH - 6);
                y += rowH;
                if (!S.Visible(row)) continue;
                Ui.Card(b, row);
                Ui.Cursor(b, get() ? Ui.CheckOn : Ui.CheckOff, row.X + 22, row.Y + 18);
                Ui.Text(b, Ui.Fit(label, row.Width - 100), row.X + 78, row.Y + 16);
                S.Hot(row, () => { set(!get()); S.SaveConfig(); Game1.playSound("drumkit6"); });
            }
        });
    }

    void DrawPages(SpriteBatch b, Rectangle r)
    {
        var order = S.Config.TabOrder;
        const int rowH = 84;
        S.List(b, list, r, order.Count * rowH, off =>
        {
            for (int i = 0; i < order.Count; i++)
            {
                string name = order[i];
                int at = i;
                var row = new Rectangle(r.X, r.Y + i * rowH - off, r.Width - 4, rowH - 6);
                if (!S.Visible(row)) continue;
                bool shown = !S.Config.HiddenTabs.Contains(name), locked = name == "Settings";
                Ui.Card(b, row, shown ? Color.White : Ui.Off);
                S.DrawTab(b, name, row.X + 20, row.Y + 7, 4);
                Ui.Text(b, name, row.X + 102, row.Y + 18, shown ? Ui.Ink : Ui.Faint);
                if (!locked)
                {
                    Ui.Cursor(b, shown ? Ui.CheckOn : Ui.CheckOff, row.X + 430, row.Y + 21);
                    Ui.Text(b, "Show", row.X + 480, row.Y + 18, shown ? Ui.Ink : Ui.Faint);
                    S.Hot(new Rectangle(row.X + 410, row.Y, 190, row.Height), () =>
                    {
                        if (!S.Config.HiddenTabs.Remove(name)) S.Config.HiddenTabs.Add(name);
                        Game1.playSound("drumkit6"); S.SaveConfig();
                    });
                }
                if (i > 0) { Ui.Cursor(b, Ui.ArrowUp, row.Right - 194, row.Y + 15); S.Hot(new Rectangle(row.Right - 220, row.Y, 96, row.Height), () => Swap(at, at - 1)); }
                if (i < order.Count - 1) { Ui.Cursor(b, Ui.ArrowDown, row.Right - 92, row.Y + 15); S.Hot(new Rectangle(row.Right - 118, row.Y, 96, row.Height), () => Swap(at, at + 1)); }
            }
        });
    }

    void Swap(int a, int b)
    {
        var order = S.Config.TabOrder;
        (order[a], order[b]) = (order[b], order[a]);
        Game1.playSound("shwip");
        S.SaveConfig();
    }
}
