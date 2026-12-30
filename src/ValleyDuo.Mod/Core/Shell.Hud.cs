using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;
using StardewValley.Tools;

namespace ValleyDuo;

/// <summary>The parts that are always there: sky, clock and gold, bars, buffs, tabs and, unless it stays on top, the toolbar.</summary>
public sealed partial class Shell
{
    Texture2D clouds;

    /// <summary>0 by day, 1 once it's fully dark.</summary>
    static float Night
    {
        get
        {
            if (!Context.IsWorldReady || Game1.currentLocation == null) return 0f;
            int from = Game1.getStartingToGetDarkTime(Game1.currentLocation), to = Math.Max(from + 100, Game1.getTrulyDarkTime(Game1.currentLocation));
            float t = Utility.ConvertTimeToMinutes(Game1.timeOfDay) - Utility.ConvertTimeToMinutes(from);
            return Math.Clamp(t / Math.Max(1, Utility.ConvertTimeToMinutes(to) - Utility.ConvertTimeToMinutes(from)), 0f, 1f);
        }
    }

    /// <summary>The valley's sky from the title screen, following the game's clock and weather.</summary>
    public void DrawBackdrop(SpriteBatch b)
    {
        float night = Night;
        bool wet = Context.IsWorldReady && (Game1.isRaining || Game1.isSnowing) && Game1.weatherIcon is 4 or 5 or 7 or 999;
        var c = Game1.mouseCursors;
        clouds ??= Game1.content.Load<Texture2D>("Minigames\\Clouds");
        var full = new Rectangle(0, 0, W, H);
        Ui.Fill(b, full, Theme.Tone(new Color(64, 136, 248)));
        b.Draw(c, new Rectangle(0, -H / 2, W, H + H / 2), new Rectangle(703, 1912, 1, 264), Color.White);
        if (wet) Ui.Fill(b, full, new Color(92, 108, 132) * 0.75f);
        // The clouds move on with the clock, so they never sit still for long but never flicker either.
        int drift = Context.IsWorldReady ? Utility.ConvertTimeToMinutes(Game1.timeOfDay) : 0;
        for (int x = -(drift % 1024); x < W; x += 1024)
            b.Draw(clouds, new Vector2(x + 300, 120), new Rectangle(0, 0, 512, 337), Color.White * (wet ? 0.35f : 0.8f) * (1f - night * 0.8f), 0f, Vector2.Zero, 4f, SpriteEffects.None, 0f);
        if (night > 0f)
        {
            b.Draw(c, full, new Rectangle(639, 858, 1, 184), Color.White * night);
            for (int x = 0; x < W; x += 638 * 2) b.Draw(c, new Vector2(x, 0), new Rectangle(0, 1453, 638, 195), Color.White * night * 0.8f, 0f, Vector2.Zero, 2f, SpriteEffects.None, 0f);
        }
        if (Theme.Now == "night") Ui.Fill(b, full, Color.Black * 0.5f);
        // The seasonal hills, or straight from the game's sheet if those couldn't be made.
        var hills = Theme.Hills ?? c;
        int top = Theme.Hills != null ? 0 : 737;
        var hill = Color.Lerp(wet ? new Color(196, 206, 220) : Color.White, new Color(30, 62, 70), night);
        if (Theme.Now == "night") hill = Color.Lerp(hill, new Color(30, 62, 70), 0.55f);
        int hillY = H - 470;
        b.Draw(hills, new Vector2(-120, hillY - 60), new Rectangle(0, top + 149, 639, 148), hill, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0f);
        b.Draw(hills, new Vector2(0, hillY), new Rectangle(0, top, 639, 148), hill, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0f);
    }

    // ---------- clock, gold, bars ----------

    MoneyDial dial;
    bool MoneyMoving => dial != null && Context.IsWorldReady && dial.currentValue != Game1.player.Money && current is { Full: false };
    bool clockShake => Context.IsWorldReady && (Game1.dayTimeMoneyBox?.moneyShakeTimer > 0 || Game1.dayTimeMoneyBox?.timeShakeTimer > 0) && current is { Full: false };
    static bool WeaponCooling => Context.IsWorldReady && Game1.player.CurrentTool is MeleeWeapon
        && (MeleeWeapon.defenseCooldown > 0 || MeleeWeapon.attackSwordCooldown > 0 || MeleeWeapon.daggerCooldown > 0 || MeleeWeapon.clubCooldown > 0);
    /// <summary>Something small is blinking: the clock while time stands still, the journal's "!", or low health.</summary>
    static bool Blinking => Context.IsWorldReady && (NewQuest || !Game1.shouldTimePass() || Game1.player.health < 20);
    public static bool NewQuest { get { try { return Game1.player.hasNewQuestActivity() || Game1.player.hasPendingCompletedQuests; } catch (Exception) { return false; } } }

