using System;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using ValleyDuo.Services;

namespace ValleyDuo.UI;

/// <summary>
/// Settings, In-App Updates (1738cordless/StarDual + SMAPI + Essential Pack),
/// Steam & Game Files, Controls & Fixes, Performance, and Theme Editor screen.
/// </summary>
public static class SettingsView
{
    public static View Build(MainActivity activity, ValleyTheme theme)
    {
        var scroll = UiKit.ScrollContainer(activity, theme, out var root);
        var cfg = ConfigManager.Current;
        var appVer = AppUpdaterService.GetInstalledAppVersion(activity);

        // 1. In-App Updates Card
        root.AddView(UiKit.SectionHeader(activity, theme, "In-App Updates"));
        var updCard = UiKit.Card(activity, theme, 16, elevated: true);
        updCard.AddView(UiKit.TitleText(activity, theme, $"Valley Duo  v{appVer}", 16f));
        updCard.AddView(UiKit.BodyText(activity, theme,
            $"Package: {AppPaths.PackageId} (zero conflict with Cinderbox)\nUpdate source: github.com/{AppUpdaterService.AppRepoOwner}/{AppUpdaterService.AppRepoName}",
            12f));

        var updBtnRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var uLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        uLp.TopMargin = UiKit.Dp(activity, 12);
        updBtnRow.LayoutParameters = uLp;

        updBtnRow.AddView(UiKit.PrimaryButton(activity, theme, "Check App Update", () => activity.CheckForAppUpdateInteractive()));
        var smapiUpdBtn = UiKit.SecondaryButton(activity, theme, $"Update SMAPI ({cfg.InstalledSmapiVersion})", () => activity.CheckAndUpdateSmapiInteractive());
        var slp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        slp.LeftMargin = UiKit.Dp(activity, 8);
        smapiUpdBtn.LayoutParameters = slp;
        updBtnRow.AddView(smapiUpdBtn);
        updCard.AddView(updBtnRow);

        var packRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var pLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        pLp.TopMargin = UiKit.Dp(activity, 8);
        packRow.LayoutParameters = pLp;
        packRow.AddView(UiKit.SecondaryButton(activity, theme, $"Update Essential Pack ({cfg.InstalledPackVersion})", () => activity.CheckAndUpdateEssentialPackInteractive()));
        updCard.AddView(packRow);

        updCard.AddView(UiKit.Divider(activity, theme));
        updCard.AddView(UiKit.ToggleRow(activity, theme, "Check for App Updates on Launch", "Automatically notify when a new release is posted to GitHub.", cfg.CheckAppUpdatesOnLaunch, v =>
        {
            cfg.CheckAppUpdatesOnLaunch = v; ConfigManager.Save();
        }));
        updCard.AddView(UiKit.ToggleRow(activity, theme, "Include Pre-release Builds", "Opt in to beta/pre-release APK updates from GitHub.", cfg.IncludePrereleaseUpdates, v =>
        {
            cfg.IncludePrereleaseUpdates = v; ConfigManager.Save();
        }));
        root.AddView(updCard);

        // 2. Game Files & Steam Account
        root.AddView(UiKit.SectionHeader(activity, theme, "Game Files & Steam"));
        var steamCard = UiKit.Card(activity, theme, 16);
        steamCard.AddView(UiKit.TitleText(activity, theme, "Stardew Valley PC Files", 15f));
        steamCard.AddView(UiKit.BodyText(activity, theme,
            $"Directory: {AppPaths.Root}\n" +
            $"GameFiles: {(AppPaths.HasValidGameFiles ? "Verified ready" : "Missing — download via Steam or import")}\n" +
            $"Steam Account: {(string.IsNullOrWhiteSpace(cfg.SteamAccountName) ? "Not signed in" : cfg.SteamAccountName)}",
            12.5f));

        var stBtns = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var stLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        stLp.TopMargin = UiKit.Dp(activity, 10);
        stBtns.LayoutParameters = stLp;

        stBtns.AddView(UiKit.PrimaryButton(activity, theme,
            SteamAuthService.IsSignedIn ? "Download / Verify PC Files" : "Sign in with Steam",
            () =>
            {
                if (SteamAuthService.IsSignedIn) activity.OpenSteamGameDownloadFlow();
                else activity.OpenSteamSignInDialog();
            }));

        if (AppPaths.HasCinderboxGameFiles)
        {
            var imp = UiKit.SecondaryButton(activity, theme, "Import Cinderbox", () => activity.PromptImportFromCinderbox());
            var ilp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            ilp.LeftMargin = UiKit.Dp(activity, 8);
            imp.LayoutParameters = ilp;
            stBtns.AddView(imp);
        }
        steamCard.AddView(stBtns);

        var stRow2 = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var st2Lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        st2Lp.TopMargin = UiKit.Dp(activity, 8);
        stRow2.LayoutParameters = st2Lp;

        stRow2.AddView(UiKit.SecondaryButton(activity, theme, "Import Folder / microSD", () => activity.PromptImportGameFilesFolder()));

        if (SteamAuthService.IsSignedIn)
        {
            var signOutBtn = UiKit.SecondaryButton(activity, theme, "Sign Out", () =>
            {
                SteamAuthService.SignOut();
                activity.ShowToast("Signed out of Steam.");
                activity.RefreshCurrentTab();
            }, danger: true);
            var soLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            soLp.LeftMargin = UiKit.Dp(activity, 8);
            signOutBtn.LayoutParameters = soLp;
            stRow2.AddView(signOutBtn);
        }
        steamCard.AddView(stRow2);
        root.AddView(steamCard);

        // 3. Controls & Fixes (full Cinderbox control parity + enhancements)
        root.AddView(UiKit.SectionHeader(activity, theme, "Controls & Touch Fixes"));
        var ctrlCard = UiKit.Card(activity, theme, 16);
        ctrlCard.AddView(UiKit.BodyText(activity, theme, "Control Style (synced live with CinderTap & Virtual Joypad):", 12.5f));

        var styleRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var srLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        srLp.TopMargin = UiKit.Dp(activity, 8);
        srLp.BottomMargin = UiKit.Dp(activity, 8);
        styleRow.LayoutParameters = srLp;

        foreach (var (id, label) in new[]
        {
            ("TapToMove", "Tap to Move"),
            ("VirtualJoypad", "Joypad"),
            ("Hybrid", "Hybrid"),
            ("ControllerOnly", "Controller")
        })
        {
            bool sel = string.Equals(cfg.ControlStyle, id, StringComparison.OrdinalIgnoreCase);
            var btn = sel
                ? UiKit.PrimaryButton(activity, theme, label, () => { })
                : UiKit.SecondaryButton(activity, theme, label, () =>
                {
                    cfg.ControlStyle = id;
                    cfg.ShowVirtualJoypad = id is "VirtualJoypad" or "Hybrid";
                    ConfigManager.Save();
                    activity.RefreshCurrentTab();
                });
            var lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            lp.RightMargin = UiKit.Dp(activity, 6);
            btn.LayoutParameters = lp;
            btn.TextSize = 11.5f;
            btn.SetPadding(UiKit.Dp(activity, 4), UiKit.Dp(activity, 8), UiKit.Dp(activity, 4), UiKit.Dp(activity, 8));
            styleRow.AddView(btn);
        }
        ctrlCard.AddView(styleRow);

        ctrlCard.AddView(UiKit.ToggleRow(activity, theme, "Auto-Hide Joypad with Physical Controller", "Hides on-screen stick & buttons the moment a handheld gamepad is pressed.", cfg.AutoHideJoypadWithController, v => { cfg.AutoHideJoypadWithController = v; ConfigManager.Save(); }));
        ctrlCard.AddView(UiKit.Divider(activity, theme));
        ctrlCard.AddView(UiKit.SliderRow(activity, theme, "Virtual Joystick Sensitivity", 0.5f, 2.0f, cfg.JoystickSensitivity, v => $"{v:F2}x", v => { cfg.JoystickSensitivity = v; ConfigManager.Save(); }));
        ctrlCard.AddView(UiKit.Divider(activity, theme));
        ctrlCard.AddView(UiKit.SliderRow(activity, theme, "Virtual Joypad Opacity", 0.2f, 1.0f, cfg.JoypadOpacity, v => $"{(int)(v * 100)}%", v => { cfg.JoypadOpacity = v; ConfigManager.Save(); }));
        ctrlCard.AddView(UiKit.Divider(activity, theme));
        ctrlCard.AddView(UiKit.ToggleRow(activity, theme, "Hold-to-Split & Attach/Detach Bait", "Long-press an inventory slot to split stacks or attach bait/tackle (same-slot guarded).", cfg.EnableHoldToSplit, v => { cfg.EnableHoldToSplit = v; ConfigManager.Save(); }));
        ctrlCard.AddView(UiKit.Divider(activity, theme));
        ctrlCard.AddView(UiKit.ToggleRow(activity, theme, "Pinch-to-Zoom", "Use two-finger pinch gestures to adjust zoom and Carpenter build view.", cfg.EnablePinchZoom, v => { cfg.EnablePinchZoom = v; ConfigManager.Save(); }));
        ctrlCard.AddView(UiKit.Divider(activity, theme));
        ctrlCard.AddView(UiKit.ToggleRow(activity, theme, "Back Button Closes Menus", "Routes Android Back / predictive back gesture to Escape instead of closing the game.", cfg.BackButtonClosesMenu, v => { cfg.BackButtonClosesMenu = v; ConfigManager.Save(); }));
        ctrlCard.AddView(UiKit.Divider(activity, theme));
        ctrlCard.AddView(UiKit.ToggleRow(activity, theme, "Immersive Cutout Fullscreen", "Extend the game canvas across camera notches and rounded edges.", cfg.EnableFullscreenCutout, v => { cfg.EnableFullscreenCutout = v; ConfigManager.Save(); }));
        root.AddView(ctrlCard);

        // 4. Performance & SMAPI Runtime
        root.AddView(UiKit.SectionHeader(activity, theme, "SMAPI & Performance"));
        var perfCard = UiKit.Card(activity, theme, 16);
        perfCard.AddView(UiKit.ToggleRow(activity, theme, "Raw File Cache", "Persist decoded PNG/JSON assets across invalidations for dramatically faster load times.", cfg.UseRawFileCache, v => { cfg.UseRawFileCache = v; ConfigManager.Save(); }));
        perfCard.AddView(UiKit.Divider(activity, theme));
        perfCard.AddView(UiKit.ToggleRow(activity, theme, "Optimized Animal Processing", "Reduces farm tick spikes on large ranches.", cfg.OptimizedAnimalProcessing, v => { cfg.OptimizedAnimalProcessing = v; ConfigManager.Save(); }));
        perfCard.AddView(UiKit.Divider(activity, theme));
        perfCard.AddView(UiKit.ToggleRow(activity, theme, "Optimized Delayed Actions", "Smooths out multi-mod tick scheduling.", cfg.OptimizedDelayedActions, v => { cfg.OptimizedDelayedActions = v; ConfigManager.Save(); }));
        perfCard.AddView(UiKit.Divider(activity, theme));
        perfCard.AddView(UiKit.ToggleRow(activity, theme, "SMAPI Event Profiling", "Log mod event handlers exceeding 4ms to SMAPI-latest.txt (diagnostics).", cfg.EnableEventProfiling, v => { cfg.EnableEventProfiling = v; ConfigManager.Save(); }));
        perfCard.AddView(UiKit.Divider(activity, theme));
        perfCard.AddView(UiKit.ToggleRow(activity, theme, "Performance Metrics Logging", "Record frame time & memory snapshots every 60s.", cfg.PerformanceLogging, v => { cfg.PerformanceLogging = v; ConfigManager.Save(); }));
        root.AddView(perfCard);

        // 5. External Themes Picker
        root.AddView(UiKit.SectionHeader(activity, theme, "Appearance & Editable Themes"));
        var themeCard = UiKit.Card(activity, theme, 16);
        themeCard.AddView(UiKit.BodyText(activity, theme, $"Themes are editable JSON files in {AppPaths.Themes}", 12f, muted: true));

        foreach (var t in ThemeService.GetAllThemes())
        {
            bool isSelected = t.Id.Equals(cfg.ActiveThemeId, StringComparison.OrdinalIgnoreCase);
            var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal, Clickable = true, Focusable = true };
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetPadding(UiKit.Dp(activity, 8), UiKit.Dp(activity, 10), UiKit.Dp(activity, 8), UiKit.Dp(activity, 10));

            var swatch = new View(activity);
            swatch.Background = UiKit.RoundedBox(t.Parse(t.Primary), UiKit.Dp(activity, 8), t.Parse(t.Border), 2);
            var swLp = new LinearLayout.LayoutParams(UiKit.Dp(activity, 24), UiKit.Dp(activity, 24));
            swLp.RightMargin = UiKit.Dp(activity, 12);
            swatch.LayoutParameters = swLp;
            row.AddView(swatch);

            var col = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            col.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            col.AddView(UiKit.TitleText(activity, theme, t.Name + (isSelected ? "  ✓" : ""), 14f));
            col.AddView(UiKit.BodyText(activity, theme, t.Description, 11.5f));
            row.AddView(col);

            row.Click += (_, _) =>
            {
                cfg.ActiveThemeId = t.Id;
                ConfigManager.Save();
                activity.RebuildShellUi();
            };
            themeCard.AddView(row);
        }
        root.AddView(themeCard);

        return scroll;
    }
}
