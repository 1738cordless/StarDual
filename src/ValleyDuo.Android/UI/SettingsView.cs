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

/// <summary>
/// The settings page: a list of sections on the left, and the settings of the open one on the right.
/// On a tall screen the list becomes a row above the settings.
/// </summary>
public sealed class SettingsView : LinearLayout
{
    private const int MatchParent = ViewGroup.LayoutParams.MatchParent;
    private const int WrapContent = ViewGroup.LayoutParams.WrapContent;

    private static readonly string[] Sections =
        { "Appearance", "Controls", "Screens and power", "Game and Steam", "Updates", "Advanced", "About" };

    // Kept between visits so the page opens where it was left.
    private static int _open;

    private readonly MainActivity _activity;
    private readonly ValleyTheme _theme;
    private readonly bool _wide;
    private readonly List<TextView> _tabs = new();
    private readonly View _back;
    private LinearLayout _content = null!;

    /// <summary>The part that scrolls.</summary>
    public ScrollView Pane { get; private set; } = null!;

    /// <summary>Where the focus starts when the page opens.</summary>
    public static string OpenSectionKey => TabKey(_open);

    private static string TabKey(int index) => $"set:section_{index}";

    public SettingsView(MainActivity activity, ValleyTheme theme) : base(activity)
    {
        _activity = activity;
        _theme = theme;
        var metrics = activity.Resources?.DisplayMetrics;
        _wide = metrics == null || metrics.WidthPixels > metrics.HeightPixels;

        Orientation = Orientation.Vertical;
        Focusable = false;
        UiKit.DisableSystemFocusWash(this);
        SetBackgroundColor(theme.Parse(theme.Background));

        _back = AddTopBar();
        if (_wide)
        {
            var body = new LinearLayout(activity) { Orientation = Orientation.Horizontal, Focusable = false };
            AddView(body, new LayoutParams(MatchParent, 0, 1f));
            var listScroll = new ScrollView(activity) { VerticalScrollBarEnabled = false, Focusable = false };
            listScroll.AddView(BuildTabs());
            body.AddView(listScroll, new LayoutParams(Dp(188), MatchParent) { LeftMargin = Dp(16) });
            body.AddView(BuildPane(), new LayoutParams(0, MatchParent, 1f));
        }
        else
        {
            var listScroll = new HorizontalScrollView(activity) { HorizontalScrollBarEnabled = false, Focusable = false };
            listScroll.AddView(BuildTabs());
            AddView(listScroll, new LayoutParams(MatchParent, WrapContent) { LeftMargin = Dp(12), RightMargin = Dp(12), BottomMargin = Dp(8) });
            AddView(BuildPane(), new LayoutParams(MatchParent, 0, 1f));
        }
        FillPane();
    }

    private int Dp(float dp) => UiKit.Dp(_activity, dp);

    // ==================== Frame ====================

    private View AddTopBar()
    {
        var bar = new LinearLayout(_activity) { Orientation = Orientation.Horizontal, Focusable = false };
        bar.SetGravity(GravityFlags.CenterVertical);
        bar.SetPadding(Dp(16), Dp(12), Dp(24), Dp(10));

        var back = UiKit.IconChipButton(_activity, _theme, UiIconKind.Back, null, _activity.NavigateBackToHome, focusKey: "nav:back");
        back.ContentDescription = "Back to home";
        bar.AddView(back);

        var title = UiKit.TitleText(_activity, _theme, "Settings", 19f);
        title.SetPadding(Dp(12), 0, 0, 0);
        bar.AddView(title, new LayoutParams(0, WrapContent, 1f));

        if (VirtualJoypadOverlayView.HasPhysicalGamepadAttached())
            bar.AddView(UiKit.BodyText(_activity, _theme, "L1 / R1 to switch section", 12f));
        AddView(bar, new LayoutParams(MatchParent, WrapContent));
        return back;
    }

