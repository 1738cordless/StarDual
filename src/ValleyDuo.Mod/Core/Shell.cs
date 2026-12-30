using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace ValleyDuo;

/// <summary>Everything on the second screen: picks what to show, lays it out for the screen's real size, and turns
/// touches into taps, holds, scrolls and drags on what was last drawn.</summary>
public sealed partial class Shell
{
    public readonly IModHelper Helper;
    public readonly IMonitor Monitor;
    public readonly ModConfig Config;

    readonly Dictionary<string, View> pages = new();
    /// <summary>Page names in their default order.</summary>
    public static readonly string[] PageNames = { "Home", "Bag", "Map", "People", "Farm", "Journal", "Craft", "Skills", "Almanac", "Aim", "Settings" };

    readonly View title, loading, cutscene, choices, shop, chest, bin, menuBag, bundle, shipped, levelUp, saving;

    public Shell(IModHelper helper, IMonitor monitor, ModConfig config)
    {
        Helper = helper; Monitor = monitor; Config = config;
        T Make<T>() where T : View, new() => new T { S = this };
        pages["Home"] = Make<HomePage>(); pages["Bag"] = Make<BagPage>(); pages["Map"] = Make<MapView>(); pages["People"] = Make<PeoplePage>();
        pages["Farm"] = Make<FarmPage>(); pages["Journal"] = Make<JournalPage>(); pages["Craft"] = Make<CraftPage>(); pages["Skills"] = Make<SkillsView>();
        pages["Almanac"] = Make<AlmanacPage>();
        pages["Aim"] = Make<AimPage>(); pages["Settings"] = Make<SettingsPage>();
        title = Make<TitleView>(); loading = Make<LoadingView>(); cutscene = Make<CutsceneView>(); choices = Make<ChoicesView>(); shop = Make<ShopView>();
        chest = Make<ChestView>(); bin = Make<BinView>(); menuBag = Make<MenuBagView>(); bundle = Make<BundleView>(); shipped = Make<ShippedView>();
        levelUp = Make<LevelUpView>(); saving = Make<SavingView>();

        // Drop names this version doesn't know and add new pages at the end. Settings can't be hidden.
        config.TabOrder = config.TabOrder.Where(PageNames.Contains).Distinct().ToList();
        foreach (string name in PageNames.Except(config.TabOrder).ToList())
        {
            // A page that's new in this version goes next to its neighbour, not behind Settings.
            int after = Array.IndexOf(PageNames, name) - 1, at = after >= 0 ? config.TabOrder.IndexOf(PageNames[after]) : -1;
            config.TabOrder.Insert(at >= 0 ? at + 1 : config.TabOrder.Count, name);
        }
        config.HiddenTabs = config.HiddenTabs.Where(n => PageNames.Contains(n) && n != "Settings").Distinct().ToList();
        page = Tabs.Contains(config.LastTab) ? config.LastTab : Tabs[0];
    }

    // ---------- layout ----------

    public int W { get; private set; }
    public int H { get; private set; }
    /// <summary>Pixels drawn per unit: 1 at full resolution.</summary>
    public float Quality { get; private set; } = 1f;

    const int SideW = 300, TabH = 80, Gap = 8;
    float barScale;
    Rectangle bar, panel;

    /// <summary>Fits the layout to a screen. The game's UI keeps its own pixel size where the screen allows it, which is
    /// the case on 4:3 and near-square handheld screens around 1000 pixels high; bigger ones scale up in whole or half steps.</summary>
    public (int w, int h) Layout(int screenW, int screenH, bool half)
    {
        float fit = Math.Min(screenW / 1200f, screenH / 900f);
        float scale = fit >= 1.5f ? MathF.Floor(fit * 2f) / 2f : fit >= 1f ? 1f : fit;
        W = (int)MathF.Round(screenW / scale);
        H = (int)MathF.Round(screenH / scale);
        Quality = half ? 0.5f : Math.Min(1f, scale);
        barScale = Math.Min(1.5f, (W - 16) / 800f);
        int barW = (int)(800 * barScale), barH = (int)(96 * barScale);
        bar = new Rectangle((W - barW) / 2, H - barH - 4, barW, barH);
        Arrange();
        return ((int)MathF.Round(W * Quality), (int)MathF.Round(H * Quality));
    }

