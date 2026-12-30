using System;
using Microsoft.Xna.Framework;
using StardewValley;

namespace ValleyDuo;

public sealed partial class Shell
{
    const int Slop = 18, HoldTicks = 28;

    Point downAt, now;
    int downTick, lastMoveTick;
    bool down, held, viewHasFinger;
    int? pressed;
    Hit pressedHit;
    Scroll touching, scrolling, gliding;
    bool dragging, swiping, waking;
    int dragSlot = -1;
    Item dragItem;

    public bool Dragging => dragging;
    public Point DragAt => now;
    public int DragSlot => dragging ? dragSlot : -1;

    void ForgetTouch()
    {
        down = held = viewHasFinger = dragging = swiping = false;
        pressed = null; pressedHit = null; touching = scrolling = gliding = null; dragSlot = -1; dragItem = null;
    }

    public void Touch(TouchPoint t)
    {
        if (current == null || W == 0) return;
        bool wasDark = Dimmed >= 1f;
        Awake();
        // The touch that wakes a dark screen does nothing else.
        if (wasDark && t.Kind == TouchKind.Down) waking = true;
        if (waking) { if (t.Kind is TouchKind.Up or TouchKind.Cancel) waking = false; Redraw(); return; }
        // Nothing can be aimed at in the dark, and taps made while the game was saving arrive all at once afterwards.
        if (veil > 0.4f) { ForgetTouch(); return; }
        // The same goes for a new touch from while the game was stuck: what it was aimed at may have changed. Without its
        // start, the rest of that touch does nothing.
        if (t.Late && t.Kind == TouchKind.Down) { ForgetTouch(); return; }
        int x = (int)(t.X * W), y = (int)(t.Y * H);
        try { Touch(t.Kind, x, y); }
        catch (Exception ex) { ForgetTouch(); Failed(current, ex); }
        Redraw();
    }

    /// <summary>The finger went sideways soon after landing, on a page that would otherwise follow it: that's a swipe.
    /// After a short rest the finger belongs to the page for good.</summary>
    bool SwipesAway(int x, int y)
    {
        int dx = Math.Abs(x - downAt.X), dy = Math.Abs(y - downAt.Y);
        return viewHasFinger && Config.SwipePages && current.SharesSwipes && Game1.ticks - downTick < HoldTicks && dx + dy > Slop && dx > dy;
    }

