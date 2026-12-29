using System;
using System.Linq;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Hardware.Display;
using Android.Views;
using Android.Widget;
using ValleyDuo.Services;

namespace ValleyDuo.UI;

/// <summary>
/// Home / Play dashboard for Valley Duo.
/// </summary>
public static class HomeView
{
    public static View Build(
        MainActivity activity,
        ValleyTheme theme,
        ReleaseUpdateInfo? pendingAppUpdate,
        FeaturedModHighlight? highlight)
    {
        var scroll = UiKit.ScrollContainer(activity, theme, out var root);
        var status = SetupService.Inspect();
        var mods = ModManagerService.ScanInstalledMods();
        int activeMods = mods.Count(m => m.IsEnabled);
        int updatesReady = mods.Count(m => !string.IsNullOrEmpty(m.AvailableUpdateVersion));
        var logSummary = LogService.ReadLatestLog(400);
        var saves = SaveManagerService.ListSaves();
        bool hasSecondScreen = DetectSecondaryDisplay(activity);

        // 1. In-App Update Banner (if newer release on 1738cordless/StarDual!)
        if (pendingAppUpdate != null && pendingAppUpdate.IsUpdateAvailable)
        {
            var banner = UiKit.Card(activity, theme, 14, elevated: true);
            var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);

            var txtCol = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            txtCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            txtCol.AddView(UiKit.TitleText(activity, theme, $"Valley Duo v{pendingAppUpdate.LatestVersion} Available", 15f));
            txtCol.AddView(UiKit.BodyText(activity, theme, $"Installed: v{pendingAppUpdate.CurrentVersion}  •  Verified package update", 12f));

            var updateBtn = UiKit.PrimaryButton(activity, theme, "Update Now", () => activity.PromptAndInstallAppUpdate(pendingAppUpdate));
            row.AddView(txtCol);
            row.AddView(updateBtn);
            banner.AddView(row);
            root.AddView(banner);
        }

        // 2. Hero Play Banner (handcrafted warm cedar-to-moss gradient)
        var hero = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        int hp = UiKit.Dp(activity, 20);
        hero.SetPadding(hp, hp, hp, hp);
        var heroGrad = new GradientDrawable(GradientDrawable.Orientation.TlBr, new int[]
        {
            theme.Parse(theme.HeroGradientStart),
            theme.Parse(theme.HeroGradientEnd)
        });
        heroGrad.SetCornerRadius(UiKit.Dp(activity, 18));
        heroGrad.SetStroke(Math.Max(1, UiKit.Dp(activity, 1)), theme.Parse(theme.Border));
        hero.Background = heroGrad;
        var heroLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        heroLp.BottomMargin = UiKit.Dp(activity, 14);
        hero.LayoutParameters = heroLp;

        // Top badges row
        var badgeRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        badgeRow.SetGravity(GravityFlags.CenterVertical);
        var screenPill = UiKit.Pill(
            activity,
            hasSecondScreen ? "DUAL SCREEN DETECTED" : "SINGLE SCREEN MODE",
            hasSecondScreen ? theme.Parse(theme.Secondary) : theme.Parse(theme.SurfaceElevated),
            hasSecondScreen ? Color.ParseColor("#0E1A0B") : theme.Parse(theme.TextSecondary));
        badgeRow.AddView(screenPill);

        var smapiPill = UiKit.Pill(
            activity,
            $"SMAPI {ConfigManager.Current.InstalledSmapiVersion}",
            theme.Parse(theme.SurfaceElevated),
            theme.Parse(theme.Primary));
        var spLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        spLp.LeftMargin = UiKit.Dp(activity, 8);
        smapiPill.LayoutParameters = spLp;
        badgeRow.AddView(smapiPill);
        hero.AddView(badgeRow);

        var heroTitle = UiKit.TitleText(activity, theme, "Stardew Valley — Desktop Edition", 22f);
        heroTitle.SetPadding(0, UiKit.Dp(activity, 12), 0, UiKit.Dp(activity, 4));
        hero.AddView(heroTitle);

        var heroSub = UiKit.BodyText(
            activity,
            theme,
            status.IsReadyToPlay
                ? $"{activeMods} active mods  •  {saves.Count} save slot(s)  •  Valley Duo Companion ready"
                : "Finish quick setup below to download or import PC Stardew Valley files.",
            13.5f);
        heroSub.SetPadding(0, 0, 0, UiKit.Dp(activity, 16));
        hero.AddView(heroSub);