    private LinearLayout BuildTabs()
    {
        var list = new LinearLayout(_activity) { Orientation = _wide ? Orientation.Vertical : Orientation.Horizontal, Focusable = false };
        for (int i = 0; i < Sections.Length; i++)
        {
            int index = i;
            var tab = new TextView(_activity)
            {
                Text = Sections[i],
                TextSize = 14f,
                Gravity = GravityFlags.CenterVertical,
                Focusable = true,
                Clickable = true
            };
            UiKit.DisableSystemFocusWash(tab);
            tab.SetSingleLine(true);
            tab.SetPadding(Dp(12), 0, Dp(12), 0);
            UiKit.SetFocusKey(tab, TabKey(i));
            tab.Click += (_, _) =>
            {
                Open(index);
                FocusTab(); // or the outline stays on the section that was open
            };
            _tabs.Add(tab);
            list.AddView(tab, new LayoutParams(_wide ? MatchParent : WrapContent, Dp(42)));
        }
        StyleTabs();
        return list;
    }

    private void StyleTabs()
    {
        var primary = _theme.Parse(_theme.Primary);
        var raised = _theme.Parse(_theme.SurfaceElevated);
        for (int i = 0; i < _tabs.Count; i++)
        {
            bool open = i == _open;
            _tabs[i].SetTextColor(_theme.Parse(open ? _theme.TextPrimary : _theme.TextSecondary));
            _tabs[i].SetTypeface(Typeface.Create(open ? "sans-serif-medium" : "sans-serif", TypefaceStyle.Normal), TypefaceStyle.Normal);
            _tabs[i].Background = UiKit.FocusableStateBox(open ? raised : Color.Transparent, UiKit.FocusedFill(_theme),
                Color.Transparent, primary, Dp(UiKit.Corner), 0, Dp(2), Color.Transparent);
            _tabs[i].ContentDescription = open ? $"{Sections[i]}, open" : Sections[i];
        }
    }

    private ScrollView BuildPane()
    {
        Pane = UiKit.ScrollContainer(_activity, _theme, out _content);
        _content.SetPadding(Dp(_wide ? 16 : 12), 0, Dp(_wide ? 24 : 12), Dp(32));
        return Pane;
    }

    private void Open(int index)
    {
        if (index == _open) return;
        bool forward = index > _open;
        _open = index;
        StyleTabs();
        FillPane();
        Pane.ScrollTo(0, 0);
        UiMotion.SwapContent(_content, forward, vertical: _wide);
    }

