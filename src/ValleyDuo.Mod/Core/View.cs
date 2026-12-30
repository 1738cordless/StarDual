using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyDuo;

/// <summary>One thing the second screen can show: a page, or the touch version of a menu open on the top screen.</summary>
public abstract class View
{
    public Shell S;

    /// <summary>Covers the whole screen, without the clock and toolbar.</summary>
    public virtual bool Full => false;
    /// <summary>Shown above the panel instead of the tabs, for menus.</summary>
    public virtual string Heading => null;
    /// <summary>Ticks between redraws while something moves; 0 = only when something changes.</summary>
    public virtual int Interval => 0;

    /// <summary>Follows a finger right now, so it may take more of the game's time than usual to keep up.</summary>
    public virtual bool Lively => false;

    public abstract void Draw(SpriteBatch b, Rectangle r);

    /// <summary>Adds what this view shows to the fingerprint that decides whether to redraw.</summary>
    public virtual void Key(ref HashCode h) { }

    // The toolbar row, when it is down here, is part of every view: what its slots do depends on what's open.
    public virtual void TapSlot(int i) => S.SelectSlot(i);
    public virtual void HoldSlot(int i) { if (S.BagItem(i) is Item item) S.ShowInfo(item); }
    public virtual float SlotAlpha(Item item) => 1f;
    /// <summary>The bag slot shown as picked, or -1.</summary>
    public virtual int MarkedSlot => Game1.player.CurrentToolIndex;
    /// <summary>Bag slots can be dragged, on every page. Menus decide for themselves.</summary>
    public virtual bool CanDrag => !Full && Heading == null;
    /// <summary>Whether bag slots may trade places right now.</summary>
    public virtual bool CanArrange() => S.CanAct();

    /// <summary>Sees touches first; true = it keeps this finger.</summary>
    public virtual bool Touch(TouchKind kind, int x, int y) => false;
    /// <summary>A quick sideways swipe still turns the page, even though this view keeps the finger otherwise.</summary>
    public virtual bool SharesSwipes => false;

    /// <summary>Called every tick while showing.</summary>
    public virtual void Tick() { }
    /// <summary>Called when this view comes up or goes away.</summary>
    public virtual void Opened() { }
}

/// <summary>A list that is taller than its window. Drag to move it; it glides on when you flick.</summary>
public sealed class Scroll
{
    public float Y, Speed;
    public int Max;
    public Rectangle View;

    public void Clamp()
    {
        if (Y < 0) { Y = 0; Speed = 0; }
        if (Y > Max) { Y = Max; Speed = 0; }
    }
}
