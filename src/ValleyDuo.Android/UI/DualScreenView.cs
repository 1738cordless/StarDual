using System;
using System.IO;
using ValleyDuo.Services;
using Android.Views;
using Android.Widget;
using Orientation = Android.Widget.Orientation;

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
        new("What moves there", "Keep the main screen clear while you play"),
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

    /// <summary>The picture of the two screens, with a few words beside it.</summary>
    private void AddPicture(ScreenPairView picture, string title, string text)
    {
        var row = new LinearLayout(Activity) { Orientation = Orientation.Horizontal, Focusable = false };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Dp(16), Dp(2), Dp(16), Dp(14));
        row.AddView(picture, new LayoutParams(WrapContent, Dp(150)));

        var words = new LinearLayout(Activity) { Orientation = Orientation.Vertical, Focusable = false };
        words.AddView(UiKit.TitleText(Activity, Theme, title, 18f));
        var line = UiKit.BodyText(Activity, Theme, text, 13.5f);
        line.SetPadding(0, Dp(4), 0, 0);
        words.AddView(line);
        row.AddView(words, new LayoutParams(0, WrapContent, 1f) { LeftMargin = Dp(24) });
        Body.AddView(row, new LayoutParams(MatchParent, WrapContent));
    }

    private void AddSecondScreen()
    {
        bool installed = AppPaths.HasBundledValleyDuoMod;
        bool enabled = Directory.Exists(AppPaths.BundledModDir);
        bool connected = HomeView.DetectSecondaryDisplay(Activity);
        var picture = new ScreenPairView(Activity, Theme, () => connected && ConfigManager.Current.EnableLauncherSecondScreen);
        AddPicture(picture, connected ? "Connected" : "Not connected",
            !connected ? "The game uses one screen until you connect a second one."
            : enabled ? "The game uses both screens."
            : "The game uses one screen, because the second one is turned off below.");
        Group(null,
            SettingRows.Toggle(Activity, Theme, "Use it in the game", "Shows your bag, map, farm and more while you play", enabled, _ =>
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
            SettingRows.Toggle(Activity, Theme, "Artwork on the second screen", "Shows it softly blurred while you're in the app", ConfigManager.Current.EnableLauncherSecondScreen, v =>
            {
                ConfigManager.Current.EnableLauncherSecondScreen = v;
                ConfigManager.Save();
                Activity.RefreshLauncherSecondScreen();
                picture.Update();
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
        bool connected = HomeView.DetectSecondaryDisplay(Activity), enabled = Directory.Exists(AppPaths.BundledModDir);
        var picture = new ScreenPairView(Activity, Theme, () => connected && enabled, part => part switch
        {
            HudPart.Toolbar => cfg.MoveToolbar,
            HudPart.Clock => cfg.MoveClock,
            HudPart.Bars => cfg.MoveBars,
            HudPart.Buffs => cfg.MoveBuffs,
            // The mod only hides these together with the game's own toolbar.
            _ => cfg.MoveModToolbars && cfg.MoveToolbar
        });
        if (!enabled) AddPicture(picture, "Turned off", "Nothing moves until you turn on \"Use it in the game\" under Second screen.");
        else if (!connected) AddPicture(picture, "Not connected", "This is how it will look once you connect a second screen.");
        else AddPicture(picture, "While you play", "Turn something on to move it down, or off to keep it on the main screen.");

        View Part(string title, string detail, bool on, string key, Action<bool> set) => ModToggle(cfg, title, detail, on, key, v =>
        {
            set(v);
            picture.Update();
        });
        Group(null,
            Part("Toolbar", "", cfg.MoveToolbar, "toolbar", v => cfg.MoveToolbar = v),
            Part("Clock and gold", "", cfg.MoveClock, "clock", v => cfg.MoveClock = v),
            Part("Energy and health", "Also hides the extra bars from UI Info Suite 2", cfg.MoveBars, "bars", v => cfg.MoveBars = v),
            Part("Buffs", "Food, drink and other effects, with the time left", cfg.MoveBuffs, "buffs", v => cfg.MoveBuffs = v),
            Part("SoManyToolbars rows", "Moves its bag rows when Toolbar is on too. Your own action buttons stay.", cfg.MoveModToolbars, "modbars", v => cfg.MoveModToolbars = v));
        Group("Before you play",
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
            SettingRows.Action(Activity, Theme, "Repair the mod", $"Puts the original files of version {SetupService.BundledValleyDuoModVersion} back. Your settings stay.", "Repair", () =>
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
