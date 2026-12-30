using System;
using System.IO;
using ValleyDuo.Services;
using Android.Views;

namespace ValleyDuo.UI;

/// <summary>
/// The Dual Screen page: whether a second screen is connected, and every setting of the bundled mod that uses it
/// in the game (Mods/ValleyDuo/config.json).
/// </summary>
public sealed class DualScreenView : SectionPage
{
    private static readonly Section[] Sections =
    {
        new("Second screen", "What it shows, in the app and in the game"),
        new("Look and buttons", "Colours, and how you turn its pages"),
        new("What moves there", "Clear the main screen by moving these to the second one"),
        new("Picture and touch", "Care for the screen, and how it responds"),
        new("Repair", "When the second screen acts up")
    };

    private static int _open;

    public DualScreenView(MainActivity activity, ValleyTheme theme) : base(activity, theme) => Start("Dual Screen", Sections, _open);

    protected override void Remember(int section) => _open = section;

    protected override void Fill(int section)
    {
        var cfg = ConfigManager.LoadModConfig();
        switch (section)
        {
            case 0: AddSecondScreen(); break;
            case 1: AddLookAndButtons(cfg); break;
            case 2: AddWhatMoves(cfg); break;
            case 3: AddPictureAndTouch(cfg); break;
            default: AddRepair(); break;
        }
    }

    private View ModToggle(ValleyDuoModConfig cfg, string title, string detail, bool on, string key, Action<bool> set)
        => SettingRows.Toggle(Activity, Theme, title, detail, on, v =>
        {
            set(v);
            ConfigManager.SaveModConfig(cfg);
        }, $"duo:{key}");

    private void ModChoice(ValleyDuoModConfig cfg, string title, string selected, string key, string hint, Action<string> set, params (string Id, string Label)[] options)
        => Choice(title, options, selected, $"duo:{key}_", hint, (id, focusKey) =>
        {
            set(id);
            ConfigManager.SaveModConfig(cfg);
            Activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: focusKey);
        });

    private void AddSecondScreen()
    {
        bool installed = AppPaths.HasBundledValleyDuoMod;
        bool enabled = Directory.Exists(AppPaths.BundledModDir);
        Group(null,
            Info("Status", HomeView.DetectSecondaryDisplay(Activity) ? "Connected" : "Not connected. The game uses one screen until it is."),
            SettingRows.Toggle(Activity, Theme, "Use it in the game", $"Your bag, map, farm and more. Mod version {SetupService.BundledValleyDuoModVersion}.", enabled, _ =>
            {
                try
                {
                    if (!installed)
                        SetupService.InstallBundledValleyDuoMod(Activity.Assets!, preserveConfig: true);
                    else if (ModManagerService.ScanInstalledMods().Find(m => m.UniqueId.Equals("Cordless.ValleyDuo", StringComparison.OrdinalIgnoreCase)) is { } mod)
                        ModManagerService.ToggleModEnabled(mod);
                }
                catch (Exception ex) { Activity.ShowToast($"That didn't work: {ex.Message}"); }
                Activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: "duo:toggle_mod");
            }, "duo:toggle_mod"),
            SettingRows.Toggle(Activity, Theme, "Artwork on the second screen", "Shows your artwork, softly blurred, while you're in the app", ConfigManager.Current.EnableLauncherSecondScreen, v =>
            {
                ConfigManager.Current.EnableLauncherSecondScreen = v;
                ConfigManager.Save();
                Activity.RefreshLauncherSecondScreen();
            }, "duo:launcher"));
    }

    private void AddLookAndButtons(ValleyDuoModConfig cfg)
    {
        ModChoice(cfg, "Colours", cfg.Colours, "col", cfg.Colours switch
            {
                "Game" => "The game's own menu colours.",
                "Earthy" => "Wood, parchment and moss.",
                "Night" => "Dark wood and light letters.",
                _ => "Matches the menus, including recolour mods."
            }, v => cfg.Colours = v,
            ("Auto", "Automatic"), ("Game", "Game"), ("Earthy", "Earthy"), ("Night", "Night"));

        ModChoice(cfg, "L1 and R1 while playing", cfg.Bumpers, "bmp", cfg.Bumpers switch
            {
                "PagesOnly" => "They turn the pages of the second screen.",
                "ToolbarRows" => "They change the toolbar row, as in the normal game.",
                _ => "Tap to turn the pages of the second screen, hold to change the toolbar row."
            }, v => cfg.Bumpers = v,
            ("Pages", "Pages and toolbar"), ("PagesOnly", "Pages"), ("ToolbarRows", "Toolbar"));
    }

    private void AddWhatMoves(ValleyDuoModConfig cfg)
    {
        Group(null,
            ModToggle(cfg, "Toolbar", "", cfg.MoveToolbar, "toolbar", v => cfg.MoveToolbar = v),
            ModToggle(cfg, "Clock and gold", "", cfg.MoveClock, "clock", v => cfg.MoveClock = v),
            ModToggle(cfg, "Energy and health", "Also hides the extra bars from UI Info Suite 2", cfg.MoveBars, "bars", v => cfg.MoveBars = v),
            ModToggle(cfg, "Buffs", "Food, drink and other effects, with the time left", cfg.MoveBuffs, "buffs", v => cfg.MoveBuffs = v),
            ModToggle(cfg, "SoManyToolbars rows", "Hides its bag rows on the main screen. Your own action buttons stay.", cfg.MoveModToolbars, "modbars", v => cfg.MoveModToolbars = v),
            ModToggle(cfg, "Title screen and save list", "", cfg.TitleOnSecondScreen, "title", v => cfg.TitleOnSecondScreen = v));
    }

    private void AddPictureAndTouch(ValleyDuoModConfig cfg)
    {
        Group(null,
            ModToggle(cfg, "Protect the screen", "Dims after 3 minutes without use and turns black after 10", cfg.ProtectScreen, "protect", v => cfg.ProtectScreen = v),
            ModToggle(cfg, "Swipe between pages", "", cfg.SwipePages, "swipe", v => cfg.SwipePages = v),
            ModToggle(cfg, "Softer picture", "Half the detail. Helps if the game stutters with many mods.", cfg.HalfResolution, "half", v => cfg.HalfResolution = v));
    }

    private void AddRepair()
    {
        Group(null,
            SettingRows.Action(Activity, Theme, "Repair the mod", "Puts its original files back. Your settings stay.", "Repair", () =>
            {
                try { SetupService.InstallBundledValleyDuoMod(Activity.Assets!, preserveConfig: true); }
                catch (Exception ex) { Activity.ShowToast($"The repair didn't work: {ex.Message}"); return; }
                ConfigManager.Current.InstalledValleyDuoModVersion = SetupService.BundledValleyDuoModVersion;
                ConfigManager.Save();
                Activity.ShowToast("The mod is repaired.");
                Activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: "duo:repair");
            }, "duo:repair"));
    }
}
