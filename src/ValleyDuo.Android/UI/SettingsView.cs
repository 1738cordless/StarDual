using System;
using System.Collections.Generic;
using System.Linq;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using ValleyDuo.GameHost;
using ValleyDuo.Services;

namespace ValleyDuo.UI;

/// <summary>
/// Overhauled Settings screen (v0.6):
/// - Unclipped GridRow layouts everywhere (zero cropped borders)
/// - Deterministic FocusKeys + preserveState on EVERY theme switch & option click (ZERO cursor teleporting!)
/// - Crisp custom vector icons & single-focus controller-friendly ToggleRows
/// </summary>
public static class SettingsView
{
    public static View Build(MainActivity activity, ValleyTheme theme)
    {
        var scroll = UiKit.ScrollContainer(activity, theme, out var root);
        var cfg = ConfigManager.Current;
        var appVer = AppUpdaterService.GetInstalledAppVersion(activity);
        int animIdx = 0;

        // 1. In-App Updates Card
        root.AddView(UiKit.SectionHeader(activity, theme, "In-App Updates"));
        var updCard = UiKit.Card(activity, theme, 16, elevated: true);
        updCard.AddView(UiKit.TitleText(activity, theme, $"Valley Duo  v{appVer}", 16f));
        updCard.AddView(UiKit.BodyText(activity, theme,
            $"Package: {AppPaths.PackageId} (isolated from Cinderbox)\nUpdate source: github.com/{AppUpdaterService.AppRepoOwner}/{AppUpdaterService.AppRepoName}",
            12f));

        var updBtnRow = UiKit.GridRow(activity, bottomMarginDp: 2);
        ((LinearLayout.LayoutParams)updBtnRow.LayoutParameters!).TopMargin = UiKit.Dp(activity, 10);

        updBtnRow.AddView(UiKit.PrimaryButton(activity, theme, "Check App Update", () => activity.CheckForAppUpdateInteractive(), icon: UiIconKind.Refresh, focusKey: "set:upd_app"));
        var smapiUpdBtn = UiKit.SecondaryButton(activity, theme, $"SMAPI ({cfg.InstalledSmapiVersion})", () => activity.CheckAndUpdateSmapiInteractive(), focusKey: "set:upd_smapi");
        var slp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        slp.LeftMargin = UiKit.Dp(activity, 8);
        smapiUpdBtn.LayoutParameters = slp;
        updBtnRow.AddView(smapiUpdBtn);

        var packBtn = UiKit.SecondaryButton(activity, theme, $"Pack ({cfg.InstalledPackVersion})", () => activity.CheckAndUpdateEssentialPackInteractive(), focusKey: "set:upd_pack");
        var plp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        plp.LeftMargin = UiKit.Dp(activity, 8);
        packBtn.LayoutParameters = plp;
        updBtnRow.AddView(packBtn);
        updCard.AddView(updBtnRow);

        updCard.AddView(UiKit.Divider(activity, theme));
        updCard.AddView(UiKit.ToggleRow(activity, theme, "Check for App Updates on Launch", "Automatically notify when a new release is posted to GitHub.", cfg.CheckAppUpdatesOnLaunch, v =>
        {
            cfg.CheckAppUpdatesOnLaunch = v; ConfigManager.Save();
        }, focusKey: "set:tog_autoupd"));
        updCard.AddView(UiKit.ToggleRow(activity, theme, "Include Pre-release Builds", "Opt in to beta/pre-release APK updates from GitHub.", cfg.IncludePrereleaseUpdates, v =>
        {
            cfg.IncludePrereleaseUpdates = v; ConfigManager.Save();
        }, focusKey: "set:tog_pre"));
        root.AddView(updCard);
        UiKit.AnimateRiseUp(updCard, animIdx++);

        // 2. SteamGridDB Artwork Scraper & Display 2 Launcher Companion
        root.AddView(UiKit.SectionHeader(activity, theme, "Artwork Scraper & Dual Screen"));
        var artCard = UiKit.Card(activity, theme, 16);
        artCard.AddView(UiKit.TitleText(activity, theme, "SteamGridDB Screen Scraper", 15.5f));
        artCard.AddView(UiKit.BodyText(activity, theme,
            $"API Token: {(SteamGridDbService.HasApiKey ? "Connected" : "Not configured")}\n" +
            $"Hero Background: {(SteamGridDbService.HasHeroArtwork ? "Saved" : "Default gradient")}   •   " +
            $"Marquee Logo: {(SteamGridDbService.HasMarqueeArtwork ? "Saved" : "Clean title")}",
            12.5f));

        var artBtns = UiKit.GridRow(activity, bottomMarginDp: 2);
        ((LinearLayout.LayoutParams)artBtns.LayoutParameters!).TopMargin = UiKit.Dp(activity, 8);
        artBtns.AddView(UiKit.PrimaryButton(activity, theme, "Scrape & Pick Artwork", () => activity.OpenSteamGridDbModal(), icon: UiIconKind.Artwork, focusKey: "set:art_scrape"));

        if (SteamGridDbService.HasHeroArtwork || SteamGridDbService.HasMarqueeArtwork)
        {
            var clearBtn = UiKit.SecondaryButton(activity, theme, "Reset Artwork", () =>
            {
                SteamGridDbService.ClearArtwork();
                activity.RefreshLauncherSecondScreen();
                activity.ShowToast("Artwork reset to default.");
                activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: "set:art_scrape");
            }, danger: true, focusKey: "set:art_clear");
            var clLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            clLp.LeftMargin = UiKit.Dp(activity, 8);
            clearBtn.LayoutParameters = clLp;
            artBtns.AddView(clearBtn);
        }
        artCard.AddView(artBtns);