    /// <summary>The sound of coins comes from whichever clock box is really showing.</summary>
    public bool OwnsMoneySound;

    void DrawSidebar(SpriteBatch b)
    {
        int x = W - SideW + 8, w = SideW - 16;
        DrawClock(b, new Vector2(x, Gap));
        int y = Gap + 172 + 68 + 8;
        if (current is MapView map)
        {
            map.DrawZoom(b, new Rectangle(x, y, w, 72));
            y += 80;
        }
        // Without the toolbar the column is longer, and half of that goes to the bars.
        int bars = HasToolbar ? 216 : 216 + (bar.Height + 2) / 2;
        DrawBars(b, new Rectangle(x, y, w, bars));
        y += bars + 8;
        int bottom = panel.Bottom;

        // The trash can, and next to it the toolbar rows. Menus have their own places for your things.
        if (current.Heading == null)
        {
            DrawTrash(b, TrashArea);
            if (HasBackRows) DrawRows(b, new Rectangle(TrashArea.Right + 4, TrashArea.Y, x + w - TrashArea.Right - 4, TrashArea.Height));
            bottom = TrashArea.Y - 8;
        }
        // What you're holding, by name: the triggers move through it without looking down at icons.
        if (current.Heading == null && Game1.player.CurrentItem is Item item)
        {
            if (Free && item is StardewValley.Object { Edibility: > 0 } food && bottom - 76 >= y)
            {
                bool sure = eatSure > Game1.ticks;
                Button(b, new Rectangle(x, bottom - 76, w, 76), sure ? "Tap again" : $"Eat  +{food.staminaRecoveredOnConsumption()}", Eat, on: sure);
                bottom -= 84;
            }
            var lines = Ui.Lines(item.DisplayName, w - 52);
            int h = 28 + Math.Min(2, lines.Length) * Ui.Big.LineSpacing;
            // Short of room, on the map for example, the name gets one small line and leaves some for the buffs.
            int spare = BuffCount > 0 ? SmallBuff + 8 : 0;
            if (bottom - h < y + spare && bottom - 56 >= y)
            {
                var card = new Rectangle(x, bottom - 56, w, 56);
                Ui.Card(b, card);
                Ui.Centered(b, item.DisplayName, new Rectangle(x + 20, card.Y, w - 40, card.Height), null, Ui.Small);
                Hot(card, () => ShowInfo(item));
                bottom = card.Y - 8;
            }
            else if (bottom - h >= y)
            {
                var card = new Rectangle(x, bottom - h, w, h);
                Ui.Card(b, card);
                Ui.Wrap(b, item.DisplayName, x + 28, card.Y + 17, w - 52, 2);
                Hot(card, () => ShowInfo(item));
                bottom = card.Y - 8;
            }
        }
        if (near != null && bottom - 96 > y + (BuffCount > 0 ? 72 : 0))
        {
            var who = near;
            var card = new Rectangle(x, bottom - 92, w, 92);
            Ui.Card(b, card);
            Ui.Head(b, who, card.X + 22, card.Y + 14);
            Ui.Name(b, who.displayName, card.X + 98, card.Y + 32, w - 120);
            Game1.player.friendshipData.TryGetValue(who.Name, out var f);
            Ui.Cursor(b, Ui.HeartFull, card.X + 98, card.Y + 56, 3);
            Ui.Text(b, ((f?.Points ?? 0) / 250).ToString(), card.X + 126, card.Y + 52, Ui.Faint, Ui.Small);
            bool can = f != null && f.GiftsToday == 0 && (f.GiftsThisWeek < 2 || who.isBirthday() || f.IsMarried());
            Ui.Cursor(b, Ui.Gift, card.Right - 84, card.Y + 50, 2, Color.White * (can ? 1f : 0.35f));
            if (f?.TalkedToToday == true) Ui.Cursor(b, Ui.CheckOn, card.Right - 48, card.Y + 52, 3); else Ui.Cursor(b, Ui.CheckOff, card.Right - 48, card.Y + 52, 3);
            Hot(card, () => PageAs<PeoplePage>("People").Show(who));
            bottom = card.Y - 8;
        }
        DrawBuffs(b, x, y, w, bottom);
    }

