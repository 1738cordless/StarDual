using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;

namespace ValleyDuo;

/// <summary>Full-screen moments: big buttons in the game's lettering, and words with dots that keep time.</summary>
static class Big
{
    /// <summary>A large button that bobs gently while it can be pressed.</summary>
    public static void Button(Shell s, SpriteBatch b, Rectangle r, string label, bool enabled, Action tap)
    {
        s.Hot(r, () => { if (enabled) tap(); }, glow: false);
        if (enabled) r.Y += (int)Math.Round(Math.Sin(Game1.ticks / 12.0) * 6);
        IClickableMenu.drawTextureBox(b, Game1.mouseCursors, Ui.ButtonSrc, r.X, r.Y, r.Width, r.Height, enabled ? Color.White : Color.Gray, 4f, false);
        SpriteText.drawString(b, label, r.Center.X - SpriteText.getWidthOfString(label) / 2, r.Center.Y - 22, 999999, -1, 999999, enabled ? 1f : 0.5f);
    }

    /// <summary>A small, still Skip button in the corner where the game has its own.</summary>
    public static Rectangle Skip(SpriteBatch b, Rectangle screen)
    {
        const string text = "Skip";
        int words = (int)Ui.Size(text).X, w = words + 124, h = 84;
        var r = new Rectangle(screen.Right - w - 28, screen.Bottom - h - 28, w, h);
        Ui.Shade(b, r);
        Ui.Card(b, r);
        Ui.Text(b, text, r.X + 32, r.Y + (h - Ui.Size(text).Y) / 2 + 3);
        Ui.Cursor(b, Ui.ArrowRight, r.X + 32 + words + 14, r.Y + 20);
        return r;
    }

    /// <summary>"Loading" with one, two, three dots. The word stays put; only the dots come and go.</summary>
    public static void Waiting(SpriteBatch b, string word, int cx, int cy)
    {
        word = word.TrimEnd('.', ' ', '\u2026');
        int dots = Game1.ticks / 24 % 4;
        int w = SpriteText.getWidthOfString(word), all = w + 3 * SpriteText.getWidthOfString("."), x = cx - all / 2;
        SpriteText.drawString(b, word, x, cy - 22, color: SpriteText.color_White);
        for (int i = 0; i < dots; i++) SpriteText.drawString(b, ".", x + w + i * SpriteText.getWidthOfString("."), cy - 22, color: SpriteText.color_White);
    }
}

public sealed class LoadingView : View
{
    public override bool Full => true;
    public override int Interval => 12;
    public override void Draw(SpriteBatch b, Rectangle r)
    {
        Ui.Fill(b, r, Color.Black);
        Big.Waiting(b, "Loading", r.Center.X, r.Center.Y);
    }
}

public sealed class SavingView : View
{
    public override bool Full => true;
    public override int Interval => 12;
    public override void Draw(SpriteBatch b, Rectangle r)
    {
        // Black, like the top screen: this picture stands still until the save is written.
        Ui.Fill(b, r, Color.Black);
        Ui.Title(b, "Saving...", r.Center.X, r.Center.Y - 22, SpriteText.color_White);
    }
}

/// <summary>Cutscenes: the valley, the game's logo, and a Skip button when the scene can be skipped. What happens on the
/// farm overnight keeps the night sky.</summary>
public sealed class CutsceneView : View
{
    Texture2D logo;
    public override bool Full => true;
    static bool CanSkip => Game1.eventUp && Game1.CurrentEvent is Event { skippable: true, skipped: false };
    static bool Overnight => Game1.farmEvent != null;
    public override int Interval => Overnight ? 2 : 0;
    public override void Key(ref HashCode h) { h.Add(CanSkip); h.Add(Overnight); }

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        if (Overnight) { S.NightSky(b); return; }
        S.DrawBackdrop(b);
        logo ??= Game1.content.Load<Texture2D>("Minigames\\TitleButtons");
        var src = new Rectangle(0, 0, 398, 187);
        float k = r.Width >= 1200 && r.Height >= 760 ? 3f : 2f;
        b.Draw(logo, new Vector2((r.Width - src.Width * k) / 2, r.Height * 0.08f), src, Color.White, 0f, Vector2.Zero, k, SpriteEffects.None, 0f);
        if (!CanSkip) return;
        S.Hot(Big.Skip(b, r), () =>
        {
            // The same steps as clicking Skip on the top screen.
            if (!CanSkip) return;
            Game1.CurrentEvent.skipped = true;
            Game1.CurrentEvent.skipEvent();
            Game1.freezeControls = false;
        });
    }
}

/// <summary>End of the day: the same night as the top screen, the day's total, and one big Continue.</summary>
public sealed class ShippedView : View
{
    MoneyDial dial;
    public override bool Full => true;
    public override int Interval => 2;
    static ShippingMenu Menu => Game1.activeClickableMenu as ShippingMenu;
    T Get<T>(string field) => S.Helper.Reflection.GetField<T>(Menu, field).GetValue();