        var ctaRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        if (status.IsReadyToPlay)
        {
            var playBtn = UiKit.PrimaryButton(activity, theme, "Play with SMAPI", () => activity.LaunchGame(useSmapi: true));
            playBtn.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            ctaRow.AddView(playBtn);

            var vanillaBtn = UiKit.SecondaryButton(activity, theme, "Vanilla", () => activity.LaunchGame(useSmapi: false));
            var vLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            vLp.LeftMargin = UiKit.Dp(activity, 10);
            vanillaBtn.LayoutParameters = vLp;
            ctaRow.AddView(vanillaBtn);
        }
        else
        {
            var setupBtn = UiKit.PrimaryButton(activity, theme, "Run Guided Setup", () => activity.OpenSetupWizard());
            setupBtn.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            ctaRow.AddView(setupBtn);

            if (status.HasCinderboxData)
            {
                var importBtn = UiKit.SecondaryButton(activity, theme, "Import from Cinderbox", () => activity.PromptImportFromCinderbox());
                var iLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
                iLp.LeftMargin = UiKit.Dp(activity, 10);
                importBtn.LayoutParameters = iLp;
                ctaRow.AddView(importBtn);
            }
        }
        hero.AddView(ctaRow);
        root.AddView(hero);

        // 3. Setup Health & Readiness Card
        root.AddView(UiKit.SectionHeader(activity, theme, "Installation Status"));
        var healthCard = UiKit.Card(activity, theme, 16);
        healthCard.AddView(StatusRow(activity, theme, "PC Stardew Valley Files",
            status.HasGameFiles ? AppPaths.GameFiles : "Download via Steam or import from Cinderbox / microSD",
            status.HasGameFiles, status.HasGameFiles ? null : "Get Files", () => activity.OpenSteamGameDownloadFlow()));
        healthCard.AddView(UiKit.Divider(activity, theme));
        healthCard.AddView(StatusRow(activity, theme, "SMAPI Modding Runtime",
            status.HasSmapi ? $"v{ConfigManager.Current.InstalledSmapiVersion} ready in smapi-internal/" : "Not extracted yet",
            status.HasSmapi, status.HasSmapi ? null : "Extract", () => activity.RunCoreExtraction(force: true)));
        healthCard.AddView(UiKit.Divider(activity, theme));
        healthCard.AddView(StatusRow(activity, theme, "Essential Controls & Touch Fixes Pack",
            status.HasEssentialPack ? $"Installed ({ConfigManager.Current.InstalledPackVersion}) — CinderTap, LetMeRemap, SoManyMods, Essentials" : "Required for touch, tap-to-move, remapping & mobile UI fixes",
            status.HasEssentialPack, status.HasEssentialPack ? "Reinstall" : "Install Pack", () => activity.RunInstallEssentialPack()));
        healthCard.AddView(UiKit.Divider(activity, theme));
        healthCard.AddView(StatusRow(activity, theme, "Valley Duo Dual-Screen Companion Mod",
            status.HasValleyDuoMod ? $"Bundled v{ConfigManager.Current.InstalledValleyDuoModVersion} installed in Mods/ValleyDuo/" : "Missing — tap to restore bundled mod",
            status.HasValleyDuoMod, "Configure", () => activity.NavigateToTab(2)));
        root.AddView(healthCard);

        // 4. Quick Telemetry & Actions
        root.AddView(UiKit.SectionHeader(activity, theme, "Quick Actions"));
        var actionsRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var aLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        aLp.BottomMargin = UiKit.Dp(activity, 12);
        actionsRow.LayoutParameters = aLp;

        actionsRow.AddView(QuickTile(activity, theme, "Mods",
            updatesReady > 0 ? $"{activeMods} active • {updatesReady} update(s)" : $"{activeMods} active / {mods.Count} total",
            () => activity.NavigateToTab(1)));
        actionsRow.AddView(QuickTile(activity, theme, "Saves & Cloud",
            $"{saves.Count} local • {(SteamCloudSyncService.HasSavedSteamSession ? "Steam linked" : "Sign in to sync")}",
            () => activity.NavigateToTab(3)));
        actionsRow.AddView(QuickTile(activity, theme, "SMAPI Log",
            logSummary.Exists ? $"{logSummary.ErrorCount} err • {logSummary.WarningCount} warn" : "No log yet",
            () => activity.NavigateToTab(3, openLogsSubTab: true)));
        root.AddView(actionsRow);

