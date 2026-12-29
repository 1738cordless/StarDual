using System;
using System.IO;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using ValleyDuo.Services;

namespace ValleyDuo.UI;

/// <summary>
/// Dedicated Dual-Screen Companion Hub for the bundled Valley Duo mod (Mods/ValleyDuo).
/// Lets users inspect live second-display detection, repair/toggle the bundled mod,
/// and edit every setting in Mods/ValleyDuo/config.json visually before launching!
/// </summary>
public static class ValleyDuoHubView
{
    public static View Build(MainActivity activity, ValleyTheme theme)
    {
        var scroll = UiKit.ScrollContainer(activity, theme, out var root);
        bool hasSecondDisplay = HomeView.DetectSecondaryDisplay(activity);
        bool modInstalled = AppPaths.HasBundledValleyDuoMod;
        bool modEnabled = Directory.Exists(AppPaths.BundledModDir);
        var cfg = ConfigManager.LoadModConfig();

        // 1. Live Dual-Screen Status Banner
        var statusCard = UiKit.Card(activity, theme, 16, elevated: true);
        var topRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        topRow.SetGravity(GravityFlags.CenterVertical);

        var col = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        col.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        col.AddView(UiKit.TitleText(activity, theme, $"Valley Duo Companion Mod v{SetupService.BundledValleyDuoModVersion}", 17f));
        col.AddView(UiKit.BodyText(activity, theme,
            hasSecondDisplay
                ? "Second display connected! Clock, gold, energy, toolbar, Almanac, Bag, Map, Farm, Chests & Shops will open automatically on Display 2."
                : "Single screen right now — Valley Duo stays dormant until a second display or handheld bottom screen is connected.",
            12.5f));
        topRow.AddView(col);
        statusCard.AddView(topRow);

        var pillRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var prLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        prLp.TopMargin = UiKit.Dp(activity, 12);
        pillRow.LayoutParameters = prLp;

        pillRow.AddView(UiKit.Pill(activity,
            hasSecondDisplay ? "DISPLAY 2 READY" : "STANDBY",
            hasSecondDisplay ? theme.Parse(theme.Secondary) : theme.Parse(theme.Surface),
            hasSecondDisplay ? Color.ParseColor("#0E1A0B") : theme.Parse(theme.TextSecondary)));

        var statePill = UiKit.Pill(activity,
            modEnabled ? "ENABLED" : (modInstalled ? "DISABLED" : "NOT INSTALLED"),
            modEnabled ? theme.Parse(theme.Primary) : theme.Parse(theme.Warning),
            theme.Parse(theme.PrimaryText));
        var spLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        spLp.LeftMargin = UiKit.Dp(activity, 8);
        statePill.LayoutParameters = spLp;
        pillRow.AddView(statePill);
        statusCard.AddView(pillRow);

        var btnRow = UiKit.GridRow(activity, bottomMarginDp: 2);
        ((LinearLayout.LayoutParams)btnRow.LayoutParameters!).TopMargin = UiKit.Dp(activity, 10);

        btnRow.AddView(UiKit.PrimaryButton(activity, theme, modEnabled ? "Disable Companion" : "Enable Companion", () =>
        {
            try
            {
                if (!modInstalled)
                {
                    SetupService.InstallBundledValleyDuoMod(activity.Assets!, preserveConfig: true);
                }
                else
                {
                    var mods = ModManagerService.ScanInstalledMods();
                    var vd = mods.Find(m => m.UniqueId.Equals("Cordless.ValleyDuo", StringComparison.OrdinalIgnoreCase));
                    if (vd != null) ModManagerService.ToggleModEnabled(vd);
                }
            }
            catch (Exception ex) { activity.ShowToast($"That didn't work: {ex.Message}"); }
            activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: "duo:toggle_mod");
        }, focusKey: "duo:toggle_mod"));

