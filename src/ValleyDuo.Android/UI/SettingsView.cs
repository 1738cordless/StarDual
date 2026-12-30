using System;
using System.Collections.Generic;
using System.Linq;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using ValleyDuo.GameHost;
using ValleyDuo.Services;
using Orientation = Android.Widget.Orientation;

namespace ValleyDuo.UI;

/// <summary>The settings page.</summary>
public sealed class SettingsView : SectionPage
{
    private static readonly Section[] Sections =
    {
        new("Appearance", "Colours, artwork and how the app fills the screen"),
        new("Controls", "Controller, touch and vibration"),
        new("Screens and power", "The second screen, and staying awake"),
        new("Game and Steam", "Your copy of Stardew Valley and your account"),
        new("Updates", "New versions of the app and what it runs on"),
        new("Advanced", "For looking into problems"),
        new("About", "What Valley Duo is made of")
    };

    // Kept between visits so the page opens where it was left.
    private static int _open;

    public SettingsView(MainActivity activity, ValleyTheme theme) : base(activity, theme) => Start("Settings", Sections, _open);

    protected override void Remember(int section) => _open = section;

    protected override void Fill(int section)
    {
        switch (section)
        {
            case 0: AddAppearance(); break;
            case 1: AddControls(); break;
            case 2: AddScreensAndPower(); break;
            case 3: AddGameAndSteam(); break;
            case 4: AddUpdates(); break;
            case 5: AddAdvanced(); break;
            default: AddAbout(); break;
        }
    }

    private LinearLayout Slider(string title, float min, float max, float value, Func<float, string> format, string key, Action<float> set)
        => SettingRows.Slider(Activity, Theme, title, min, max, value, format, v =>
        {
            set(v);
            ConfigManager.Save();
        }, key);

    private static string Percent(float v) => $"{(int)MathF.Round(v * 100)}%";