        artCard.AddView(UiKit.Divider(activity, theme));
        artCard.AddView(UiKit.ToggleRow(
            activity,
            theme,
            "Launcher Dual-Screen Companion",
            "Shows a calm, OLED-friendly marquee & live status panel on Display 2 while browsing menus (automatically yields to the game mod on launch).",
            cfg.EnableLauncherSecondScreen,
            v =>
            {
                cfg.EnableLauncherSecondScreen = v;
                ConfigManager.Save();
                activity.RefreshLauncherSecondScreen();
            },
            focusKey: "set:tog_secondscreen"));
        root.AddView(artCard);
        UiKit.AnimateRiseUp(artCard, animIdx++);

        // 2b. Power, Keep Running & Dual-OLED Screen-Off Mode
        root.AddView(UiKit.SectionHeader(activity, theme, "Power & Screen-Off Mode"));
        var powerCard = UiKit.Card(activity, theme, 16);
        powerCard.AddView(UiKit.ToggleRow(
            activity,
            theme,
            "Keep App Running (Prevent Sleep)",
            "Holds a background WakeLock & Wi-Fi lock so Android never kills or pauses Valley Duo or long downloads.",
            cfg.KeepAppRunning,
            v =>
            {
                cfg.KeepAppRunning = v;
                ConfigManager.Save();
                activity.ApplyKeepRunningState();
            },
            focusKey: "set:tog_keepalive"));
        powerCard.AddView(UiKit.Divider(activity, theme));
        var pwrBtnRow = UiKit.GridRow(activity, bottomMarginDp: 2);
        ((LinearLayout.LayoutParams)pwrBtnRow.LayoutParameters!).TopMargin = UiKit.Dp(activity, 6);
        pwrBtnRow.AddView(UiKit.SecondaryButton(activity, theme, "Turn Off Both Screens (Keep Running)", () => activity.EnterScreenOffMode(), icon: UiIconKind.DualScreen, focusKey: "set:screen_off"));
        powerCard.AddView(pwrBtnRow);
        root.AddView(powerCard);
        UiKit.AnimateRiseUp(powerCard, animIdx++);

        // 3. Appearance & Overhauled OLED + Clean Themes Grid (ZERO teleporting when selecting!)
        root.AddView(UiKit.SectionHeader(activity, theme, "Appearance & Themes"));
        var themeCard = UiKit.Card(activity, theme, 16);
        themeCard.AddView(UiKit.BodyText(activity, theme, $"True-black OLED palettes for AMOLED handhelds plus clean & daylight styles. Editable JSON in {AppPaths.Themes}", 12f, muted: true));

