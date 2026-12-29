using System;
using Microsoft.Xna.Framework.Input;
using StardewValley;

namespace ValleyDuo;

/// <summary>The bumpers turn pages while you're playing. They are read the same way the game reads them, so remapped
/// buttons (Let Me Remap) work, and nothing is hidden from other mods: only the game's own toolbar swap is held back.</summary>
public sealed class Bumpers
{
    /// <summary>How long a bumper is held before it swaps the toolbar row instead of turning the page.</summary>
    const int HoldTicks = 22;

    readonly Shell shell;
    readonly ModConfig config;
    bool leftWas, rightWas, armed, used;
    int since;

    public Bumpers(Shell shell, ModConfig config) { this.shell = shell; this.config = config; }

    bool TurnsPages => config.Bumpers is "Pages" or "PagesOnly";
    /// <summary>Bumpers belong to the game while anything but free play is on the top screen.</summary>
    bool Mine => TurnsPages && shell.Free && !Game1.freezeControls && !Game1.panMode && !Game1.IsChatting;

    static int allowed;
    /// <summary>Runs a toolbar swap that really should happen.</summary>
    public static void Allowed(Action swap)
    {
        allowed++;
        try { swap(); } finally { allowed--; }
    }

    /// <summary>True if this toolbar swap comes from a bumper that turns pages, so the game should skip it.</summary>
    public bool Blocks(bool right)
    {
        if (allowed > 0 || !Mine) return false;
        var button = right ? Buttons.RightShoulder : Buttons.LeftShoulder;
        return Game1.input.GetGamePadState().IsButtonDown(button) && !Game1.oldPadState.IsButtonDown(button);
    }

    public void Tick()
    {
        var pad = Game1.input.GetGamePadState();
        bool left = pad.IsButtonDown(Buttons.LeftShoulder), right = pad.IsButtonDown(Buttons.RightShoulder);
        if (!Mine) { leftWas = left; rightWas = right; armed = false; return; }
        if (left != right && (left && !leftWas || right && !rightWas))
        {
            if (config.Bumpers == "PagesOnly") shell.Turn(right ? 1 : -1);
            else { armed = true; used = false; since = Game1.ticks; }
        }
        if (armed && left != right && !used && Game1.ticks - since >= HoldTicks && Game1.player.MaxItems > 12)
        {
            used = true;
            shell.SwapRow(right);
        }
        if (armed && !left && !right)
        {
            if (!used && leftWas != rightWas) shell.Turn(rightWas ? 1 : -1);
            armed = false;
        }
        leftWas = left; rightWas = right;
    }
}