    private void AddAppearance()
    {
        var cfg = ConfigManager.Current;
        Body.AddView(SettingRows.GroupTitle(Activity, Theme, "Theme", first: true));
        AddThemes(ThemeService.GetAllThemes(), cfg.ActiveThemeId);

        bool hasArtwork = SteamGridDbService.HasHeroArtwork || SteamGridDbService.HasMarqueeArtwork;
        Group("Home screen",
            Action("Banner and logo", hasArtwork ? "Your own artwork from SteamGridDB" : "Find artwork on SteamGridDB",
                "Change", "set:art_scrape", Activity.OpenSteamGridDbModal),
            hasArtwork ? Action("Use the original artwork", "Removes the banner and logo you picked", "Reset", "set:art_clear", ConfirmResetArtwork, danger: true) : null);
        Group("Screen",
            Toggle("Fill the whole screen", "Also draws behind the camera notch and in the rounded corners", cfg.EnableFullscreenCutout, "set:tog_cutout", v =>
            {
                cfg.EnableFullscreenCutout = v;
                Activity.ApplyImmersiveFullscreen();
            }),
            Toggle("Reduce animations", "Pages change at once, without sliding, zooming or gliding", cfg.ReduceAnimations, "set:tog_motion", v =>
            {
                cfg.ReduceAnimations = v;
                // The buttons' own animations are set when they're made.
                Activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: "set:tog_motion");
            }));
    }

    private void ConfirmResetArtwork()
        => UiKit.ShowConfirmModal(Activity, "Use the original artwork?", "The banner and logo you picked will be removed. You can pick new ones any time.", "Reset", () =>
        {
            SteamGridDbService.ClearArtwork();
            Activity.RefreshLauncherSecondScreen();
            Activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: "set:art_scrape");
        });

    private void AddThemes(List<ValleyTheme> themes, string activeId)
    {
        int columns = Wide ? 4 : 2;
        for (int i = 0; i < themes.Count; i += columns)
        {
            var row = UiKit.GridRow(Activity, bottomMarginDp: 2);
            for (int col = 0; col < columns; col++)
                row.AddView(i + col < themes.Count ? ThemeTile(themes[i + col], activeId) : new View(Activity), new LayoutParams(0, WrapContent, 1f));
            row.SetPadding(Dp(8), 0, Dp(8), 0);
            Body.AddView(row);
        }
    }

    private View ThemeTile(ValleyTheme t, string activeId)
    {
        bool active = t.Id.Equals(activeId, StringComparison.OrdinalIgnoreCase);
        var key = $"theme:{t.Id}";
        var tile = new LinearLayout(Activity)
        {
            Orientation = Orientation.Vertical,
            Focusable = true,
            Clickable = true,
            DescendantFocusability = DescendantFocusability.BlockDescendants,
            ContentDescription = active ? $"{t.Name}, chosen" : t.Name
        };
        UiKit.DisableSystemFocusWash(tile);
        tile.SetPadding(Dp(8), Dp(8), Dp(8), Dp(8));
        tile.Background = UiKit.RowBox(Activity, Theme);
        UiKit.SetFocusKey(tile, key);

        // A piece of the theme itself: its text and main colour over your artwork, the way its pages look.
        var preview = new FrameLayout(Activity) { ClipToOutline = true };
        preview.Background = UiKit.RoundedBox(t.Parse(t.Background), Dp(10));
        preview.AddView(new View(Activity) { Background = new Backdrop(Activity, t) }, new FrameLayout.LayoutParams(MatchParent, MatchParent));
        var sample = new TextView(Activity) { Text = "Aa", TextSize = 19f };
        sample.SetTypeface(UiKit.Medium, TypefaceStyle.Normal);
        sample.SetTextColor(t.Parse(t.TextPrimary));
        preview.AddView(sample, new FrameLayout.LayoutParams(WrapContent, WrapContent, GravityFlags.CenterVertical | GravityFlags.Start) { LeftMargin = Dp(12) });
        preview.AddView(new View(Activity) { Background = UiKit.RoundedBox(t.Parse(t.Primary), Dp(9)) },
            new FrameLayout.LayoutParams(Dp(30), Dp(14), GravityFlags.CenterVertical | GravityFlags.End) { RightMargin = Dp(12) });
        tile.AddView(preview, new LayoutParams(MatchParent, Dp(64)));

        var caption = new LinearLayout(Activity) { Orientation = Orientation.Horizontal };
        caption.SetGravity(GravityFlags.CenterVertical);
        caption.SetPadding(Dp(2), Dp(7), 0, 0);
        var name = new TextView(Activity) { Text = t.Name, TextSize = 12f, Ellipsize = Android.Text.TextUtils.TruncateAt.End };
        name.SetSingleLine(true);
        name.SetTypeface(UiKit.Medium, TypefaceStyle.Normal);
        name.SetTextColor(active ? Theme.Parse(Theme.TextPrimary) : UiKit.Glass(Theme, 0.6f));
        caption.AddView(name, new LayoutParams(0, WrapContent, 1f));
        if (active) caption.AddView(UiKit.Icon(Activity, UiIconKind.Check, Theme.Parse(Theme.TextPrimary), 16));
        tile.AddView(caption);

        tile.Click += (_, _) =>
        {
            ConfigManager.Current.ActiveThemeId = t.Id;
            ConfigManager.Save();
            Activity.RebuildShellUi(preserveState: true, explicitFocusKey: key);
        };
        return tile;
    }

    private void AddControls()
    {
        var cfg = ConfigManager.Current;
        Choice("How you play",
            new[] { ("ControllerOnly", "Controller"), ("TapToMove", "Tap to move"), ("VirtualJoypad", "On-screen pad"), ("Hybrid", "Tap and pad") },
            cfg.ControlStyle, "set:ctrl_", cfg.ControlStyle switch
            {
                "TapToMove" => "Tap where you want to walk, and tap things to use them.",
                "VirtualJoypad" => "A stick and buttons drawn on the screen.",
                "Hybrid" => "Tap to walk, with a stick and buttons on the screen as well.",
                _ => "Buttons and sticks. Touch still works."
            }, (id, key) =>
            {
                cfg.ControlStyle = id;
                cfg.ShowVirtualJoypad = id is "VirtualJoypad" or "Hybrid";
                cfg.ControlStyleChosen = true;
                ConfigManager.Save();
                Activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: key);
            });

        if (cfg.ControlStyle is "VirtualJoypad" or "Hybrid")
        {
            Group("On-screen pad",
                Toggle("Hide it when a controller is used", "", cfg.AutoHideJoypadWithController, "set:tog_autohide", v => cfg.AutoHideJoypadWithController = v),
                Slider("Stick sensitivity", 0.5f, 2.0f, cfg.JoystickSensitivity, Percent, "set:sl_sens", v => cfg.JoystickSensitivity = v),
                Slider("Visibility", 0.2f, 1.0f, cfg.JoypadOpacity, Percent, "set:sl_opac", v => cfg.JoypadOpacity = v));
        }

        Group("Vibration",
            Toggle("Vibration", "Chops, hits, bites and menu clicks. Starts with your next game.", cfg.HapticFeedback, "set:tog_haptic", v =>
            {
                cfg.HapticFeedback = v;
                if (v) Haptics.Preview(cfg.HapticStrength);
            }),
            Slider("Strength", 0.4f, 1.6f, cfg.HapticStrength, Percent, "set:sl_haptic", v =>
            {
                cfg.HapticStrength = v;
                Haptics.Preview(v);
            }));

        Group("While playing",
            Toggle("Placement grid", "Marks where the item you hold can go. Starts with your next game.", CinderTapSettings.GridOn(cfg), "set:tog_grid", v => cfg.ShowPlacementGrid = v),
            Toggle("Hold to split stacks", "Long-press a slot to split it, or to attach bait and tackle", cfg.EnableHoldToSplit, "set:tog_split", v => cfg.EnableHoldToSplit = v),
            Toggle("Pinch to zoom", "Two fingers zoom the farm and the carpenter's view", cfg.EnablePinchZoom, "set:tog_pinch", v => cfg.EnablePinchZoom = v),
            Toggle("Back closes menus", "The Back button closes the open menu instead of the game", cfg.BackButtonClosesMenu, "set:tog_back", v => cfg.BackButtonClosesMenu = v));
    }

    private void AddScreensAndPower()
    {
        var cfg = ConfigManager.Current;
        Group("Second screen",
            Toggle("Artwork on the second screen", "Shows your artwork, softly blurred, while you're in the app", cfg.EnableLauncherSecondScreen, "set:tog_secondscreen", v =>
            {
                cfg.EnableLauncherSecondScreen = v;
                Activity.RefreshLauncherSecondScreen();
            }),
            Action("In the game", "Choose what moves to the second screen", "Open", "set:open_dual", () => Activity.NavigateToTab(2)));
        Group("Power",
            Toggle("Stay awake", "Keeps the screen on, and stops Android from closing Valley Duo", cfg.KeepAppRunning, "set:tog_keepalive", v =>
            {
                cfg.KeepAppRunning = v;
                Activity.ApplyKeepRunningState();
                if (v) Activity.AskForNotifications();
            }),
            Action("Turn both screens off", "Downloads keep going. Double-tap or press B to wake them.", "Turn off", "set:screen_off", Activity.EnterScreenOffMode));
    }

    private void AddGameAndSteam()
    {
        bool files = AppPaths.HasValidGameFiles, signedIn = SteamAuthService.IsSignedIn;
        Group("Stardew Valley",
            files ? Info("Game files", $"Ready, in {AppPaths.GameFiles}")
                : Info("Game files", "Missing. Download them with Steam, or copy them from a folder.", wrong: true),
            signedIn ? Action(files ? "Check the game files" : "Download the game", files ? "Downloads anything missing or outdated" : "From your Steam library",
                files ? "Check" : "Download", "set:steam_main", () => Activity.OpenSteamGameDownloadFlow(), filled: !files) : null,
            signedIn && files ? Action("Download everything again", "Helps when files are damaged", "Download", "set:steam_redl", ConfirmDownloadAgain) : null,
            Action("Copy from a folder or microSD card", "Pick the folder with the PC version", "Choose", "set:imp_dir", Activity.PromptImportGameFilesFolder),
            AppPaths.HasAnyCinderboxData ? Action("Import from Cinderbox", "Copies your game files, saves or mods", "Import", "set:imp_cb", Activity.PromptImportFromCinderbox) : null);
        Group("Steam account",
            signedIn
                ? Action(SteamAuthService.SignedInAccount, "Signed in", "Sign out", "set:steam_out", ConfirmSignOut, danger: true)
                : Action("Not signed in", "Sign in to download the game and sync your saves", "Sign in", "set:steam_main", () => Activity.OpenSteamSignInDialog(), filled: true));
    }

    private void ConfirmDownloadAgain()
        => UiKit.ShowConfirmModal(Activity, "Download everything again?", "All of the game's files will be downloaded from Steam again.", "Download",
            () => Activity.OpenSteamGameDownloadFlow(forceRedownload: true));

    private void ConfirmSignOut()
        => UiKit.ShowConfirmModal(Activity, "Sign out of Steam?", "Saves stop syncing until you sign in again. Your game and farms stay on this device.", "Sign out", () =>
        {
            SteamAuthService.SignOut();
            Activity.RefreshLauncherSecondScreen();
            Activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: "set:steam_main");
        });

    private void AddUpdates()
    {
        var cfg = ConfigManager.Current;
        Group("Installed",
            Action("Valley Duo", $"Version {AppUpdaterService.GetInstalledAppVersion(Activity)}", "Check for updates", "set:upd_app", Activity.CheckForAppUpdateInteractive, filled: true),
            Action("SMAPI", $"Version {cfg.InstalledSmapiVersion}, runs your mods", "Check", "set:upd_smapi", Activity.CheckAndUpdateSmapiInteractive),
            Action("Controls and touch fixes", $"Version {cfg.InstalledPackVersion.Replace("pack-v", "")}", "Check", "set:upd_pack", Activity.CheckAndUpdateEssentialPackInteractive));
        Group("Automatic",
            Toggle("Check when the app opens", "", cfg.CheckAppUpdatesOnLaunch, "set:tog_autoupd", v => cfg.CheckAppUpdatesOnLaunch = v),
            Toggle("Include test versions", "Newer, but may have bugs", cfg.IncludePrereleaseUpdates, "set:tog_pre", v => cfg.IncludePrereleaseUpdates = v));
    }

    private void AddAdvanced()
    {
        var cfg = ConfigManager.Current;
        Group("Speed",
            Toggle("Keep loaded files ready", "Saves reading the same images and data again, so loading is faster", cfg.UseRawFileCache, "set:tog_raw", v => cfg.UseRawFileCache = v));
        Group("Finding problems",
            Toggle("Note slow mods", "Writes to the game log when a mod takes longer than 4 ms", cfg.EnableEventProfiling, "set:tog_prof", v => cfg.EnableEventProfiling = v),
            Toggle("Log performance", "Writes speed and memory use to the game log every minute", cfg.PerformanceLogging, "set:tog_perf", v => cfg.PerformanceLogging = v));
        Group("Folders",
            Info("Valley Duo", AppPaths.Root),
            Info("Themes you can edit", AppPaths.Themes));
    }

    private void AddAbout()
    {
        Group("Valley Duo",
            Action($"Version {AppUpdaterService.GetInstalledAppVersion(Activity)}", $"github.com/{AppUpdaterService.AppRepoOwner}/{AppUpdaterService.AppRepoName}",
                "Open", "set:project", () => Activity.OpenExternalUrl($"https://github.com/{AppUpdaterService.AppRepoOwner}/{AppUpdaterService.AppRepoName}")));
        Group("Thanks to",
            Action("Cinderbox by Ekyso", "The inspiration for Valley Duo, and the platform it builds on", "Open", "set:cinderbox",
                () => Activity.OpenExternalUrl("https://github.com/Ekyso/Cinderbox")),
            Action("SMAPI, MonoGame and other open projects", "Credits and licenses", "View", "set:licenses", () => LicensesView.Show(Activity)));
    }
}