        var repairBtn = UiKit.SecondaryButton(activity, theme, "Repair Bundled Mod", () =>
        {
            try { SetupService.InstallBundledValleyDuoMod(activity.Assets!, preserveConfig: true); }
            catch (Exception ex) { activity.ShowToast($"The repair didn't work: {ex.Message}"); return; }
            ConfigManager.Current.InstalledValleyDuoModVersion = SetupService.BundledValleyDuoModVersion;
            ConfigManager.Save();
            activity.ShowToast($"Bundled Valley Duo v{SetupService.BundledValleyDuoModVersion} restored (settings preserved).");
            activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: "duo:repair");
        }, icon: UiIconKind.Refresh, focusKey: "duo:repair");
        var rLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        rLp.LeftMargin = UiKit.Dp(activity, 8);
        repairBtn.LayoutParameters = rLp;
        btnRow.AddView(repairBtn);
        statusCard.AddView(btnRow);
        root.AddView(statusCard);
        UiKit.AnimateRiseUp(statusCard, 0);

        // 1b. Calm Launcher Dual-Screen Companion (when NOT in-game)
        root.AddView(UiKit.SectionHeader(activity, theme, "Launcher Companion (Out of Game)"));
        var launcherCompCard = UiKit.Card(activity, theme, 16);
        launcherCompCard.AddView(UiKit.ToggleRow(
            activity,
            theme,
            "Show Calm Companion on Display 2",
            "Displays a quiet, OLED-friendly marquee and status strip on the second screen while browsing Valley Duo menus. Yields cleanly when launching Stardew Valley.",
            ConfigManager.Current.EnableLauncherSecondScreen,
            v =>
            {
                ConfigManager.Current.EnableLauncherSecondScreen = v;
                ConfigManager.Save();
                activity.RefreshLauncherSecondScreen();
            }));
        root.AddView(launcherCompCard);
        UiKit.AnimateRiseUp(launcherCompCard, 1);

        // 2. Second Screen Colours
        root.AddView(UiKit.SectionHeader(activity, theme, "Second Screen Colours"));
        var colCard = UiKit.Card(activity, theme, 16);
        colCard.AddView(UiKit.BodyText(activity, theme, "Choose how the bottom screen matches your interface & recolour mods (only affects Display 2):", 12.5f));
        var colourRow = UiKit.GridRow(activity, bottomMarginDp: 2);
        ((LinearLayout.LayoutParams)colourRow.LayoutParameters!).TopMargin = UiKit.Dp(activity, 8);

        foreach (var (val, label) in new[]
        {
            ("Auto", "Automatic"),
            ("Game", "Game's Own"),
            ("Earthy", "Earthy"),
            ("Night", "Night OLED")
        })
        {
            bool sel = string.Equals(cfg.Colours, val, StringComparison.OrdinalIgnoreCase);
            var fk = $"duo:col_{val}";
            var btn = sel
                ? UiKit.PrimaryButton(activity, theme, label, () => { }, focusKey: fk)
                : UiKit.SecondaryButton(activity, theme, label, () =>
                {
                    cfg.Colours = val;
                    ConfigManager.SaveModConfig(cfg);
                    activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: fk);
                }, focusKey: fk);
            var lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            lp.RightMargin = UiKit.Dp(activity, 6);
            btn.LayoutParameters = lp;
            btn.TextSize = 11.5f;
            btn.SetPadding(UiKit.Dp(activity, 6), UiKit.Dp(activity, 8), UiKit.Dp(activity, 6), UiKit.Dp(activity, 8));
            colourRow.AddView(btn);
        }
        colCard.AddView(colourRow);
        root.AddView(colCard);
        UiKit.AnimateRiseUp(colCard, 2);

        // 3. Bumper Controls (LB / RB)
        root.AddView(UiKit.SectionHeader(activity, theme, "Handheld Bumper Controls (LB / RB)"));
        var bmpCard = UiKit.Card(activity, theme, 16);
        bmpCard.AddView(UiKit.BodyText(activity, theme, "Controls what tapping or holding LB/RB does during gameplay (menus always keep normal bumper focus):", 12.5f));
        var bmpRow = UiKit.GridRow(activity, bottomMarginDp: 2);
        ((LinearLayout.LayoutParams)bmpRow.LayoutParameters!).TopMargin = UiKit.Dp(activity, 8);

        foreach (var (val, label) in new[]
        {
            ("Pages", "Pages + Hold Rows"),
            ("PagesOnly", "Pages Only"),
            ("ToolbarRows", "Game Default")
        })
        {
            bool sel = string.Equals(cfg.Bumpers, val, StringComparison.OrdinalIgnoreCase);
            var fk = $"duo:bmp_{val}";
            var btn = sel
                ? UiKit.PrimaryButton(activity, theme, label, () => { }, focusKey: fk)
                : UiKit.SecondaryButton(activity, theme, label, () =>
                {
                    cfg.Bumpers = val;
                    ConfigManager.SaveModConfig(cfg);
                    activity.RefreshCurrentTab(preserveState: true, explicitFocusKey: fk);
                }, focusKey: fk);
            var lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            lp.RightMargin = UiKit.Dp(activity, 6);
            btn.LayoutParameters = lp;
            btn.TextSize = 11.5f;
            btn.SetPadding(UiKit.Dp(activity, 6), UiKit.Dp(activity, 8), UiKit.Dp(activity, 6), UiKit.Dp(activity, 8));
            bmpRow.AddView(btn);
        }
        bmpCard.AddView(bmpRow);
        root.AddView(bmpCard);
        UiKit.AnimateRiseUp(bmpCard, 3);

        // 4. Display & Performance Toggles
        root.AddView(UiKit.SectionHeader(activity, theme, "Screen Care & Touch"));
        var careCard = UiKit.Card(activity, theme, 16);
        careCard.AddView(UiKit.ToggleRow(activity, theme, "OLED Screen Protection", "Dims after 3m idle, blacks out at 10m, and gently shifts pixels every 2m.", cfg.ProtectScreen, v =>
        {
            cfg.ProtectScreen = v; ConfigManager.SaveModConfig(cfg);
        }));
        careCard.AddView(UiKit.Divider(activity, theme));
        careCard.AddView(UiKit.ToggleRow(activity, theme, "Swipe Between Pages", "Swipe sideways across the second screen to flip Almanac, Bag, Map, Farm & Journal.", cfg.SwipePages, v =>
        {
            cfg.SwipePages = v; ConfigManager.SaveModConfig(cfg);
        }));
        careCard.AddView(UiKit.Divider(activity, theme));
        careCard.AddView(UiKit.ToggleRow(activity, theme, "Faster, Softer Picture (Half Resolution)", "Reduces second-screen pixel upload overhead on heavy modpacks if you notice stutter.", cfg.HalfResolution, v =>
        {
            cfg.HalfResolution = v; ConfigManager.SaveModConfig(cfg);
        }));
        root.AddView(careCard);
        UiKit.AnimateRiseUp(careCard, 4);

        // 5. What Moves to the Second Screen
        root.AddView(UiKit.SectionHeader(activity, theme, "HUD Elements Moved to Second Screen"));
        var hudCard = UiKit.Card(activity, theme, 16);
        hudCard.AddView(UiKit.ToggleRow(activity, theme, "Toolbar", "Keep your hotbar on Display 2 and remove it from the top screen.", cfg.MoveToolbar, v => { cfg.MoveToolbar = v; ConfigManager.SaveModConfig(cfg); }));
        hudCard.AddView(UiKit.Divider(activity, theme));
        hudCard.AddView(UiKit.ToggleRow(activity, theme, "Clock & Gold Box", "Move the DayTimeMoneyBox cleanly to Display 2.", cfg.MoveClock, v => { cfg.MoveClock = v; ConfigManager.SaveModConfig(cfg); }));
        hudCard.AddView(UiKit.Divider(activity, theme));
        hudCard.AddView(UiKit.ToggleRow(activity, theme, "Energy & Health Bars", "Move energy/health bars (also hides UI Info Suite 2 Redux duplicates on top).", cfg.MoveBars, v => { cfg.MoveBars = v; ConfigManager.SaveModConfig(cfg); }));
        hudCard.AddView(UiKit.Divider(activity, theme));
        hudCard.AddView(UiKit.ToggleRow(activity, theme, "Active Buff Icons", "Show food/drink/stat buff timers on Display 2.", cfg.MoveBuffs, v => { cfg.MoveBuffs = v; ConfigManager.SaveModConfig(cfg); }));
        hudCard.AddView(UiKit.Divider(activity, theme));
        hudCard.AddView(UiKit.ToggleRow(activity, theme, "Hide SoManyToolbars Bag Rows", "Hides bag-only SoManyToolbars on top while keeping custom action buttons.", cfg.MoveModToolbars, v => { cfg.MoveModToolbars = v; ConfigManager.SaveModConfig(cfg); }));
        hudCard.AddView(UiKit.Divider(activity, theme));
        hudCard.AddView(UiKit.ToggleRow(activity, theme, "Title Screen & Save List", "Display New, Load, Co-op, Exit, and tappable save slots on Display 2.", cfg.TitleOnSecondScreen, v => { cfg.TitleOnSecondScreen = v; ConfigManager.SaveModConfig(cfg); }));
        root.AddView(hudCard);
        UiKit.AnimateRiseUp(hudCard, 5);

        return scroll;
    }
}