        var allThemes = ThemeService.GetAllThemes();
        var oledThemes = allThemes.Where(t => string.Equals(t.Category, "OLED", StringComparison.OrdinalIgnoreCase)).ToList();
        var otherThemes = allThemes.Where(t => !string.Equals(t.Category, "OLED", StringComparison.OrdinalIgnoreCase)).ToList();

        if (oledThemes.Count > 0)
        {
            themeCard.AddView(UiKit.SectionHeader(activity, theme, "OLED Minimal", topMarginDp: 12));
            BuildThemeGrid(activity, theme, themeCard, oledThemes, cfg.ActiveThemeId);
        }

        if (otherThemes.Count > 0)
        {
            themeCard.AddView(UiKit.SectionHeader(activity, theme, "Minimal & Chill", topMarginDp: 12));
            BuildThemeGrid(activity, theme, themeCard, otherThemes, cfg.ActiveThemeId);
        }
        root.AddView(themeCard);
        UiKit.AnimateRiseUp(themeCard, animIdx++);

        // 4. Game Files & Steam Account
        root.AddView(UiKit.SectionHeader(activity, theme, "Game Files & Steam"));
        var steamCard = UiKit.Card(activity, theme, 16);
        steamCard.AddView(UiKit.TitleText(activity, theme, "Stardew Valley PC Files", 15f));
        steamCard.AddView(UiKit.BodyText(activity, theme,
            $"Directory: {AppPaths.Root}\n" +
            $"GameFiles: {(AppPaths.HasValidGameFiles ? "Verified ready" : "Missing — download via Steam or import")}\n" +
            $"Steam Account: {(SteamAuthService.IsSignedIn ? SteamAuthService.SignedInAccount : "Not signed in")}",
            12.5f));

        var stBtns = UiKit.GridRow(activity, bottomMarginDp: 2);
        ((LinearLayout.LayoutParams)stBtns.LayoutParameters!).TopMargin = UiKit.Dp(activity, 8);
        stBtns.AddView(UiKit.PrimaryButton(activity, theme,
            SteamAuthService.IsSignedIn ? "Download / Verify PC Files" : "Sign in with Steam",
            () =>
            {
                if (SteamAuthService.IsSignedIn) activity.OpenSteamGameDownloadFlow();
                else activity.OpenSteamSignInDialog();
            }, icon: UiIconKind.Gamepad, focusKey: "set:steam_main"));

        if (AppPaths.HasAnyCinderboxData)
        {
            var imp = UiKit.SecondaryButton(activity, theme, "Import from Cinderbox", () => activity.PromptImportFromCinderbox(), icon: UiIconKind.Folder, focusKey: "set:imp_cb");
            var ilp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            ilp.LeftMargin = UiKit.Dp(activity, 8);
            imp.LayoutParameters = ilp;
            stBtns.AddView(imp);
        }
        steamCard.AddView(stBtns);

        var stRow2 = UiKit.GridRow(activity, bottomMarginDp: 2);
        stRow2.AddView(UiKit.SecondaryButton(activity, theme, "Import Folder / microSD", () => activity.PromptImportGameFilesFolder(), icon: UiIconKind.Folder, focusKey: "set:imp_dir"));