    /// <summary>The toolbar is down here. If not, it's on the top screen, and pages get its room.</summary>
    public bool HasToolbar => Config.MoveToolbar;

    /// <summary>Everything above the toolbar, or down to the edge without one. Looked at for every picture, as the
    /// setting can change at any time.</summary>
    void Arrange()
    {
        int top = Gap + TabH - 4, bottom = HasToolbar ? bar.Y - 6 : H - Gap;
        panel = new Rectangle(Gap, top, W - SideW - Gap * 2 - 4, bottom - top);
    }

    // ---------- what to show ----------

    string page;
    View current;
    readonly HashSet<string> broken = new();

    public List<string> Tabs => Config.TabOrder.Where(n => !Config.HiddenTabs.Contains(n)).ToList();
    public string Page => page;
    public View Current => current;
    public bool OnTitle => current == title;
    public bool Loading => current == null || current == loading;
    public bool Lively => current?.Lively == true;
    public string ShowingName => current?.GetType().Name ?? "nothing";

    static bool Festival => Game1.CurrentEvent?.isFestival == true;

    /// <summary>The touch version of the menu open on the top screen, if there is one.</summary>
    View MenuView()
    {
        var menu = Game1.activeClickableMenu;
        if (menu == null || broken.Contains(menu.GetType().FullName)) return null;
        return menu switch
        {
            DialogueBox { isQuestion: true } d when d.responses?.Length > 0 => choices,
            ShopMenu => shop,
            JunimoNoteMenu => bundle,
            ShippingMenu => shipped,
            LevelUpMenu => levelUp,
            SaveGameMenu => saving,
            ItemGrabMenu { shippingBin: true } => bin,
            ItemGrabMenu { ItemsToGrabMenu: not null } => chest,
            MenuWithInventory { inventory: not null } => menuBag,
            _ => null,
        };
    }

    /// <summary>This kind of menu went wrong here before, so it is left to the top screen.</summary>
    public bool GaveUpOn(IClickableMenu menu) => broken.Contains(menu.GetType().FullName);

    View Pick()
    {
        if (!Context.IsWorldReady)
            return Game1.activeClickableMenu is TitleMenu ? title : Game1.activeClickableMenu is SaveGameMenu ? saving : loading;
        if (MenuView() is View v) return v;
        if (GoingToBed) return choices;
        if ((Game1.eventUp && !Festival) || Game1.farmEvent != null) return cutscene;
        return pages[page];
    }

    /// <summary>You're in control on the top screen: no menu, cutscene or animation has the farmer.</summary>
    public bool Free => Context.IsWorldReady && Game1.activeClickableMenu == null && (!Game1.eventUp || Festival) && Game1.farmEvent == null
        && !Game1.fadeToBlack && !Game1.dialogueUp;

    /// <summary>Safe to change what's in the bag from here.</summary>
    public bool CanAct()
    {
        if (Free && !Game1.player.UsingTool && Game1.player.CanMove && !Game1.player.isEating) return true;
        if (Context.IsWorldReady && Game1.activeClickableMenu != null) Say("Close the menu on the top screen first");
        return false;
    }

    public void Open(string name, bool sound = true)
    {
        if (!pages.ContainsKey(name) || Config.HiddenTabs.Contains(name)) return;
        infoItem = null; numpadMax = 0; typing = null;
        if (name != page && sound) Game1.playSound("smallSelect");
        // What a page shows is counted afresh when you turn to it.
        if (name != page) Farm.Stale = true;
        page = name;
        Config.LastTab = name;
        configDirty = true;
        Redraw();
    }

    /// <summary>Next or previous page, wrapping round.</summary>
    public void Turn(int by)
    {
        var tabs = Tabs;
        int i = Math.Max(0, tabs.IndexOf(page));
        Open(tabs[((i + by) % tabs.Count + tabs.Count) % tabs.Count]);
    }

    public T PageAs<T>(string name) where T : View => (T)pages[name];

    bool configDirty;
    public void SaveConfig() => configDirty = true;

    // ---------- every tick ----------

    int version;
    public void Redraw() => version++;