    private void FillPane()
    {
        _content.RemoveAllViews();
        switch (_open)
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

    // ==================== Controller ====================

    /// <summary>L1 and R1 go through the sections.</summary>
    public void HandleShoulder(bool right)
    {
        bool inPane = IsInside(Pane, FindFocus());
        Open((_open + (right ? 1 : Sections.Length - 1)) % Sections.Length);
        if (inPane) Post(FocusPane);
        else FocusTab();
    }

    /// <returns>False when the focused view should handle the press itself.</returns>
    public bool Move(FocusSearchDirection dir)
    {
        var current = FindFocus();
        if (current == null)
        {
            FocusTab();
            return true;
        }

        var (previous, next, toPane, toTabs) = _wide
            ? (FocusSearchDirection.Up, FocusSearchDirection.Down, FocusSearchDirection.Right, FocusSearchDirection.Left)
            : (FocusSearchDirection.Left, FocusSearchDirection.Right, FocusSearchDirection.Down, FocusSearchDirection.Up);

        if (current == _back)
        {
            if (dir is FocusSearchDirection.Down or FocusSearchDirection.Right) FocusTab();
            return true;
        }

        if (current is TextView tab && _tabs.Contains(tab))
        {
            if (dir == next && _open < _tabs.Count - 1) Open(_open + 1);
            else if (dir == previous && _open > 0) Open(_open - 1);
            else if (dir == toPane)
            {
                FocusPane();
                return true;
            }
            else if (dir == FocusSearchDirection.Up)
            {
                UiKit.FocusAndScrollIntoView(_back, null);
                return true;
            }
            FocusTab();
            return true;
        }

        // Going back to the list always lands on the open section, not on whichever one is closest.
        bool atTop = Pane.ScrollY == 0;
        if (!UiKit.MoveFocusSpatial(Pane, current, dir, Pane)) return false;
        if (dir == toTabs && FindFocus() == current && (_wide || atTop)) FocusTab();
        return true;
    }

    private void FocusTab() => UiKit.FocusAndScrollIntoView(_tabs[_open], null);

    private void FocusPane()
    {
        var views = new List<View>();
        UiKit.CollectFocusCandidates(Pane, views);
        if (views.Count > 0) UiKit.FocusAndScrollIntoView(views[0], Pane);
        else FocusTab();
    }

    private static bool IsInside(ViewGroup parent, View? view)
    {
        for (var p = view?.Parent; p != null; p = p.Parent)
            if (ReferenceEquals(p, parent) || p.Equals(parent)) return true;
        return false;
    }

    // ==================== Sections ====================

    private void Group(string title, params View?[] rows)
    {
        _content.AddView(SettingRows.GroupTitle(_activity, _theme, title, first: _content.ChildCount == 0));
        SettingRows.AddRows(_content, _theme, rows);
    }

    private LinearLayout Toggle(string title, string detail, bool on, string key, Action<bool> set)
        => SettingRows.Toggle(_activity, _theme, title, detail, on, v =>
        {
            set(v);
            ConfigManager.Save();
        }, key);

    private LinearLayout Action(string title, string detail, string action, string key, Action onClick,
        bool filled = false, bool danger = false)
        => SettingRows.Action(_activity, _theme, title, detail, action, onClick, key, filled, danger);

    private LinearLayout Slider(string title, float min, float max, float value, Func<float, string> format, string key, Action<float> set)
        => SettingRows.Slider(_activity, _theme, title, min, max, value, format, v =>
        {
            set(v);
            ConfigManager.Save();
        }, key);

    private static string Percent(float v) => $"{(int)MathF.Round(v * 100)}%";

    private void AddAppearance()
    {
        var cfg = ConfigManager.Current;
        _content.AddView(SettingRows.GroupTitle(_activity, _theme, "Theme", first: true));
        AddThemes(ThemeService.GetAllThemes(), cfg.ActiveThemeId);

        bool hasArtwork = SteamGridDbService.HasHeroArtwork || SteamGridDbService.HasMarqueeArtwork;
        Group("Home screen",
            Action("Banner and logo", hasArtwork ? "Your own artwork from SteamGridDB" : "Find artwork on SteamGridDB",
                "Change", "set:art_scrape", _activity.OpenSteamGridDbModal),
            hasArtwork ? Action("Use the original artwork", "Removes the banner and logo you picked", "Reset", "set:art_clear", ConfirmResetArtwork, danger: true) : null);
        Group("Screen",
            Toggle("Fill the whole screen", "Also draws behind the camera notch and in the rounded corners", cfg.EnableFullscreenCutout, "set:tog_cutout", v =>
            {
                cfg.EnableFullscreenCutout = v;
                _activity.ApplyImmersiveFullscreen();
            }),
            Toggle("Reduce animations", "Pages change at once, without sliding, zooming or gliding", cfg.ReduceAnimations, "set:tog_motion", v =>
            {
                cfg.ReduceAnimations = v;
                _activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: "set:tog_motion"); // The buttons' press animation is set when they're made.
            }));
    }