    void Touch(TouchKind kind, int x, int y)
    {
        var last = now;
        now = new Point(x, y);
        bool covered = infoItem != null || numpadMax > 0;
        if ((kind is TouchKind.Move or TouchKind.Up) && SwipesAway(x, y))
        {
            current.Touch(TouchKind.Cancel, x, y);
            viewHasFinger = false;
            down = swiping = true;
        }
        switch (kind)
        {
            case TouchKind.Down:
                ForgetTouch();
                downAt = now; downTick = lastMoveTick = Game1.ticks;
                if (!covered && current.Touch(kind, x, y)) { viewHasFinger = true; return; }
                down = true;
                for (int i = hits.Count - 1; i >= 0; i--)
                    if (hits[i].Area.Contains(x, y)) { pressed = i; pressedHit = hits[i]; break; }
                foreach (var (s, view) in scrolls) if (view.Contains(x, y)) touching = s;
                break;

            case TouchKind.Move:
                if (viewHasFinger) { current.Touch(kind, x, y); return; }
                if (!down) return;
                int dx = x - downAt.X, dy = y - downAt.Y;
                if (!dragging && scrolling == null && !held && Math.Abs(dx) + Math.Abs(dy) > Slop)
                {
                    int slot = pressedHit?.Slot ?? -1;
                    // Sideways or out of a list picks the item up; up and down in a list scrolls it.
                    if (slot >= 0 && current.CanDrag && BagItem(slot) != null && (touching == null || touching.Max == 0 || Math.Abs(dx) > Math.Abs(dy)))
                    {
                        dragging = true; dragSlot = slot; dragItem = BagItem(slot);
                    }
                    else if (touching != null && touching.Max > 0 && Math.Abs(dy) * 2 > Math.Abs(dx)) scrolling = touching;
                    else if (Config.SwipePages && slot < 0 && !covered && !Typing && !current.Full && current.Heading == null && panel.Contains(downAt) && Math.Abs(dx) > Math.Abs(dy) * 2) swiping = true;
                    pressed = null;
                    if (dragging || scrolling != null || Math.Abs(dx) + Math.Abs(dy) > Slop * 2) pressedHit = null;
                }
                if (scrolling != null)
                {
                    scrolling.Y -= y - last.Y;
                    int ticks = Math.Max(1, Game1.ticks - lastMoveTick);
                    scrolling.Speed = MathHelper.Lerp(scrolling.Speed, (last.Y - y) / (float)ticks, 0.5f);
                    scrolling.Clamp();
                }
                lastMoveTick = Game1.ticks;
                break;

            case TouchKind.Up:
                FollowDragged();
                if (viewHasFinger) { viewHasFinger = false; current.Touch(kind, x, y); return; }
                if (!down) return;
                var hit = pressedHit;
                var moved = scrolling;
                bool wasHeld = held, wasDragging = dragging, wasSwiping = swiping;
                int across = x - downAt.X, along = y - downAt.Y;
                int from = dragSlot;
                // A tap that slid a little within its toolbar slot is still a tap.
                bool slipped = wasDragging && current.Heading == null && from is >= 0 and < 12 && Game1.ticks - downTick < HoldTicks
                    && hits.Exists(h => h.Slot == from && h.Area.Contains(downAt) && h.Area.Contains(x, y));
                ForgetTouch();
                if (slipped) current.TapSlot(from);
                else if (wasDragging)
                {
                    for (int i = drops.Count - 1; i >= 0; i--)
                        if (drops[i].area.Contains(x, y)) { drops[i].drop(from); break; }
                }
                else if (wasSwiping) { if (Math.Abs(across) > 150 && Math.Abs(across) > Math.Abs(along) * 2) Turn(across < 0 ? 1 : -1); }
                else if (moved != null) { if (Math.Abs(moved.Speed) > 2f && Game1.ticks - lastMoveTick < 6) gliding = moved; }
                else if (!wasHeld && hit?.Tap != null)
                {
                    // A little slack, so a thumb that rolls off the edge still counts.
                    var area = hit.Area;
                    area.Inflate(16, 16);
                    if (area.Contains(x, y)) hit.Tap();
                }
                break;

            case TouchKind.Cancel:
                if (viewHasFinger) current.Touch(kind, x, y);
                ForgetTouch();
                break;
        }
    }

    /// <summary>The bag can change under a drag, for example when a shoulder button swaps rows. Stays with the item that
    /// was picked up, and lets go when that has left the bag.</summary>
    void FollowDragged()
    {
        if (!dragging || ReferenceEquals(BagItem(dragSlot), dragItem)) return;
        dragSlot = -1;
        for (int i = 0; i < Game1.player.Items.Count && dragSlot < 0; i++)
            if (ReferenceEquals(Game1.player.Items[i], dragItem)) dragSlot = i;
        if (dragSlot < 0) ForgetTouch();
        Redraw();
    }

    void TickTouch()
    {
        FollowDragged();
        if (down && !held && !dragging && scrolling == null && pressedHit?.Hold is Action hold && Game1.ticks - downTick >= HoldTicks)
        {
            held = true; pressed = null;
            try { hold(); } catch (Exception ex) { Failed(current, ex); }
            Redraw();
        }
        if (gliding != null)
        {
            gliding.Y += gliding.Speed;
            gliding.Speed *= 0.93f;
            gliding.Clamp();
            if (Math.Abs(gliding.Speed) < 0.5f) gliding = null;
            Redraw();
        }
    }
}