    public void Tick()
    {
        var now = Pick();
        var before = current;
        if (now != current)
        {
            if (current == title) TitleView.ClearPadOwnership();
            current = now;
            ForgetTouch();
            infoItem = null; numpadMax = 0; typing = null;
            try { now.Opened(); } catch (Exception ex) { Failed(now, ex); }
            Redraw();
        }
        try { current.Tick(); } catch (Exception ex) { Failed(current, ex); }
        TickVeil(before);
        TickTouch();
        TickIdle();
        TickNear();
        if (toast != null && Game1.ticks > toastUntil) { toast = null; Redraw(); }
        if (configDirty && Game1.ticks % 120 == 0) { configDirty = false; Helper.WriteConfig(Config); }
    }

    public int Interval
    {
        get
        {
            if (current == null || Dimmed >= 1f) return 0;
            int n = current.Interval;
            if (veil is > 0f and < 1f || dragging || scrolling != null || gliding != null || MoneyMoving || clockShake) return 2;
            if (!current.Full && WeaponCooling) return n == 0 ? 4 : Math.Min(n, 4);
            if (!current.Full && Blinking) return n == 0 ? 20 : Math.Min(n, 20);
            return n;
        }
    }

    /// <summary>A cheap fingerprint of what's on screen; it changes when the picture would. Runs every other tick.</summary>
    public int StateKey()
    {
        // Nothing to see on a dark screen, so nothing to draw or work out.
        if (Dimmed >= 1f) return 1;
        var h = new HashCode();
        h.Add(Dimmed); h.Add(Nudge); h.Add(near?.Name); h.Add(nearState);
        h.Add(version); h.Add(HasToolbar); h.Add(current?.GetType()); h.Add(pressed);
        if (Context.IsWorldReady)
        {
            var p = Game1.player;
            h.Add(Game1.timeOfDay); h.Add(Game1.dayOfMonth); h.Add(Game1.weatherIcon); h.Add(p.Money);
            h.Add((int)p.Stamina); h.Add(p.MaxStamina); h.Add(p.health); h.Add(p.maxHealth); h.Add(p.exhausted.Value);
            h.Add(eatSure > Game1.ticks); h.Add(p.isEating);
            h.Add(p.CurrentToolIndex); h.Add(p.buffs.AppliedBuffs.Count); h.Add(BuffCount); h.Add(Free);
            var items = p.Items;
            h.Add(items.Count);
            for (int i = 0; i < items.Count; i++)
                if (items[i] is Item it)
                {
                    h.Add(i); h.Add(it.QualifiedItemId); h.Add(it.Stack); h.Add(it.Quality);
                    if (it is StardewValley.Tools.WateringCan can) h.Add(can.WaterLeft);
                }
        }
        try { current?.Key(ref h); } catch (Exception ex) { Failed(current, ex); }
        return h.ToHashCode();
    }

    /// <summary>A view threw: write it down once and stop using it for that menu, so the rest keeps working.</summary>
    void Failed(View v, Exception ex)
    {
        Monitor.LogOnce($"{v?.GetType().Name} had a problem ({Game1.activeClickableMenu?.GetType().FullName ?? page}): {ex}", LogLevel.Error);
        if (v != null && v == MenuView()) broken.Add(Game1.activeClickableMenu.GetType().FullName);
    }

    // ---------- drawing ----------

    Matrix matrix = Matrix.Identity;
    Rectangle? clip;
    float layerScale = 1f;
    static readonly RasterizerState Clipped = new() { ScissorTestEnable = true, CullMode = CullMode.None };

    void Begin(SpriteBatch b, SpriteSortMode sort = SpriteSortMode.Deferred)
    {
        if (clip is Rectangle c)
            b.GraphicsDevice.ScissorRectangle = OnPicture(c);
        b.Begin(sort, BlendState.AlphaBlend, Quality is 1f ? SamplerState.PointClamp : SamplerState.LinearClamp, null, clip != null ? Clipped : null, null,
            layerScale == 1f ? matrix : Matrix.CreateScale(layerScale) * matrix);
    }

    /// <summary>Runs a draw with everything scaled, so game code that only knows its own size can fill a bigger box.</summary>
    public void Scaled(SpriteBatch b, float scale, Action draw, SpriteSortMode sort = SpriteSortMode.Deferred)
    {
        float before = layerScale;
        b.End();
        layerScale = before * scale;
        Begin(b, sort);
        try { draw(); }
        finally
        {
            b.End();
            layerScale = before;
            Begin(b);
        }
    }

