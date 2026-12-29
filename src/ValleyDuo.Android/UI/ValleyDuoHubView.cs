using System;
using System.IO;
using Android.Views;
using Android.Widget;
using ValleyDuo.Services;

namespace ValleyDuo.UI;

/// <summary>
/// The Dual Screen page: whether a second screen is connected, and every setting of the bundled mod that uses it
/// in the game (Mods/ValleyDuo/config.json).
/// </summary>
public static class ValleyDuoHubView
{
    public static View Build(MainActivity activity, ValleyTheme theme)
    {
        var scroll = UiKit.ScrollContainer(activity, theme, out var root);
        bool installed = AppPaths.HasBundledValleyDuoMod;
        bool enabled = Directory.Exists(AppPaths.BundledModDir);
        var cfg = ConfigManager.LoadModConfig();

        void Title(string text) => root.AddView(SettingRows.GroupTitle(activity, theme, text, first: root.ChildCount == 0));
        void Group(string title, params View?[] rows)
        {
            Title(title);
            SettingRows.AddRows(root, theme, rows);
        }
        View Toggle(string title, string detail, bool on, string key, Action<bool> set)
            => SettingRows.Toggle(activity, theme, title, detail, on, v =>
            {
                set(v);
                ConfigManager.SaveModConfig(cfg);
            }, $"duo:{key}");
        void Choice(string title, string selected, string key, string hint, Action<string> set, params (string Id, string Label)[] options)
        {
            Title(title);
            root.AddView(SettingRows.Choice(activity, theme, options, selected, $"duo:{key}_", (id, focusKey) =>
            {
                set(id);
                ConfigManager.SaveModConfig(cfg);
                activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: focusKey);
            }), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            var text = UiKit.BodyText(activity, theme, hint, 12.5f);
            text.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, 7), UiKit.Dp(activity, 12), 0);
            root.AddView(text);
        }

        Group("Second screen",
            SettingRows.Info(activity, theme, "Status", HomeView.DetectSecondaryDisplay(activity) ? "Connected" : "Not connected. The game uses one screen until it is."),
            SettingRows.Toggle(activity, theme, "Use it in the game", $"Your bag, map, farm and more. Mod version {SetupService.BundledValleyDuoModVersion}.", enabled, _ =>
            {
                try
                {
                    if (!installed)
                        SetupService.InstallBundledValleyDuoMod(activity.Assets!, preserveConfig: true);
                    else if (ModManagerService.ScanInstalledMods().Find(m => m.UniqueId.Equals("Cordless.ValleyDuo", StringComparison.OrdinalIgnoreCase)) is { } mod)
                        ModManagerService.ToggleModEnabled(mod);
                }
                catch (Exception ex) { activity.ShowToast($"That didn't work: {ex.Message}"); }
                activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: "duo:toggle_mod");
            }, "duo:toggle_mod"),
            SettingRows.Toggle(activity, theme, "Artwork on the second screen", "Shows your artwork, softly blurred, while you're in the app", ConfigManager.Current.EnableLauncherSecondScreen, v =>
            {
                ConfigManager.Current.EnableLauncherSecondScreen = v;
                ConfigManager.Save();
                activity.RefreshLauncherSecondScreen();
            }, "duo:launcher"));

        Choice("Colours", cfg.Colours, "col", cfg.Colours switch
            {
                "Game" => "The game's own menu colours.",
                "Earthy" => "Wood, parchment and moss.",
                "Night" => "Dark wood and light letters.",
                _ => "Matches the menus, including recolour mods."
            }, v => cfg.Colours = v,
            ("Auto", "Automatic"), ("Game", "Game"), ("Earthy", "Earthy"), ("Night", "Night"));

        Choice("L1 and R1 while playing", cfg.Bumpers, "bmp", cfg.Bumpers switch
            {
                "PagesOnly" => "They turn the pages of the second screen.",
                "ToolbarRows" => "They change the toolbar row, as in the normal game.",
                _ => "Tap to turn the pages of the second screen, hold to change the toolbar row."
            }, v => cfg.Bumpers = v,
            ("Pages", "Pages and toolbar"), ("PagesOnly", "Pages"), ("ToolbarRows", "Toolbar"));

        Group("Moved to the second screen",
            Toggle("Toolbar", "", cfg.MoveToolbar, "toolbar", v => cfg.MoveToolbar = v),
            Toggle("Clock and gold", "", cfg.MoveClock, "clock", v => cfg.MoveClock = v),
            Toggle("Energy and health", "Also hides the extra bars from UI Info Suite 2", cfg.MoveBars, "bars", v => cfg.MoveBars = v),
            Toggle("Buffs", "Food, drink and other effects, with the time left", cfg.MoveBuffs, "buffs", v => cfg.MoveBuffs = v),
            Toggle("SoManyToolbars rows", "Hides its bag rows on the main screen. Your own action buttons stay.", cfg.MoveModToolbars, "modbars", v => cfg.MoveModToolbars = v),
            Toggle("Title screen and save list", "", cfg.TitleOnSecondScreen, "title", v => cfg.TitleOnSecondScreen = v));

        Group("Screen",
            Toggle("Protect the screen", "Dims after 3 minutes without use and turns black after 10", cfg.ProtectScreen, "protect", v => cfg.ProtectScreen = v),
            Toggle("Swipe between pages", "", cfg.SwipePages, "swipe", v => cfg.SwipePages = v),
            Toggle("Softer picture", "Half the detail. Helps if the game stutters with many mods.", cfg.HalfResolution, "half", v => cfg.HalfResolution = v));

        Group("Help",
            SettingRows.Action(activity, theme, "Repair the mod", "Puts its original files back. Your settings stay.", "Repair", () =>
            {
                try { SetupService.InstallBundledValleyDuoMod(activity.Assets!, preserveConfig: true); }
                catch (Exception ex) { activity.ShowToast($"The repair didn't work: {ex.Message}"); return; }
                ConfigManager.Current.InstalledValleyDuoModVersion = SetupService.BundledValleyDuoModVersion;
                ConfigManager.Save();
                activity.ShowToast("The mod is repaired.");
                activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: "duo:repair");
            }, "duo:repair"));
        return scroll;
    }
}
