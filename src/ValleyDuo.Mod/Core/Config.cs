using System.Collections.Generic;

namespace ValleyDuo;

/// <summary>Saved to config.json. Everything here can be changed from the Settings page on the second screen.</summary>
public class ModConfig
{
    public List<string> TabOrder { get; set; } = new();
    public List<string> HiddenTabs { get; set; } = new();
    public string LastTab { get; set; } = "Home";

    /// <summary>What a tap on the bumpers does while you're playing (never while a menu is open on the top screen):
    /// "Pages" turns the page (hold to swap the toolbar row), "PagesOnly" turns the page the instant you press,
    /// "ToolbarRows" leaves the bumpers exactly as the game has them.</summary>
    public string Bumpers { get; set; } = "Pages";

    /// <summary>"Auto" follows your interface mod, or turns earthy to match Earthy Recolour; "Game" uses the menu art as
    /// it is; "Earthy" always gives the second screen earthy colours.</summary>
    public string Colours { get; set; } = "Auto";

    /// <summary>Dims the second screen after three minutes without a touch or button, turns it dark after ten, and moves
    /// the picture by a hair every two minutes, so nothing burns into an OLED screen.</summary>
    public bool ProtectScreen { get; set; } = true;

    /// <summary>Swiping sideways over a page turns it.</summary>
    public bool SwipePages { get; set; } = true;

    // What moves off the top screen. Anything switched off here stays where the game (or another mod) draws it.
    public bool MoveToolbar { get; set; } = true;
    public bool MoveClock { get; set; } = true;
    public bool MoveBars { get; set; } = true;
    public bool MoveBuffs { get; set; } = true;
    /// <summary>Also hide toolbars added by SoManyToolbars that only show your bag. Its action buttons always stay.</summary>
    public bool MoveModToolbars { get; set; } = true;

    /// <summary>Slides out and hides the title buttons on top, since they are on the second screen.</summary>
    public bool TitleOnSecondScreen { get; set; } = true;

    /// <summary>Set to true if text on the second screen looks fine but the game stutters: draws at half resolution.</summary>
    public bool HalfResolution { get; set; } = false;

    /// <summary>Open the second screen even if another dual-screen mod is installed. Off: this mod stands aside.</summary>
    public bool IgnoreOtherDualScreenMods { get; set; } = false;

    /// <summary>Writes timing numbers to the SMAPI log every ten seconds.</summary>
    public bool Diagnostics { get; set; } = false;
}