    /// <summary>Runs a draw with everything moved over, for the game's sprites that only know their place on the top screen.</summary>
    public void Moved(SpriteBatch b, int dx, int dy, Action draw)
    {
        var before = matrix;
        b.End();
        matrix = Matrix.CreateTranslation(dx, dy, 0f) * before;
        Begin(b);
        try { draw(); }
        finally
        {
            b.End();
            matrix = before;
            Begin(b);
        }
    }

    /// <summary>Lets world drawing use the batch and device directly, clipped to a box.</summary>
    public void Raw(SpriteBatch b, Rectangle r, Action<Matrix, Rectangle> draw)
    {
        b.End();
        try { draw(matrix, OnPicture(r)); }
        finally { Begin(b); }
    }

    public void Draw(SpriteBatch b)
    {
        Hold();
        clip = null; layerScale = 1f;
        hits.Clear(); drops.Clear(); scrolls.Clear();
        if (current == null || W == 0) return;
        Arrange();
        try
        {
            Begin(b);
            if (current.Full) current.Draw(b, new Rectangle(0, 0, W, H));
            else
            {
                DrawBackdrop(b);
                b.End();
                Shift();
                Begin(b);
                DrawSidebar(b);
                if (current.Heading is string heading) DrawHeading(b, heading);
                Ui.Shade(b, panel);
                Ui.Panel(b, panel);
                if (current.Heading == null) DrawTabs(b);
                current.Draw(b, new Rectangle(panel.X + 24, panel.Y + 24, panel.Width - 48, panel.Height - 48));
                DrawToolbar(b);
            }
            if (infoItem != null) DrawInfo(b);
            if (numpadMax > 0) DrawNumpad(b);
            if (Typing) DrawKeyboard(b);
            if (toast != null) DrawToast(b);
            if (dragging) DrawDragged(b);
            else if (pressed is int p && p < hits.Count && hits[p].Glow && scrolling == null) Ui.Fill(b, hits[p].Area, Color.White * 0.28f);
            if (veil > 0f) Ui.Fill(b, new Rectangle(-8, -8, W + 16, H + 16), Color.Black * veil);
            if (Dimmed > 0f) Ui.Fill(b, new Rectangle(-8, -8, W + 16, H + 16), Color.Black * Dimmed);
            b.End();
        }
        catch (Exception ex)
        {
            Failed(current, ex);
            clip = null; layerScale = 1f;
            try { b.End(); } catch (InvalidOperationException) { }
            Hold();
            try
            {
                Begin(b);
                DrawBackdrop(b);
                Ui.Panel(b, panel);
                if (Context.IsWorldReady && !current.Full) { DrawSidebar(b); DrawToolbar(b); if (current.Heading == null) DrawTabs(b); }
                b.End();
            }
            catch (Exception) { try { b.End(); } catch (InvalidOperationException) { } }
        }
    }

    // The picture moves a little now and then to spare the screen, but only the panels do: scenery and full-screen
    // pictures reach the edges, and moving those would open a gap there.
    Point shifted;
    void Hold() { shifted = Point.Zero; matrix = Matrix.CreateScale(Quality); }
    void Shift()
    {
        // The softer picture has bigger pixels, so it moves by fewer of them.
        int by = Quality < 1f ? 1 : 2;
        shifted = new Point(Nudge.X * by / 2, Nudge.Y * by / 2);
        matrix = Matrix.CreateScale(Quality) * Matrix.CreateTranslation(shifted.X, shifted.Y, 0f);
    }
    /// <summary>Where something on the page lands in the finished picture.</summary>
    Rectangle OnPicture(Rectangle r) => new((int)(r.X * Quality) + shifted.X, (int)(r.Y * Quality) + shifted.Y, (int)(r.Width * Quality), (int)(r.Height * Quality));

    // ---------- touch targets, collected while drawing ----------

    sealed class Hit { public Rectangle Area; public Action Tap, Hold; public bool Glow; public int Slot = -1; }
    readonly List<Hit> hits = new();
    readonly List<(Rectangle area, Action<int> drop)> drops = new();
    readonly List<(Scroll scroll, Rectangle view)> scrolls = new();

    public void Hot(Rectangle r, Action tap, Action hold = null, bool glow = true) => AddHit(new Hit { Tap = tap, Hold = hold, Glow = glow }, r);