    const int SmallBuff = 48;

    // ---------- trash can and toolbar rows ----------

    static bool HasBackRows => Game1.player.MaxItems > 12;

    /// <summary>At the foot of the side column. It depends on nothing that differs between pages, and the map's zoom
    /// buttons fit above it, so the can keeps its place and size.</summary>
    Rectangle TrashArea
    {
        get
        {
            int w = SideW - 16, h = 26 * TrashScale + 20;
            return new Rectangle(W - SideW + 8, panel.Bottom - h, HasBackRows ? 144 : w, h);
        }
    }
    int TrashScale => HasToolbar ? 4 : 5;

    void DrawTrash(SpriteBatch b, Rectangle r)
    {
        bool over = dragging && r.Contains(now);
        Ui.Shade(b, r);
        Ui.Card(b, r, over ? new Color(255, 190, 180) : dragging ? Ui.Lit : Color.White);
        // The game's own can for your upgrade; its lid swings open under what you're holding.
        int k = TrashScale, lvl = Game1.player.trashCanLevel * 18, cx = r.Center.X - 9 * k, cy = r.Center.Y - 13 * k;
        Ui.Cursor(b, new Rectangle(564 + lvl, 102, 18, 26), cx, cy, k);
        b.Draw(Game1.mouseCursors, new Vector2(cx + 15 * k, cy + 10 * k), new Rectangle(564 + lvl, 129, 18, 10), Color.White, over ? -0.8f : 0f, new Vector2(16, 10), k, SpriteEffects.None, 0f);
        Hot(r, () =>
        {
            // With the toolbar on the top screen, your things are on the Bag page.
            if (!HasToolbar && page != "Bag" && !Config.HiddenTabs.Contains("Bag")) Open("Bag");
            Say("Drag something here to throw it away");
        });
        DropZone(r, Trash);
    }

    /// <summary>Throws a bag slot away with the game's own trash: its sound, and the refund from a better can.</summary>
    void Trash(int from)
    {
        if (BagItem(from) is not Item item || !CanAct()) return;
        if (!item.canBeTrashed()) { Say($"You can't throw away {item.DisplayName}"); return; }
        bool hands = from == Game1.player.CurrentToolIndex;
        if (hands) item.actionWhenStopBeingHeld(Game1.player);
        Game1.player.Items[from] = null;
        Utility.trashItem(item);
        if (hands) RefreshHands();
    }

    /// <summary>Toolbar rows: the same swap the game does, one row back or on.</summary>
    void DrawRows(SpriteBatch b, Rectangle r)
    {
        Ui.Shade(b, r);
        Ui.Card(b, r, Free ? Color.White : Ui.Off);
        Ui.Cursor(b, Ui.ArrowUp, r.Center.X - 16, r.Y + 12, 3);
        Ui.Centered(b, "Row", new Rectangle(r.X + 12, r.Center.Y - 16, r.Width - 24, 32), null, Ui.Small);
        Ui.Cursor(b, Ui.ArrowDown, r.Center.X - 16, r.Bottom - 48, 3);
        Hot(new Rectangle(r.X, r.Y, r.Width, r.Height / 2), () => SwapRow(false));
        Hot(new Rectangle(r.X, r.Center.Y, r.Width, r.Height / 2), () => SwapRow(true));
    }

    // ---------- who's next to you ----------

    NPC near;
    int nearState;

    /// <summary>The villager you're standing by, so hearts and gifts are there when you talk to someone.</summary>
    void TickNear()
    {
        if (Game1.ticks % 12 != 0) return;
        near = null; nearState = 0;
        if (!Free || Game1.currentLocation == null) return;
        var at = Game1.player.Tile;
        float best = 3.6f;
        foreach (var n in Game1.currentLocation.characters)
            if (n != null && n.IsVillager && n.CanSocialize && !n.IsInvisible && Game1.player.friendshipData.ContainsKey(n.Name) && Vector2.Distance(n.Tile, at) is float d && d < best) { best = d; near = n; }
        if (near != null && Game1.player.friendshipData.TryGetValue(near.Name, out var f)) nearState = HashCode.Combine(f.Points / 250, f.GiftsToday, f.GiftsThisWeek, f.TalkedToToday);
    }

    // ---------- looking after the screen ----------

    long usedAt = Environment.TickCount64;
    int lastInput;

    /// <summary>How dark the picture is drawn: 0 as usual, 1 off.</summary>
    public float Dimmed { get; private set; }

