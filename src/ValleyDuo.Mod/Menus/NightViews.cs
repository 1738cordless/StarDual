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

/// <summary>A new level, looking like the one on the top screen: black behind it, the banner with its sparkles, and the
/// game's own box and colours. The buttons are bigger, for a finger.</summary>
public sealed class LevelUpView : View
{
    public override bool Full => true;
    public override int Interval => 2;
    static LevelUpMenu Menu => Game1.activeClickableMenu as LevelUpMenu;
    static readonly Rectangle Banner = new(363, 87, 58, 22);
    const int HeadH = 132, Pad = 44;

    T Get<T>(string field) => S.Helper.Reflection.GetField<T>(Menu, field).GetValue();

    // The top screen isn't recoloured, so this isn't either.
    public override void Draw(SpriteBatch b, Rectangle r) => Theme.Untouched(() => DrawMenu(b, r));

    void DrawMenu(SpriteBatch b, Rectangle r)
    {
        Ui.Fill(b, r, Color.Black);
        var menu = Menu;
        // The top screen waits a moment in the dark as well.
        if (menu == null || Get<int>("timerBeforeStart") > 0) return;
        bool ready = menu.isActive && menu.informationUp && menu.readyToClose(), choosing = menu.isProfessionChooser;
        var extra = Get<List<string>>("extraInfoForLevel");
        var recipes = Get<List<CraftingRecipe>>("newCraftingRecipes");
        int w = Math.Min(1080, r.Width - 80), body = 330;
        if (!choosing)
        {
            body = extra.Count * 52;
            foreach (var recipe in recipes) body += RecipeH(recipe);
        }
        int most = r.Height - 24 * 2 - 140 - (choosing ? 0 : 160), h = Math.Min(most, HeadH + body + Pad + 12);
        int all = 140 + h + (choosing ? 0 : 160), cx = r.Center.X, y = Math.Max(24, (r.Height - all) / 2 + 20);
        if (y + all > r.Height - 12) y = Math.Max(12, r.Height - 12 - all);

        // The top screen's own sparkles, around the banner as they are up there, one and a half times the size.
        S.Moved(b, (int)(cx - (menu.xPositionOnScreen + menu.width / 2) * 1.5f), (int)(y - (menu.yPositionOnScreen - 20) * 1.5f), () => S.Scaled(b, 1.5f, () =>
        {
            foreach (var star in Get<TemporaryAnimatedSpriteList>("littleStars")) star.draw(b, localPosition: true);
        }));
        Ui.Cursor(b, Banner, cx - 174, y, 6);
        if (!menu.informationUp) return;

        var box = new Rectangle(cx - w / 2, y + 140, w, h);
        Frame(b, box);
        var icon = Get<Rectangle>("sourceRectForLevelIcon");
        Ui.Icon(b, Game1.buffsIcons, icon, box.X + Pad, box.Y + 38, 4);
        Ui.Icon(b, Game1.buffsIcons, icon, box.Right - Pad - 64, box.Y + 38, 4);
        string title = Get<string>("title") ?? "";
        var ink = Game1.textColor;
        if (choosing)
        {
            Ui.Centered(b, title, new Rectangle(box.X + 120, box.Y + 32, w - 240, 48), ink);
            Ui.Centered(b, Game1.content.LoadString("Strings\\UI:LevelUp_ChooseProfession"), new Rectangle(box.X + 120, box.Y + 78, w - 240, 36), ink, Ui.Small);
            DrawChoice(b, box, ready);
            return;
        }
        Ui.Centered(b, title, new Rectangle(box.X + 120, box.Y + 46, w - 240, 48), ink);
        int line = box.Y + HeadH;
        foreach (string s in extra)
        {
            Ui.Centered(b, s, new Rectangle(box.X + Pad, line, w - Pad * 2, 48), ink, Ui.Size(s).X <= w - Pad * 2 ? Ui.Big : Ui.Small);
            line += 52;
        }
        foreach (var recipe in recipes)
        {
            int rowH = RecipeH(recipe);
            if (line + rowH > box.Bottom - 28) break;
            string kind = Game1.content.LoadString("Strings\\UI:LearnedRecipe_" + (recipe.isCookingRecipe ? "cooking" : "crafting"));
            string text = Game1.content.LoadString("Strings\\UI:LevelUp_NewRecipe", kind, recipe.DisplayName);
            int room = w - Pad * 2 - 80;
            var font = Ui.Size(text).X <= room ? Ui.Big : Ui.Small;
            text = Ui.Fit(text, room, font);
            float tw = Ui.Size(text, font).X, x = cx - (tw + 80) / 2;
            Ui.Text(b, text, x, line + (rowH - Ui.Size(text, font).Y) / 2 + 3, ink, font);
            var data = recipe.GetItemData(useFirst: true);
            Ui.Icon(b, data.GetTexture(), data.GetSourceRect(), x + tw + 16, line + 4, recipe.bigCraftable ? 3 : 4);
            line += rowH;
        }
        Big.Button(S, b, new Rectangle(cx - 260, box.Bottom + 24, 520, 120), "Continue", ready, () => { if (Menu is { isActive: true, isProfessionChooser: false } m && m.readyToClose()) m.okButtonClicked(); });
    }