        if (SteamAuthService.IsSignedIn)
        {
            var redlBtn = UiKit.SecondaryButton(activity, theme, "Force Re-Download", () =>
            {
                UiKit.ShowConfirmModal(
                    activity,
                    "Re-Download PC Files?",
                    "Download all Stardew Valley PC files fresh from Steam (useful for clean testing or repairing corrupted files)?",
                    "Re-Download",
                    () => activity.OpenSteamGameDownloadFlow(forceRedownload: true));
            }, icon: UiIconKind.Refresh, focusKey: "set:steam_redl");
            var rdLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            rdLp.LeftMargin = UiKit.Dp(activity, 8);
            redlBtn.LayoutParameters = rdLp;
            stRow2.AddView(redlBtn);

            var signOutBtn = UiKit.SecondaryButton(activity, theme, "Sign Out", () =>
            {
                SteamAuthService.SignOut();
                activity.RefreshLauncherSecondScreen();
                activity.ShowToast("Signed out of Steam.");
                activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: "set:steam_main");
            }, danger: true, focusKey: "set:steam_out");
            var soLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            soLp.LeftMargin = UiKit.Dp(activity, 8);
            signOutBtn.LayoutParameters = soLp;
            stRow2.AddView(signOutBtn);
        }
        steamCard.AddView(stRow2);
        root.AddView(steamCard);
        UiKit.AnimateRiseUp(steamCard, animIdx++);

        // 5. Controls & Fixes
        root.AddView(UiKit.SectionHeader(activity, theme, "Controls & Touch Fixes"));
        var ctrlCard = UiKit.Card(activity, theme, 16);
        ctrlCard.AddView(UiKit.BodyText(activity, theme, "Control Style (synced live with CinderTap & Virtual Joypad):", 12.5f));

        var styleRow = UiKit.GridRow(activity, bottomMarginDp: 6);
        ((LinearLayout.LayoutParams)styleRow.LayoutParameters!).TopMargin = UiKit.Dp(activity, 6);

        foreach (var (id, label) in new[]
        {
            ("TapToMove", "Tap to Move"),
            ("VirtualJoypad", "Joypad"),
            ("Hybrid", "Hybrid"),
            ("ControllerOnly", "Controller")
        })
        {
            bool sel = string.Equals(cfg.ControlStyle, id, StringComparison.OrdinalIgnoreCase);
            var fk = $"set:ctrl_{id}";
            var btn = sel
                ? UiKit.PrimaryButton(activity, theme, label, () => { }, focusKey: fk)
                : UiKit.SecondaryButton(activity, theme, label, () =>
                {
                    cfg.ControlStyle = id;
                    cfg.ShowVirtualJoypad = id is "VirtualJoypad" or "Hybrid";
                    cfg.ControlStyleChosen = true;
                    ConfigManager.Save();
                    activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: fk);
                }, focusKey: fk);
            var lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            lp.RightMargin = UiKit.Dp(activity, 6);
            btn.LayoutParameters = lp;
            btn.TextSize = 11.5f;
            btn.SetPadding(UiKit.Dp(activity, 4), UiKit.Dp(activity, 8), UiKit.Dp(activity, 4), UiKit.Dp(activity, 8));
            styleRow.AddView(btn);
        }
        ctrlCard.AddView(styleRow);

        ctrlCard.AddView(UiKit.ToggleRow(activity, theme, "Auto-Hide Joypad with Physical Controller", "Hides on-screen stick & buttons the moment a handheld gamepad is pressed.", cfg.AutoHideJoypadWithController, v => { cfg.AutoHideJoypadWithController = v; ConfigManager.Save(); }, focusKey: "set:tog_autohide"));
        ctrlCard.AddView(UiKit.Divider(activity, theme));
        ctrlCard.AddView(UiKit.SliderRow(activity, theme, "Virtual Joystick Sensitivity", 0.5f, 2.0f, cfg.JoystickSensitivity, v => $"{v:F2}x", v => { cfg.JoystickSensitivity = v; ConfigManager.Save(); }, focusKey: "set:sl_sens"));
        ctrlCard.AddView(UiKit.Divider(activity, theme));
        ctrlCard.AddView(UiKit.SliderRow(activity, theme, "Virtual Joypad Opacity", 0.2f, 1.0f, cfg.JoypadOpacity, v => $"{(int)(v * 100)}%", v => { cfg.JoypadOpacity = v; ConfigManager.Save(); }, focusKey: "set:sl_opac"));
        ctrlCard.AddView(UiKit.Divider(activity, theme));
        ctrlCard.AddView(UiKit.ToggleRow(activity, theme, "Vibration", "Feel chops, hits, bites and menu clicks while you play. Applies the next time you start the game.", cfg.HapticFeedback, v => { cfg.HapticFeedback = v; ConfigManager.Save(); if (v) Haptics.Preview(cfg.HapticStrength); }, focusKey: "set:tog_haptic"));
        ctrlCard.AddView(UiKit.Divider(activity, theme));
        ctrlCard.AddView(UiKit.SliderRow(activity, theme, "Vibration Strength", 0.4f, 1.6f, cfg.HapticStrength, v => $"{(int)MathF.Round(v * 100)}%", v => { cfg.HapticStrength = v; ConfigManager.Save(); Haptics.Preview(v); }, focusKey: "set:sl_haptic"));
        ctrlCard.AddView(UiKit.Divider(activity, theme));
        ctrlCard.AddView(UiKit.ToggleRow(activity, theme, "Placement Grid", "Marks every tile where the seed, chest or other item you're holding can go. Applies the next time you start the game.", CinderTapSettings.GridOn(cfg), v => { cfg.ShowPlacementGrid = v; ConfigManager.Save(); }, focusKey: "set:tog_grid"));
        ctrlCard.AddView(UiKit.Divider(activity, theme));
        ctrlCard.AddView(UiKit.ToggleRow(activity, theme, "Hold-to-Split & Attach/Detach Bait", "Long-press an inventory slot to split stacks or attach bait/tackle (same-slot guarded).", cfg.EnableHoldToSplit, v => { cfg.EnableHoldToSplit = v; ConfigManager.Save(); }, focusKey: "set:tog_split"));
        ctrlCard.AddView(UiKit.Divider(activity, theme));
        ctrlCard.AddView(UiKit.ToggleRow(activity, theme, "Pinch-to-Zoom", "Use two-finger pinch gestures to adjust zoom and Carpenter build view.", cfg.EnablePinchZoom, v => { cfg.EnablePinchZoom = v; ConfigManager.Save(); }, focusKey: "set:tog_pinch"));
        ctrlCard.AddView(UiKit.Divider(activity, theme));
        ctrlCard.AddView(UiKit.ToggleRow(activity, theme, "Back Button Closes Menus", "Routes Android Back / predictive back gesture to Escape instead of closing the game.", cfg.BackButtonClosesMenu, v => { cfg.BackButtonClosesMenu = v; ConfigManager.Save(); }, focusKey: "set:tog_back"));
        ctrlCard.AddView(UiKit.Divider(activity, theme));
        ctrlCard.AddView(UiKit.ToggleRow(activity, theme, "Immersive Cutout Fullscreen", "Extend the launcher & game canvas across camera notches and rounded edges.", cfg.EnableFullscreenCutout, v => { cfg.EnableFullscreenCutout = v; ConfigManager.Save(); activity.ApplyImmersiveFullscreen(); }, focusKey: "set:tog_cutout"));
        root.AddView(ctrlCard);
        UiKit.AnimateRiseUp(ctrlCard, animIdx++);

        // 6. Performance & SMAPI Runtime
        root.AddView(UiKit.SectionHeader(activity, theme, "SMAPI & Performance"));
        var perfCard = UiKit.Card(activity, theme, 16);
        perfCard.AddView(UiKit.ToggleRow(activity, theme, "Raw File Cache", "Persist decoded PNG/JSON assets across invalidations for dramatically faster load times.", cfg.UseRawFileCache, v => { cfg.UseRawFileCache = v; ConfigManager.Save(); }, focusKey: "set:tog_raw"));
        perfCard.AddView(UiKit.Divider(activity, theme));
        perfCard.AddView(UiKit.ToggleRow(activity, theme, "SMAPI Event Profiling", "Log mod event handlers exceeding 4ms to SMAPI-latest.txt (diagnostics).", cfg.EnableEventProfiling, v => { cfg.EnableEventProfiling = v; ConfigManager.Save(); }, focusKey: "set:tog_prof"));
        perfCard.AddView(UiKit.Divider(activity, theme));
        perfCard.AddView(UiKit.ToggleRow(activity, theme, "Performance Metrics Logging", "Record frame time & memory snapshots every 60s.", cfg.PerformanceLogging, v => { cfg.PerformanceLogging = v; ConfigManager.Save(); }, focusKey: "set:tog_perf"));
        root.AddView(perfCard);
        UiKit.AnimateRiseUp(perfCard, animIdx++);

        // 7. Credits
        root.AddView(UiKit.SectionHeader(activity, theme, "About"));
        var aboutCard = UiKit.Card(activity, theme, 16);
        aboutCard.AddView(UiKit.BodyText(activity, theme, "Valley Duo builds on Cinderbox by Ekyso, SMAPI, MonoGame and other open projects.", 12.5f));
        var aboutRow = UiKit.GridRow(activity, bottomMarginDp: 2);
        ((LinearLayout.LayoutParams)aboutRow.LayoutParameters!).TopMargin = UiKit.Dp(activity, 10);
        aboutRow.AddView(UiKit.SecondaryButton(activity, theme, "Credits & Licenses", () => LicensesView.Show(activity), focusKey: "set:licenses"));
        aboutCard.AddView(aboutRow);
        root.AddView(aboutCard);
        UiKit.AnimateRiseUp(aboutCard, animIdx++);

        return scroll;
    }

    private static void BuildThemeGrid(
        MainActivity activity,
        ValleyTheme activeTheme,
        LinearLayout container,
        List<ValleyTheme> themes,
        string activeId)
    {
        for (int i = 0; i < themes.Count; i += 2)
        {
            var row = UiKit.GridRow(activity, bottomMarginDp: 10);
            for (int col = 0; col < 2; col++)
            {
                int idx = i + col;
                if (idx >= themes.Count)
                {
                    var spacer = new View(activity);
                    spacer.LayoutParameters = new LinearLayout.LayoutParams(0, 1, 1f);
                    row.AddView(spacer);
                    continue;
                }

                var t = themes[idx];
                bool selected = t.Id.Equals(activeId, StringComparison.OrdinalIgnoreCase);
                var focusKey = $"theme:{t.Id}";

                var tile = new LinearLayout(activity)
                {
                    Orientation = Orientation.Vertical,
                    DescendantFocusability = DescendantFocusability.BlockDescendants
                };
                int pad = UiKit.Dp(activity, 13);
                tile.SetPadding(pad, pad, pad, pad);
                UiKit.AttachInteractiveLift(tile, activeTheme, radiusDp: 13f, elevatedSurface: selected, highlightedBorder: selected);
                UiKit.SetFocusKey(tile, focusKey);

                var tLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f);
                if (col == 0) tLp.RightMargin = UiKit.Dp(activity, 10);
                tile.LayoutParameters = tLp;

                // Crisp palette preview pills (Background, Surface, Primary, Secondary)
                var swatchRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
                swatchRow.SetGravity(GravityFlags.CenterVertical);
                foreach (var hex in new[] { t.Background, t.SurfaceElevated, t.Primary, t.Secondary })
                {
                    var dot = new View(activity);
                    dot.Background = UiKit.RoundedBox(t.Parse(hex), UiKit.Dp(activity, 5), activeTheme.Parse(activeTheme.Border), Math.Max(1, UiKit.Dp(activity, 0.8f)));
                    var dLp = new LinearLayout.LayoutParams(UiKit.Dp(activity, 18), UiKit.Dp(activity, 14));
                    dLp.RightMargin = UiKit.Dp(activity, 5);
                    dot.LayoutParameters = dLp;
                    swatchRow.AddView(dot);
                }

                var spacerDot = new View(activity);
                spacerDot.LayoutParameters = new LinearLayout.LayoutParams(0, 1, 1f);
                swatchRow.AddView(spacerDot);

                if (selected)
                {
                    swatchRow.AddView(UiKit.Pill(activity, "ACTIVE", activeTheme.Parse(activeTheme.Primary), activeTheme.Parse(activeTheme.PrimaryText)));
                }
                tile.AddView(swatchRow);

                var nameTv = UiKit.TitleText(activity, activeTheme, t.Name, 14f);
                nameTv.SetPadding(0, UiKit.Dp(activity, 8), 0, UiKit.Dp(activity, 2));
                tile.AddView(nameTv);

                var descTv = UiKit.BodyText(activity, activeTheme, t.Description, 11f, muted: true);
                descTv.SetMaxLines(2);
                descTv.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                tile.AddView(descTv);

                tile.Click += (_, _) =>
                {
                    ConfigManager.Current.ActiveThemeId = t.Id;
                    ConfigManager.Save();
                    // Preserve exact scrollY & keep focus right on this theme tile — ZERO teleporting!
                    activity.RebuildShellUi(preserveState: true, explicitFocusKey: focusKey);
                };

                row.AddView(tile);
                UiKit.AnimateRiseUp(tile, idx, stepDelayMs: 22, travelDp: 14f);
            }

            container.AddView(row);
        }
    }
}