    /// <summary>The picture moves by up to two pixels every two minutes, too little to notice.</summary>
    Point Nudge => !Config.ProtectScreen ? Point.Zero : (PretendStep ?? Environment.TickCount64 / 120000 % 4) switch { 0 => Point.Zero, 1 => new(2, 0), 2 => new(2, 2), _ => new(0, 2) };

    void Awake() { usedAt = Environment.TickCount64; if (Dimmed > 0f) { Dimmed = 0f; Redraw(); } }

    /// <summary>For tests: a fixed position instead of the one the time gives.</summary>
    public long? PretendStep;

    /// <summary>For tests: as if nobody had touched anything for this long.</summary>
    public void PretendIdle(int minutes) => usedAt = Environment.TickCount64 - minutes * 60000L;

    void TickIdle()
    {
        if (Game1.ticks % 10 != 0) return;
        int input = 0;
        try
        {
            var pad = Game1.input.GetGamePadState();
            var mouse = Game1.input.GetMouseState();
            // Sticks at rest wander a little, so only a real push counts.
            int Push(Vector2 v) => v.Length() < 0.25f ? 0 : 1 + (int)(v.X * 4) * 31 + (int)(v.Y * 4);
            input = HashCode.Combine(pad.Buttons.GetHashCode(), pad.DPad.GetHashCode(), pad.Triggers.Left > 0.2f, pad.Triggers.Right > 0.2f, Push(pad.ThumbSticks.Left), Push(pad.ThumbSticks.Right), mouse, Game1.input.GetKeyboardState().GetPressedKeyCount());
            if (Push(pad.ThumbSticks.Left) != 0) input = Game1.ticks;
        }
        catch (Exception) { input = Game1.ticks; }
        if (input != lastInput || !Config.ProtectScreen) { lastInput = input; Awake(); return; }
        long idle = Environment.TickCount64 - usedAt;
        Dimmed = idle > 600000 ? 1f : idle > 180000 ? 0.6f : 0f;
    }

    int eatSure;

    /// <summary>Eats what you're holding, after a second tap: the same steps and refusals as the game's own "Eat?" question.</summary>
    void Eat()
    {
        var p = Game1.player;
        if (!CanAct() || p.ActiveObject is not { Edibility: > 0 } food || p.canOnlyWalk || p.FarmerSprite.PauseForSingleAnimation) return;
        if (eatSure <= Game1.ticks) { eatSure = Game1.ticks + 150; Game1.playSound("smallSelect"); return; }
        eatSure = 0;
        if (p.hasBuff("25") && !food.HasContextTag("ginger_item")) { Say(Game1.content.LoadString("Strings\\StringsFromCSFiles:Nauseous_CantEat")); return; }
        if (p.team.SpecialOrderRuleActive("SC_NO_FOOD") && p.currentLocation is StardewValley.Locations.MineShaft { mineLevel: > 120 }) { Say(Game1.content.LoadString("Strings\\StringsFromCSFiles:Object.cs.13053")); return; }
        p.faceDirection(2);
        p.itemToEat = food;
        p.mostRecentlyGrabbedItem = food;
        p.eatHeldObject();
    }