    private void ConfirmResetArtwork()
        => UiKit.ShowConfirmModal(_activity, "Use the original artwork?", "The banner and logo you picked will be removed. You can pick new ones any time.", "Reset", () =>
        {
            SteamGridDbService.ClearArtwork();
            _activity.RefreshLauncherSecondScreen();
            _activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: "set:art_scrape");
        });

    private void AddThemes(List<ValleyTheme> themes, string activeId)
    {
        int columns = _wide ? 4 : 2;
        for (int i = 0; i < themes.Count; i += columns)
        {
            var row = UiKit.GridRow(_activity, bottomMarginDp: 2);
            for (int col = 0; col < columns; col++)
                row.AddView(i + col < themes.Count ? ThemeTile(themes[i + col], activeId) : new View(_activity), new LayoutParams(0, WrapContent, 1f));
            _content.AddView(row);
        }
    }

    private View ThemeTile(ValleyTheme t, string activeId)
    {
        bool active = t.Id.Equals(activeId, StringComparison.OrdinalIgnoreCase);
        var key = $"theme:{t.Id}";
        var tile = new LinearLayout(_activity)
        {
            Orientation = Orientation.Vertical,
            Focusable = true,
            Clickable = true,
            DescendantFocusability = DescendantFocusability.BlockDescendants,
            ContentDescription = active ? $"{t.Name}, chosen" : t.Name
        };
        UiKit.DisableSystemFocusWash(tile);
        tile.SetPadding(Dp(6), Dp(6), Dp(6), Dp(5));
        tile.Background = UiKit.FocusableStateBox(Color.Transparent, UiKit.FocusedFill(_theme),
            Color.Transparent, _theme.Parse(_theme.Primary), Dp(UiKit.Corner), 0, Dp(2), Color.Transparent);
        UiKit.SetFocusKey(tile, key);

        // A piece of the theme itself: its background, text and two main colours.
        var preview = new LinearLayout(_activity) { Orientation = Orientation.Horizontal };
        preview.SetGravity(GravityFlags.CenterVertical);
        preview.SetPadding(Dp(10), 0, Dp(10), 0);
        preview.Background = UiKit.RoundedBox(t.Parse(t.Background), Dp(UiKit.Corner),
            _theme.Parse(active ? _theme.TextPrimary : _theme.Border), Dp(active ? 2 : 1));
        var sample = new TextView(_activity) { Text = "Aa", TextSize = 16f };
        sample.SetTypeface(Typeface.Create("sans-serif-medium", TypefaceStyle.Normal), TypefaceStyle.Normal);
        sample.SetTextColor(t.Parse(t.TextPrimary));
        preview.AddView(sample, new LayoutParams(0, WrapContent, 1f));
        foreach (var hex in new[] { t.Primary, t.Secondary })
        {
            var swatch = new View(_activity) { Background = UiKit.RoundedBox(t.Parse(hex), Dp(2)) };
            preview.AddView(swatch, new LayoutParams(Dp(12), Dp(12)) { LeftMargin = Dp(6) });
        }
        tile.AddView(preview, new LayoutParams(MatchParent, Dp(46)));

        var name = new TextView(_activity) { Text = t.Name, TextSize = 12.5f, Ellipsize = Android.Text.TextUtils.TruncateAt.End };
        name.SetSingleLine(true);
        name.SetPadding(Dp(1), Dp(5), 0, 0);
        name.SetTypeface(Typeface.Create(active ? "sans-serif-medium" : "sans-serif", TypefaceStyle.Normal), TypefaceStyle.Normal);
        name.SetTextColor(_theme.Parse(active ? _theme.TextPrimary : _theme.TextSecondary));
        tile.AddView(name);

        tile.Click += (_, _) =>
        {
            ConfigManager.Current.ActiveThemeId = t.Id;
            ConfigManager.Save();
            _activity.RebuildShellUi(preserveState: true, explicitFocusKey: key);
        };
        return tile;
    }

    private void AddControls()
    {
        var cfg = ConfigManager.Current;
        _content.AddView(SettingRows.GroupTitle(_activity, _theme, "How you play", first: true));
        _content.AddView(SettingRows.Choice(_activity, _theme,
            new[] { ("ControllerOnly", "Controller"), ("TapToMove", "Tap to move"), ("VirtualJoypad", "On-screen pad"), ("Hybrid", "Tap and pad") },
            cfg.ControlStyle, "set:ctrl_", (id, key) =>
            {
                cfg.ControlStyle = id;
                cfg.ShowVirtualJoypad = id is "VirtualJoypad" or "Hybrid";
                cfg.ControlStyleChosen = true;
                ConfigManager.Save();
                _activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: key);
            }), new LayoutParams(MatchParent, WrapContent));

        var hint = UiKit.BodyText(_activity, _theme, cfg.ControlStyle switch
        {
            "TapToMove" => "Tap where you want to walk, and tap things to use them.",
            "VirtualJoypad" => "A stick and buttons drawn on the screen.",
            "Hybrid" => "Tap to walk, with a stick and buttons on the screen as well.",
            _ => "Buttons and sticks. Touch still works."
        }, 12.5f);
        hint.SetPadding(Dp(12), Dp(7), Dp(12), 0);
        _content.AddView(hint);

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
                _activity.RefreshLauncherSecondScreen();
            }),
            Action("In the game", "Choose what moves to the second screen", "Open", "set:open_dual", () => _activity.NavigateToTab(2)));
        Group("Power",
            Toggle("Stay awake", "Keeps the screen on, and stops Android from closing Valley Duo", cfg.KeepAppRunning, "set:tog_keepalive", v =>
            {
                cfg.KeepAppRunning = v;
                _activity.ApplyKeepRunningState();
                if (v) _activity.AskForNotifications();
            }),
            Action("Turn both screens off", "Downloads keep going. Double-tap or press B to wake them.", "Turn off", "set:screen_off", _activity.EnterScreenOffMode));
    }

    private void AddGameAndSteam()
    {
        bool files = AppPaths.HasValidGameFiles, signedIn = SteamAuthService.IsSignedIn;
        Group("Stardew Valley",
            files ? SettingRows.Info(_activity, _theme, "Game files", $"Ready, in {AppPaths.GameFiles}")
                : SettingRows.Info(_activity, _theme, "Game files", "Missing. Download them with Steam, or copy them from a folder.", wrong: true),
            signedIn ? Action(files ? "Check the game files" : "Download the game", files ? "Downloads anything missing or outdated" : "From your Steam library",
                files ? "Check" : "Download", "set:steam_main", () => _activity.OpenSteamGameDownloadFlow(), filled: !files) : null,
            signedIn && files ? Action("Download everything again", "Helps when files are damaged", "Download", "set:steam_redl", ConfirmDownloadAgain) : null,
            Action("Copy from a folder or microSD card", "Pick the folder with the PC version", "Choose", "set:imp_dir", _activity.PromptImportGameFilesFolder),
            AppPaths.HasAnyCinderboxData ? Action("Import from Cinderbox", "Copies your game files, saves or mods", "Import", "set:imp_cb", _activity.PromptImportFromCinderbox) : null);
        Group("Steam account",
            signedIn
                ? Action(SteamAuthService.SignedInAccount, "Signed in", "Sign out", "set:steam_out", ConfirmSignOut, danger: true)
                : Action("Not signed in", "Sign in to download the game and sync your saves", "Sign in", "set:steam_main", () => _activity.OpenSteamSignInDialog(), filled: true));
    }

    private void ConfirmDownloadAgain()
        => UiKit.ShowConfirmModal(_activity, "Download everything again?", "All of the game's files will be downloaded from Steam again.", "Download",
            () => _activity.OpenSteamGameDownloadFlow(forceRedownload: true));

    private void ConfirmSignOut()
        => UiKit.ShowConfirmModal(_activity, "Sign out of Steam?", "Saves stop syncing until you sign in again. Your game and farms stay on this device.", "Sign out", () =>
        {
            SteamAuthService.SignOut();
            _activity.RefreshLauncherSecondScreen();
            _activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: "set:steam_main");
        });

    private void AddUpdates()
    {
        var cfg = ConfigManager.Current;
        Group("Installed",
            Action("Valley Duo", $"Version {AppUpdaterService.GetInstalledAppVersion(_activity)}", "Check for updates", "set:upd_app", _activity.CheckForAppUpdateInteractive, filled: true),
            Action("SMAPI", $"Version {cfg.InstalledSmapiVersion}, runs your mods", "Check", "set:upd_smapi", _activity.CheckAndUpdateSmapiInteractive),
            Action("Controls and touch fixes", $"Version {cfg.InstalledPackVersion.Replace("pack-v", "")}", "Check", "set:upd_pack", _activity.CheckAndUpdateEssentialPackInteractive));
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
            SettingRows.Info(_activity, _theme, "Valley Duo", AppPaths.Root),
            SettingRows.Info(_activity, _theme, "Themes you can edit", AppPaths.Themes));
    }

    private void AddAbout()
    {
        Group("Valley Duo",
            Action($"Version {AppUpdaterService.GetInstalledAppVersion(_activity)}", $"github.com/{AppUpdaterService.AppRepoOwner}/{AppUpdaterService.AppRepoName}",
                "Open", "set:project", () => _activity.OpenExternalUrl($"https://github.com/{AppUpdaterService.AppRepoOwner}/{AppUpdaterService.AppRepoName}")));
        Group("Thanks to",
            Action("Cinderbox by Ekyso", "The inspiration for Valley Duo, and the platform it builds on", "Open", "set:cinderbox",
                () => _activity.OpenExternalUrl("https://github.com/Ekyso/Cinderbox")),
            Action("SMAPI, MonoGame and other open projects", "Credits and licenses", "View", "set:licenses", () => LicensesView.Show(_activity)));
    }
}