        // 5. Featured Mod Highlight
        if (highlight != null)
        {
            root.AddView(UiKit.SectionHeader(activity, theme, "Community Mod Highlight"));
            var hlCard = UiKit.Card(activity, theme, 16);
            hlCard.AddView(UiKit.TitleText(activity, theme, highlight.Name, 16f));
            var auth = UiKit.BodyText(activity, theme, $"by {highlight.Author}", 12f, muted: true);
            auth.SetPadding(0, UiKit.Dp(activity, 2), 0, UiKit.Dp(activity, 6));
            hlCard.AddView(auth);
            hlCard.AddView(UiKit.BodyText(activity, theme, highlight.Description, 13.5f));
            var openBtn = UiKit.SecondaryButton(activity, theme, "View on Nexus Mods", () => activity.OpenExternalUrl(highlight.Url));
            var bLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            bLp.TopMargin = UiKit.Dp(activity, 10);
            openBtn.LayoutParameters = bLp;
            hlCard.AddView(openBtn);
            root.AddView(hlCard);
        }

        return scroll;
    }

    private static LinearLayout StatusRow(
        Context ctx,
        ValleyTheme theme,
        string title,
        string detail,
        bool ok,
        string? actionLabel,
        Action onAction)
    {
        var row = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(0, UiKit.Dp(ctx, 4), 0, UiKit.Dp(ctx, 4));

        var dot = new View(ctx);
        dot.Background = UiKit.RoundedBox(ok ? theme.Parse(theme.Success) : theme.Parse(theme.Warning), UiKit.Dp(ctx, 6));
        var dLp = new LinearLayout.LayoutParams(UiKit.Dp(ctx, 10), UiKit.Dp(ctx, 10));
        dLp.RightMargin = UiKit.Dp(ctx, 12);
        dot.LayoutParameters = dLp;
        row.AddView(dot);

        var col = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        col.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        col.AddView(UiKit.TitleText(ctx, theme, title, 14f));
        col.AddView(UiKit.BodyText(ctx, theme, detail, 12f));
        row.AddView(col);

        if (!string.IsNullOrEmpty(actionLabel))
        {
            var btn = UiKit.SecondaryButton(ctx, theme, actionLabel, onAction);
            var bLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            bLp.LeftMargin = UiKit.Dp(ctx, 8);
            btn.LayoutParameters = bLp;
            row.AddView(btn);
        }

        return row;
    }

    private static LinearLayout QuickTile(Context ctx, ValleyTheme theme, string title, string sub, Action onClick)
    {
        var tile = new LinearLayout(ctx)
        {
            Orientation = Orientation.Vertical,
            Focusable = true,
            Clickable = true
        };
        int p = UiKit.Dp(ctx, 12);
        tile.SetPadding(p, p, p, p);
        tile.Background = UiKit.RippleRoundedBox(
            theme.Parse(theme.Surface),
            Color.Argb(40, 223, 152, 65),
            UiKit.Dp(ctx, 12),
            theme.Parse(theme.Border),
            Math.Max(1, UiKit.Dp(ctx, 1)));
        var lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        lp.RightMargin = UiKit.Dp(ctx, 8);
        tile.LayoutParameters = lp;
        tile.AddView(UiKit.TitleText(ctx, theme, title, 14f));
        var subTv = UiKit.BodyText(ctx, theme, sub, 11.5f);
        subTv.SetPadding(0, UiKit.Dp(ctx, 4), 0, 0);
        tile.AddView(subTv);
        tile.Click += (_, _) => onClick();
        return tile;
    }

    public static bool DetectSecondaryDisplay(Context ctx)
    {
        try
        {
            var dm = ctx.GetSystemService(Context.DisplayService) as DisplayManager;
            var pres = dm?.GetDisplays(DisplayManager.DisplayCategoryPresentation);
            if (pres != null && pres.Length > 0) return true;
            var all = dm?.GetDisplays();
            return all != null && all.Length > 1;
        }
        catch { return false; }
    }
}
