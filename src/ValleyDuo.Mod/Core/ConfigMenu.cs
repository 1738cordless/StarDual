using System;
using StardewModdingAPI;

namespace ValleyDuo;

/// <summary>The part of Generic Mod Config Menu's API used here (https://www.nexusmods.com/stardewvalley/mods/5098).</summary>
public interface IGenericModConfigMenuApi
{
    void Register(IManifest mod, Action reset, Action save, bool titleScreenOnly = false);
    void AddBoolOption(IManifest mod, Func<bool> getValue, Action<bool> setValue, Func<string> name, Func<string> tooltip = null, string fieldId = null);
    void AddTextOption(IManifest mod, Func<string> getValue, Action<string> setValue, Func<string> name, Func<string> tooltip = null, string[] allowedValues = null, Func<string, string> formatAllowedValue = null, string fieldId = null);
}

static class ConfigMenu
{
    public static void Register(IModHelper helper, IManifest mod, ModConfig c, Shell shell)
    {
        try
        {
            if (helper.ModRegistry.GetApi<IGenericModConfigMenuApi>("spacechase0.GenericModConfigMenu") is not { } menu) return;
            menu.Register(mod, () =>
            {
                var d = new ModConfig();
                (c.Colours, c.ProtectScreen, c.SwipePages) = (d.Colours, d.ProtectScreen, d.SwipePages);
                (c.Bumpers, c.MoveToolbar, c.MoveClock, c.MoveBars, c.MoveBuffs, c.MoveModToolbars, c.HalfResolution) = (d.Bumpers, d.MoveToolbar, d.MoveClock, d.MoveBars, d.MoveBuffs, d.MoveModToolbars, d.HalfResolution);
            }, () => { helper.WriteConfig(c); shell.Redraw(); });
            menu.AddTextOption(mod, () => c.Bumpers, v => c.Bumpers = v, () => "Bumpers", () => "What LB and RB do while you're playing.",
                SettingsPage.BumperModes, SettingsPage.BumperName);
            menu.AddTextOption(mod, () => c.Colours, v => c.Colours = v, () => "Second screen colours", () => "Automatic follows your interface mod, or matches Earthy Recolour.",
                Theme.Modes, Theme.ModeName);
            menu.AddBoolOption(mod, () => c.ProtectScreen, v => c.ProtectScreen = v, () => "Protect the second screen", () => "Dims it when you're away and moves the picture by a hair now and then.");
            menu.AddBoolOption(mod, () => c.SwipePages, v => c.SwipePages = v, () => "Swipe to turn the page");
            menu.AddBoolOption(mod, () => c.MoveToolbar, v => c.MoveToolbar = v, () => "Hide the toolbar on top");
            menu.AddBoolOption(mod, () => c.MoveClock, v => c.MoveClock = v, () => "Hide the clock and gold on top");
            menu.AddBoolOption(mod, () => c.MoveBars, v => c.MoveBars = v, () => "Hide energy and health on top");
            menu.AddBoolOption(mod, () => c.MoveBuffs, v => c.MoveBuffs = v, () => "Hide buff icons on top");
            menu.AddBoolOption(mod, () => c.MoveModToolbars, v => c.MoveModToolbars = v, () => "Hide SoManyToolbars' bag bar", () => "Its action buttons always stay.");
            menu.AddBoolOption(mod, () => c.HalfResolution, v => c.HalfResolution = v, () => "Faster, softer picture", () => "Draws the second screen at half resolution.");
        }
        catch (Exception) { /* A different version of the menu mod: the Settings page has the same switches. */ }
    }
}