    public override void Opened() => dial = null;

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        var menu = Menu;
        if (menu == null) return;
        // Fades in with the top screen, and its clouds are where the top screen's are.
        S.NightSky(b, Math.Clamp(1f - Get<int>("introTimer") / 3500f, 0f, 1f), Get<float>("weatherX"));
        if (!Get<bool>("outro")) S.NightLife(b, menu);
        string date = Get<bool>("newDayPlaque") ? Utility.getDateString() : Utility.getYesterdaysDate();
        int cx = r.Center.X, y = r.Height / 2 - 250;
        if (!Get<bool>("outro"))
        {
            SpriteText.drawStringWithScrollCenteredAt(b, date, cx, y);
            int intro = Get<int>("introTimer"), last = menu.categories.Count - 1;
            if (last >= 0 && intro < 2500 - last * 500) Total(b, menu, last, cx, y + 160);
            Big.Button(S, b, new Rectangle(cx - 260, y + 330, 520, 130), "Continue", intro <= 0 && menu.currentPage == -1, () =>
            {
                if (Menu?.currentPage == -1) Menu.receiveLeftClick(Menu.okButton.bounds.Center.X, Menu.okButton.bounds.Center.Y);
            });
            return;
        }
        // The top screen's farewell: it fades, and the date slides to the middle and turns over.
        float fade = Math.Clamp(1f - Get<int>("outroFadeTimer") / 800f, 0f, 1f);
        Ui.Fill(b, r, Color.Black * fade);
        int from = Math.Max(menu.categories[0].bounds.Y - 128, -64), to = Get<int>("centerY") - 64;
        float p = to > from ? Math.Clamp((Get<int>("dayPlaqueY") - from) / (float)(to - from), 0f, 1f) : 1f;
        SpriteText.drawStringWithScrollCenteredAt(b, date, cx, y + (int)(p * 218));
        int final = Get<int>("finalOutroTimer");
        if (final > 0) Ui.Fill(b, r, Color.Black * Math.Clamp(1f - final / 2000f, 0f, 1f));
    }

    /// <summary>The top screen's Total row, counting up in step with it (and without a second set of clicks).</summary>
    void Total(SpriteBatch b, ShippingMenu menu, int last, int cx, int y)
    {
        var from = Get<List<MoneyDial>>("categoryDials")[last];
        dial ??= new MoneyDial(7, false);
        dial.currentValue = from.currentValue;
        int x = cx - 256;
        Ui.Card(b, new Rectangle(x, y, 512, 104));
        SpriteText.drawString(b, menu.categories[last].hoverText, x + 24, y + 26);
        for (int n = 0; n < 6; n++) Ui.Cursor(b, new Rectangle(355, 476, 7, 11), x + 308 + n * 24, y + 32);
        dial.draw(b, new Vector2(x + 288, y + 40), from.currentValue);
        Ui.Cursor(b, new Rectangle(408, 476, 9, 11), x + 456, y + 32);
    }
}

/// <summary>A new level: the banner, what it brings, and the two professions as big buttons when there's a choice.</summary>
public sealed class LevelUpView : View
{
    public override bool Full => true;
    public override int Interval => 2;
    static LevelUpMenu Menu => Game1.activeClickableMenu as LevelUpMenu;

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        var menu = Menu;
        if (menu == null) return;
        S.NightSky(b);
        int cx = r.Center.X, y = Math.Max(20, r.Height / 2 - 400);
        Ui.Cursor(b, new Rectangle(363, 87, 58, 22), cx - 174, y, 6);
        b.Draw(Game1.buffsIcons, new Vector2(cx - 32, y + 148), S.Helper.Reflection.GetField<Rectangle>(menu, "sourceRectForLevelIcon").GetValue(), Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0f);
        Ui.Title(b, S.Helper.Reflection.GetField<string>(menu, "title").GetValue() ?? "", cx, y + 226, SpriteText.color_White);
        bool ready = menu.isActive && menu.informationUp && menu.readyToClose();
        if (!menu.isProfessionChooser)
        {
            var extra = S.Helper.Reflection.GetField<List<string>>(menu, "extraInfoForLevel").GetValue();
            int line = y + 300;
            foreach (string s in extra) { Ui.Outlined(b, Ui.Fit(s, r.Width - 80), cx - Math.Min(Ui.Size(s).X, r.Width - 80) / 2, line, Color.White); line += 52; }
            Big.Button(S, b, new Rectangle(cx - 260, Math.Max(line + 30, y + 460), 520, 130), "Continue", ready, () => { if (Menu is { isActive: true, isProfessionChooser: false } m && m.readyToClose()) m.okButtonClicked(); });
            return;
        }
        var choices = S.Helper.Reflection.GetField<List<int>>(menu, "professionsToChoose").GetValue();
        int w = Math.Min(560, (r.Width - 80) / 2);
        for (int k = 0; k < Math.Min(choices.Count, 2); k++)
        {
            int id = choices[k];
            var c = new Rectangle(cx + (k == 0 ? -w - 12 : 12), y + 310, w, 420);
            Ui.Card(b, c);
            Ui.Cursor(b, new Rectangle(id % 6 * 16, 624 + id / 6 * 16, 16, 16), c.Center.X - 40, c.Y + 32, 5);
            Ui.Title(b, LevelUpMenu.getProfessionTitleFromNumber(id), c.Center.X, c.Y + 126, Theme.Quill);
            var about = LevelUpMenu.getProfessionDescription(id);
            Ui.Wrap(b, about.Count > 1 ? string.Join(" ", about.GetRange(1, about.Count - 1)) : "", c.X + 32, c.Y + 196, c.Width - 60, 3, Ui.Faint);
            Ui.Centered(b, "Tap to choose", new Rectangle(c.X, c.Bottom - 72, c.Width, 48), ready ? Ui.Good : Ui.Off);
            S.Hot(c, () => Choose(id));
        }
    }

    /// <summary>The menu ignores clicks and reads the pad itself, so these are its own steps for picking one.</summary>
    static void Choose(int id)
    {
        var menu = Menu;
        if (menu is not { isActive: true, isProfessionChooser: true, informationUp: true } || !menu.readyToClose() || Game1.player.professions.Contains(id)) return;
        Game1.player.professions.Add(id);
        menu.getImmediateProfessionPerk(id);
        menu.isActive = false;
        menu.informationUp = false;
        menu.isProfessionChooser = false;
        menu.RemoveLevelFromLevelList();
        Game1.playSound("coin");
    }
}