    /// <summary>The game's clock box, drawn from the same sprites at the same size.</summary>
    void DrawClock(SpriteBatch b, Vector2 at)
    {
        var box = Game1.dayTimeMoneyBox;
        var c = Game1.mouseCursors;
        var font = LocalizedContentManager.CurrentLanguageCode == LocalizedContentManager.LanguageCode.ko ? Ui.Small : Ui.Big;
        b.Draw(c, at, new Rectangle(333, 431, 71, 43), Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0f);

        string date = Game1.shortDayDisplayNameFromDayOfSeason(Game1.dayOfMonth) + ". " + Game1.dayOfMonth;
        var size = Ui.Size(date, font);
        Ui.Text(b, date, at.X + 333 * 0.5625f - size.X / 2, at.Y + 431 * 0.1f - size.Y / 2, null, font);
        b.Draw(c, at + new Vector2(212, 68), new Rectangle(406, 441 + Game1.seasonIndex * 8, 12, 8), Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0f);
        Ui.Weather(b, Game1.weatherIcon, at.X + 116, at.Y + 68);

        string time = Game1.getTimeOfDayString(Game1.timeOfDay);
        size = Ui.Size(time, font);
        var shake = box?.timeShakeTimer > 0 ? new Vector2(Game1.random.Next(-2, 3), Game1.random.Next(-2, 3)) : Vector2.Zero;
        bool lit = Game1.shouldTimePass() || Game1.fadeToBlack || Game1.currentGameTime.TotalGameTime.TotalMilliseconds % 2000.0 > 1000.0;
        Ui.Text(b, time, at.X + 333 * 0.55f - size.X / 2 + shake.X, at.Y + 431 * 0.31f - size.Y / 2 + shake.Y,
            Game1.timeOfDay >= 2400 ? Color.Red : Ui.Ink * (lit ? 1f : 0.5f), font);

        // The hand sweeps from six in the morning to two at night.
        float minutes = (int)(Game1.timeOfDay - Game1.timeOfDay % 100 + Game1.timeOfDay % 100 / 10 * 16.66f);
        double turn = Math.PI + Math.Min(Math.PI, (minutes + Game1.gameTimeInterval / (float)Game1.realMilliSecondsPerGameTenMinutes * 16.6f - 600f) / 2000f * Math.PI);
        b.Draw(c, at + new Vector2(88, 88), new Rectangle(324, 477, 7, 19), Color.White, (float)turn, new Vector2(3, 17), 4f, SpriteEffects.None, 0f);

        shake = box?.moneyShakeTimer > 0 ? new Vector2(Game1.random.Next(-3, 4), Game1.random.Next(-3, 4)) : Vector2.Zero;
        b.Draw(c, at + new Vector2(28, 172) + shake, new Rectangle(340, 472, 65, 17), Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0f);
        dial ??= new MoneyDial(8);
        dial.onPlaySound = way => { if (OwnsMoneySound && way > 0) Game1.playSound("moneyDial"); };
        // The dial counts one step per drawing. This screen draws less often than the game, so it catches up first.
        int money = Game1.player.Money, missed = Math.Max(0, Game1.ticks - dialTick - 1);
        if (money != dial.previousTargetValue) { dialStep = (money - dial.currentValue) / 100 + Math.Sign(money - dial.currentValue); missed = 0; }
        if (missed > 0 && dial.currentValue != money)
        {
            long next = dial.currentValue + (long)dialStep * missed;
            dial.currentValue = (int)(dialStep >= 0 ? Math.Min(next, money) : Math.Max(next, money));
        }
        dialTick = Game1.ticks;
        dial.draw(b, at + new Vector2(68, 196) + shake, money);
    }

    int dialTick, dialStep;

    /// <summary>While the top clock box isn't drawn, nothing else counts its shakes down.</summary>
    public void RunHiddenClock(int milliseconds)
    {
        if (Game1.dayTimeMoneyBox is not DayTimeMoneyBox box) return;
        if (box.timeShakeTimer > 0) { box.timeShakeTimer -= milliseconds; Redraw(); }
        if (box.moneyShakeTimer > 0) { box.moneyShakeTimer -= milliseconds; Redraw(); }
    }

    void DrawBars(SpriteBatch b, Rectangle r)
    {
        var p = Game1.player;
        Ui.Shade(b, r);
        Ui.Card(b, r);
        DrawBar(b, r.X + 24, r.Y + 20, r.Height - 40, 256, p.Stamina, p.MaxStamina, Game1.staminaShakeTimer > 0, Color.White);
        var pulse = p.health < 20 ? Color.Pink * ((float)Math.Sin(Game1.currentGameTime.TotalGameTime.TotalMilliseconds / Math.Max(1, p.health) / 50f) / 4f + 0.9f) : Color.White;
        DrawBar(b, r.X + 78, r.Y + 20, r.Height - 40, 268, p.health, p.maxHealth, Game1.hitShakeTimer > 0, pulse);
        int x = r.X + 138, w = r.Right - 14 - x, half = r.Y + r.Height / 2;
        Ui.Text(b, p.exhausted.Value ? "Exhausted" : "Energy", x, r.Y + 20, p.exhausted.Value ? Ui.Bad : Ui.Faint, Ui.Small);
        Ui.Text(b, Ui.Fit($"{(int)Math.Ceiling(Math.Max(0, p.Stamina))}", w), x, r.Y + 46, p.Stamina < p.MaxStamina * 0.15f ? Ui.Bad : Ui.Ink);
        Ui.Text(b, $"/{p.MaxStamina}", x + Ui.Size($"{(int)Math.Ceiling(Math.Max(0, p.Stamina))}").X + 4, r.Y + 60, Ui.Faint, Ui.Small);
        Ui.Text(b, "Health", x, half + 4, Ui.Faint, Ui.Small);
        Ui.Text(b, Ui.Fit($"{Math.Max(0, p.health)}", w), x, half + 30, p.health < p.maxHealth * 0.25f ? Ui.Bad : Ui.Ink);
        Ui.Text(b, $"/{p.maxHealth}", x + Ui.Size($"{Math.Max(0, p.health)}").X + 4, half + 44, Ui.Faint, Ui.Small);
    }