    void AddHit(Hit hit, Rectangle r)
    {
        if (layerScale != 1f) r = new Rectangle((int)(r.X * layerScale), (int)(r.Y * layerScale), (int)(r.Width * layerScale), (int)(r.Height * layerScale));
        if (clip is Rectangle c) r = Rectangle.Intersect(r, c);
        if (r.Width <= 0 || r.Height <= 0) return;
        hit.Area = r;
        hits.Add(hit);
    }

    /// <summary>A place a dragged bag item can be let go.</summary>
    public void DropZone(Rectangle r, Action<int> drop) => drops.Add((r, drop));

    /// <summary>Whatever is drawn next covers what's there: only its own touch targets count.</summary>
    void Cover() { hits.Clear(); drops.Clear(); scrolls.Clear(); }

    /// <summary>A button in the game's style. Greyed out it still answers, so it can say why.</summary>
    public void Button(SpriteBatch b, Rectangle r, string label, Action tap, bool enabled = true, Action<SpriteBatch, int, int> icon = null, bool on = false, SpriteFont font = null)
    {
        Ui.Card(b, r, on ? Ui.Lit : enabled ? Color.White : Ui.Off);
        int iconW = icon != null ? 60 : 0;
        if (icon != null)
        {
            float text = Math.Min(Ui.Size(label, font).X, r.Width - 32 - iconW);
            int x = (int)(r.X + (r.Width - iconW - text) / 2);
            icon(b, label.Length == 0 ? r.Center.X - 24 : x, r.Center.Y - 24);
            if (label.Length > 0) Ui.Centered(b, label, new Rectangle(x + iconW, r.Y, (int)Math.Ceiling(text) + 1, r.Height), enabled ? Ui.Ink : Ui.Faint, font);
        }
        else Ui.Centered(b, label, new Rectangle(r.X + 12, r.Y, r.Width - 24, r.Height), enabled ? Ui.Ink : Ui.Faint, font);
        Hot(r, tap);
    }

    /// <summary>Two or more joined switches, like Map | Gifts.</summary>
    public void Switch(SpriteBatch b, Rectangle r, string[] labels, int on, Action<int> pick)
    {
        // Even boxes, unless a label would touch its frame: then each gets the room its own label needs.
        int even = r.Width / labels.Length, x = r.X;
        var text = labels.Select(l => Ui.Size(l).X).ToArray();
        float spare = (r.Width - text.Sum()) / labels.Length;
        bool tight = text.Max() + 48 > even - 4;
        for (int i = 0; i < labels.Length; i++)
        {
            int k = i, w = !tight ? even : i == labels.Length - 1 ? r.Right - x : (int)(text[i] + spare);
            var c = new Rectangle(x, r.Y, w - 4, r.Height);
            x += w;
            Ui.Card(b, c, i == on ? Color.White : Ui.Off);
            Ui.Centered(b, labels[i], c, i == on ? Ui.Ink : Ui.Ink * 0.72f);
            Hot(c, () => { if (k != on) { Game1.playSound("smallSelect"); pick(k); Redraw(); } });
        }
    }

    /// <summary>Draws a list clipped to its window; the callback gets how far it is scrolled.</summary>
    public void List(SpriteBatch b, Scroll s, Rectangle view, int height, Action<int> draw)
    {
        s.View = view;
        s.Max = Math.Max(0, height - view.Height);
        s.Clamp();
        scrolls.Add((s, view));
        b.End();
        clip = view;
        Begin(b);
        try { draw((int)s.Y); }
        finally
        {
            b.End();
            clip = null;
            Begin(b);
        }
        // The game's own arrows, only on sides with more to see.
        if (s.Y > 4) Ui.Cursor(b, Ui.ArrowUp, view.Right - 40, view.Y - 6, 3);
        if (s.Y < s.Max - 4) Ui.Cursor(b, Ui.ArrowDown, view.Right - 40, view.Bottom - 32, 3);
    }

    /// <summary>Draws only what falls inside a box; touch targets are cut off there too.</summary>
    public void Clip(SpriteBatch b, Rectangle view, Action draw)
    {
        b.End();
        clip = view;
        Begin(b);
        try { draw(); }
        finally
        {
            b.End();
            clip = null;
            Begin(b);
        }
    }

    public bool Visible(Rectangle r) => clip is not Rectangle c || r.Intersects(c);
}