    static int RecipeH(CraftingRecipe recipe) => recipe.bigCraftable ? 104 : 72;

    /// <summary>The two professions side by side, split by the box's own wooden bars.</summary>
    void DrawChoice(SpriteBatch b, Rectangle box, bool ready)
    {
        var choices = Get<List<int>>("professionsToChoose");
        int top = box.Y + 112, mid = box.Center.X;
        void Tile(int i, Rectangle to) => b.Draw(Game1.menuTexture, to, Game1.getSourceRectForStandardTileSheet(Game1.menuTexture, i), Color.White);
        Tile(4, new Rectangle(box.X, top, 64, 64)); Tile(6, new Rectangle(box.X + 64, top, box.Width - 128, 64)); Tile(7, new Rectangle(box.Right - 64, top, 64, 64));
        Tile(59, new Rectangle(mid - 32, top, 64, 64)); Tile(63, new Rectangle(mid - 32, top + 64, 64, box.Bottom - top - 128)); Tile(62, new Rectangle(mid - 32, box.Bottom - 64, 64, 64));
        for (int k = 0; k < Math.Min(choices.Count, 2); k++)
        {
            int id = choices[k];
            var c = new Rectangle(k == 0 ? box.X + 32 : mid + 16, top + 48, box.Width / 2 - 48, box.Bottom - top - 80);
            // Green while the top screen's cursor is on it, like up there.
            var ink = Get<Color>(k == 0 ? "leftProfessionColor" : "rightProfessionColor");
            Ui.Cursor(b, new Rectangle(id % 6 * 16, 624 + id / 6 * 16, 16, 16), c.X + 20, c.Y + 14, 5);
            Ui.Name(b, LevelUpMenu.getProfessionTitleFromNumber(id), c.X + 116, c.Y + 54, c.Width - 128, ink);
            var about = LevelUpMenu.getProfessionDescription(id);
            Ui.Wrap(b, about.Count > 1 ? string.Join(" ", about.GetRange(1, about.Count - 1)) : "", c.X + 20, c.Y + 110, c.Width - 36, 4, ink, Ui.Small);
            Ui.Centered(b, "Tap to choose", new Rectangle(c.X, c.Bottom - 48, c.Width, 40), ready ? Color.Green : ink * 0.5f, Ui.Small);
            S.Hot(c, () => Choose(id));
        }
    }

    /// <summary>The game's thick wooden dialogue box, tile for tile.</summary>
    static void Frame(SpriteBatch b, Rectangle r)
    {
        void Tile(int x, int y, Rectangle to) => b.Draw(Game1.menuTexture, to, new Rectangle(x, y, 64, 64), Color.White);
        Tile(64, 128, new Rectangle(r.X + 28, r.Y + 28, r.Width - 64, r.Height - 64));
        Tile(0, 0, new Rectangle(r.X, r.Y, 64, 64)); Tile(192, 0, new Rectangle(r.Right - 64, r.Y, 64, 64));
        Tile(192, 192, new Rectangle(r.Right - 64, r.Bottom - 64, 64, 64)); Tile(0, 192, new Rectangle(r.X, r.Bottom - 64, 64, 64));
        Tile(128, 0, new Rectangle(r.X + 64, r.Y, r.Width - 128, 64)); Tile(128, 192, new Rectangle(r.X + 64, r.Bottom - 64, r.Width - 128, 64));
        Tile(0, 128, new Rectangle(r.X, r.Y + 64, 64, r.Height - 128)); Tile(192, 128, new Rectangle(r.Right - 64, r.Y + 64, 64, r.Height - 128));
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