    /// <summary>One of the game's upright bars: cap with its letter, tube, foot, and the coloured fill.</summary>
    static void DrawBar(SpriteBatch b, int x, int y, int h, int srcX, float value, float max, bool shake, Color tint)
    {
        if (shake) { x += Game1.random.Next(-3, 4); y += Game1.random.Next(-3, 4); }
        var c = Game1.mouseCursors;
        b.Draw(c, new Rectangle(x, y + 64, 48, h - 128), new Rectangle(srcX, 424, 12, 16), tint);
        b.Draw(c, new Vector2(x, y), new Rectangle(srcX, 408, 12, 16), tint, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0f);
        b.Draw(c, new Vector2(x, y + h - 64), new Rectangle(srcX, 448, 12, 16), tint, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0f);
        float part = max > 0 ? Math.Clamp(value / max, 0f, 1f) : 0f;
        int room = h - 48 - 8, fill = (int)(room * part);
        if (fill <= 0) return;
        var color = Theme.Tone(Utility.getRedToGreenLerpColor(part));
        var r = new Rectangle(x + 12, y + 48 + room - fill, 24, fill);
        Ui.Fill(b, r, color);
        Ui.Fill(b, new Rectangle(r.X, r.Y, r.Width, Math.Min(4, r.Height)), new Color(Math.Max(0, color.R - 50), Math.Max(0, color.G - 50), color.B));
    }

    // ---------- buffs ----------

    static readonly FieldInfo buffIcons = typeof(BuffsDisplay).GetField("buffs", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>The icons the game made for the top screen, so buffs added by other mods look right too.</summary>
    static IDictionary<ClickableTextureComponent, Buff> Buffs => Game1.buffsDisplay == null ? null : buffIcons?.GetValue(Game1.buffsDisplay) as IDictionary<ClickableTextureComponent, Buff>;
    static int BuffCount => Buffs?.Count ?? 0;

    void DrawBuffs(SpriteBatch b, int x, int y, int w, int bottom)
    {
        if (Buffs is not { Count: > 0 } buffs) return;
        // Four across at the game's size, or six smaller ones where those don't all fit.
        int i = 0, size = 64, cols = 4;
        if ((bottom - y + 8) / 72 * 4 < buffs.Count) { size = SmallBuff; cols = 6; }
        int across = size == 64 ? 71 : 47, down = size == 64 ? 72 : 52, rows = (bottom - y + down - size) / down;
        foreach (var (icon, buff) in buffs)
        {
            if (icon.texture == null || i >= rows * cols) continue;
            var r = new Rectangle(x + i % cols * across, y + i / cols * down, size, size);
            b.Draw(icon.texture, r, icon.sourceRect, Color.White);
            Hot(r, () => SayBuff(icon, buff));
            i++;
        }
    }

    void SayBuff(ClickableTextureComponent icon, Buff buff)
    {
        string text = (icon.hoverText ?? buff.displayName ?? "").Replace("[line]", " ").Replace('\r', ' ').Replace('\n', ' ');
        try { if (buff.millisecondsDuration != -2) text += " " + buff.getTimeLeft(); } catch (Exception) { }
        Say(System.Text.RegularExpressions.Regex.Replace(text, " +", " ").Trim());
    }

    // ---------- tabs ----------

    void DrawTabs(SpriteBatch b)
    {
        var tabs = Tabs;
        int arrows = 56, room = panel.Width - arrows * 2 - 8, step = Math.Min(88, room / Math.Max(1, tabs.Count));
        float scale = step >= 80 ? 5f : 4f;
        int size = (int)(16 * scale), x = panel.X + arrows + 4 + (room - step * tabs.Count) / 2, baseY = panel.Y + 4 - size;
        Ui.Cursor(b, Ui.ArrowLeft, panel.X + 4, Gap + 20);
        Hot(new Rectangle(0, 0, arrows + 12, TabH), () => Turn(-1), glow: false);
        Ui.Cursor(b, Ui.ArrowRight, panel.Right - 52, Gap + 20);
        Hot(new Rectangle(panel.Right - arrows, 0, arrows + 12, TabH), () => Turn(1), glow: false);
        for (int i = 0; i < tabs.Count; i++)
        {
            string name = tabs[i];
            int tx = x + i * step + (step - size) / 2, ty = baseY + (name == page ? 8 : 0);
            DrawTab(b, name, tx, ty, scale);
            Hot(new Rectangle(x + i * step, 0, step, panel.Y + 8), () => Open(name), glow: false);
        }
        // Cover the seam under the open tab, the way the game's menu does.
    }

    static readonly Rectangle BlankTab = new(16, 368, 16, 16);
    Item hoe;

    /// <summary>The game menu's own tabs, and its blank one with a small icon for pages the game doesn't have.</summary>
    public void DrawTab(SpriteBatch b, string name, int x, int y, float scale)
    {
        int k = name switch { "Bag" => 0, "People" => 2, "Map" => 3, "Craft" => 4, "Almanac" => 5, "Settings" => 6, _ => -1 };
        if (k >= 0) { Ui.Cursor(b, new Rectangle(k * 16, 368, 16, 16), x, y, scale); return; }
        if (name == "Farm") { Ui.Icon(b, Game1.mouseCursors_1_6, new Rectangle(257, 246, 16, 16), x, y, scale); return; }
        Ui.Cursor(b, BlankTab, x, y, scale);
        float px = scale;
        switch (name)
        {
            case "Home":
                Ui.Weather(b, Context.IsWorldReady ? Game1.weatherIcon : 2, x + 2 * px, y + 5 * px, px);
                break;
            case "Journal":
                bool blink = NewQuest && Game1.currentGameTime.TotalGameTime.TotalMilliseconds % 1000 < 500;
                Ui.Cursor(b, new Rectangle(383, 493, 11, 14), x + 3 * px, y + 3 * px, px * 0.8f);
                if (blink) Ui.Cursor(b, new Rectangle(395, 497, 3, 8), x + 11 * px, y + 2 * px, px);
                break;
            case "Skills":
                try { if (Context.IsWorldReady) Game1.player.FarmerRenderer.drawMiniPortrat(b, new Vector2(x + 2 * px, y + 3 * px), 0.00011f, px * 0.75f, 2, Game1.player); }
                catch (Exception) { Ui.Cursor(b, new Rectangle(10, 428, 10, 10), x + 3 * px, y + 4 * px, px); }
                break;
            case "Aim":
                Ui.Item(b, hoe ??= ItemRegistry.Create("(T)Hoe"), x + 2.5f * px, y + 3.5f * px, (int)(11 * px));
                break;
        }
    }

    void DrawHeading(SpriteBatch b, string text)
    {
        int w = Math.Min(panel.Width - 40, SpriteText.getWidthOfString(text) + 40);
        SpriteText.drawStringWithScrollCenteredAt(b, text, panel.Center.X, Gap + 4, w);
    }

    // ---------- toolbar ----------

    /// <summary>The game's toolbar: the highlight simply moves when you switch. Not drawn while it's on the top screen.</summary>
    void DrawToolbar(SpriteBatch b)
    {
        if (!HasToolbar) return;
        float k = barScale;
        var items = Game1.player.Items;
        int marked = current.MarkedSlot;
        int bx = (int)(bar.X / k), by = (int)(bar.Y / k);
        Ui.Shade(b, new Rectangle(bar.X, bar.Y, bar.Width, bar.Height - 8));
        Scaled(b, k, () =>
        {
            IClickableMenu.drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), bx, by, 800, 96, Color.White, 1f, false);
            for (int i = 0; i < 12; i++)
                b.Draw(Game1.menuTexture, new Vector2(bx + 16 + i * 64, by + 16), Game1.getSourceRectForStandardTileSheet(Game1.menuTexture, marked == i ? 56 : 10), Color.White);
            for (int i = 0; i < 12; i++)
            {
                var r = new Rectangle(bx + 16 + i * 64, by + 16, 64, 64);
                if (i < items.Count && items[i] is Item item) DrawStack(b, item, r, marked == i ? 0.9f : 0.8f, dragging && dragSlot == i ? 0.3f : current.SlotAlpha(item));
                AddSlot(i, r);
            }
        });
    }

    /// <summary>An item with its count, stars and gauges, exactly as the game draws it in a 64-pixel slot.</summary>
    public static void DrawStack(SpriteBatch b, Item item, Rectangle slot, float scale, float alpha)
    {
        try { item.drawInMenu(b, new Vector2(slot.X, slot.Y), scale, alpha, 0.88f, StackDrawType.Draw, Color.White, true); }
        catch (Exception) { Ui.Fill(b, new Rectangle(slot.X + 16, slot.Y + 16, 32, 32), Ui.Faint * 0.4f); }
    }

    void AddSlot(int i, Rectangle r)
    {
        AddHit(new Hit { Slot = i, Glow = false, Tap = () => current.TapSlot(i), Hold = BagItem(i) != null ? () => current.HoldSlot(i) : null }, r);
        // Always there, as a quick drag can be over before the next picture. Rows scrolled out of sight don't count.
        var area = new Rectangle((int)(r.X * layerScale), (int)(r.Y * layerScale), (int)(r.Width * layerScale), (int)(r.Height * layerScale));
        if (clip is Rectangle c) area = Rectangle.Intersect(area, c);
        if (area.Width > 0 && area.Height > 0) drops.Add((area, from => MoveItem(from, i)));
    }

    /// <summary>A grid of bag slots from one index on, 12 across, filling the width it's given. Returns its height.</summary>
    public int BagGrid(SpriteBatch b, int x, int y, int size, int first, int count)
    {
        float k = size / 64f;
        var items = Game1.player.Items;
        int marked = current.MarkedSlot;
        Scaled(b, k, () =>
        {
            int ox = (int)(x / k), oy = (int)(y / k);
            for (int n = 0; n < count; n++)
            {
                int i = first + n;
                var r = new Rectangle(ox + n % 12 * 64, oy + n / 12 * 64, 64, 64);
                bool mine = i < Game1.player.MaxItems;
                b.Draw(Game1.menuTexture, r, Game1.getSourceRectForStandardTileSheet(Game1.menuTexture, mine ? marked == i ? 56 : 10 : 57), Color.White);
            }
            // Items after all the slots, or a slot would cover the count of the one before it.
            for (int n = 0; n < count && first + n < Game1.player.MaxItems; n++)
            {
                int i = first + n;
                var r = new Rectangle(ox + n % 12 * 64, oy + n / 12 * 64, 64, 64);
                if (i < items.Count && items[i] is Item item) DrawStack(b, item, r, 0.85f, dragging && dragSlot == i ? 0.3f : current.SlotAlpha(item));
                AddSlot(i, r);
            }
        });
        return (count + 11) / 12 * size;
    }

    public Item BagItem(int i) => Context.IsWorldReady && i >= 0 && i < Game1.player.Items.Count ? Game1.player.Items[i] : null;

    /// <summary>The same as tapping the game's own toolbar.</summary>
    public void SelectSlot(int i)
    {
        var p = Game1.player;
        if (i > 11 || Game1.activeClickableMenu != null || p.UsingTool || Game1.IsChatting || Game1.farmEvent != null || (Game1.eventUp && !Festival)) return;
        if (p.netItemStowed.Value) { p.netItemStowed.Set(false); p.UpdateItemStow(); }
        p.CurrentToolIndex = i;
        if (p.ActiveObject != null) { p.showCarrying(); Game1.playSound("pickUpItem"); }
        else { p.showNotCarrying(); Game1.playSound("stoneStep"); }
    }

    public void SwapRow(bool next)
    {
        if (!CanAct()) return;
        Bumpers.Allowed(() => Game1.player.shiftToolbar(next));
    }

    /// <summary>Drag and drop in the bag: stack onto the same kind, otherwise trade places.</summary>
    void MoveItem(int from, int to)
    {
        var items = Game1.player.Items;
        if (from == to || BagItem(from) is not Item moving || to >= Game1.player.MaxItems || !current.CanArrange()) return;
        while (items.Count <= to) items.Add(null);
        bool hands = from == Game1.player.CurrentToolIndex || to == Game1.player.CurrentToolIndex;
        if (hands) Game1.player.CurrentItem?.actionWhenStopBeingHeld(Game1.player);
        if (items[to] is Item there && there.canStackWith(moving))
        {
            int left = there.addToStack(moving);
            if (left > 0) moving.Stack = left; else items[from] = null;
        }
        else { items[from] = items[to]; items[to] = moving; }
        if (hands) RefreshHands();
        Game1.playSound("stoneStep");
    }

    /// <summary>The held slot changed under the farmer: let the game pick the right pose and glow.</summary>
    public static void RefreshHands()
    {
        var p = Game1.player;
        p.CurrentItem?.actionWhenBeingHeld(p);
        if (p.ActiveObject != null) p.showCarrying(); else p.showNotCarrying();
    }
}
