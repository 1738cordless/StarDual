using System;
using System.Linq;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Hardware.Display;
using Android.Views;
using Android.Widget;
using ValleyDuo.Services;
using Orientation = Android.Widget.Orientation;

namespace ValleyDuo.UI;

/// <summary>
/// Overhauled Console-Grade Play / Home screen:
/// - Clean full-bleed Hero Banner displaying scraped SteamGridDB background artwork
/// - Tastefully centered Marquee Logo in the middle (not too big)
/// - Elevated Play button anchored bottom-left right over the hero background
/// - Minimal status tiles & setup checklist cleanly below with staggered rise-up animation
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
        bool isLandscape = activity.Resources?.Configuration?.Orientation == Android.Content.Res.Orientation.Landscape;

        // 1. In-App Update Banner (if newer release exists on 1738cordless/StarDual)
        if (pendingAppUpdate != null && pendingAppUpdate.IsUpdateAvailable)
        {
            var banner = UiKit.Card(activity, theme, 14, elevated: true);
            var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);

            var txtCol = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            txtCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            txtCol.AddView(UiKit.TitleText(activity, theme, $"Valley Duo {pendingAppUpdate.LatestVersion} Available", 14.5f));
            txtCol.AddView(UiKit.BodyText(activity, theme, $"Installed: {pendingAppUpdate.CurrentVersion}  •  Verified package update", 12f));

            var updateBtn = UiKit.PrimaryButton(activity, theme, "Update Now", () => activity.PromptAndInstallAppUpdate(pendingAppUpdate));
            row.AddView(txtCol);
            row.AddView(updateBtn);
            banner.AddView(row);
            root.AddView(banner);
            UiKit.AnimateRiseUp(banner, 0, travelDp: 16f);
        }

        // 2. FULL-BLEED CONSOLE HERO BANNER (Background + Centered Marquee + Bottom-Left Play Button)
        int bannerHeight = UiKit.Dp(activity, isLandscape ? 255 : 275);
        var heroFrame = new FrameLayout(activity)
        {
            ClipToOutline = true
        };
        var heroOutline = UiKit.RoundedBox(theme.Parse(theme.Surface), UiKit.Dp(activity, 18), theme.Parse(theme.Border), Math.Max(1, UiKit.Dp(activity, 1)));
        heroFrame.Background = heroOutline;
        var heroLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, bannerHeight);
        heroLp.BottomMargin = UiKit.Dp(activity, 14);
        heroFrame.LayoutParameters = heroLp;

        // 2a. Background Layer: Scraped SteamGridDB Hero OR crisp dark valley fallback gradient
        var heroBmp = SteamGridDbService.LoadHeroBitmap();
        if (heroBmp != null)
        {
            var bgImg = new ImageView(activity);
            bgImg.SetScaleType(ImageView.ScaleType.CenterCrop);
            bgImg.SetImageBitmap(heroBmp);
            heroFrame.AddView(bgImg, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        }
        else
        {
            var fallbackBg = new View(activity);
            var grad = new GradientDrawable(GradientDrawable.Orientation.TlBr, new int[]
            {
                theme.Parse(theme.HeroGradientStart),
                theme.Parse(theme.Surface),
                theme.Parse(theme.HeroGradientEnd)
            });
            grad.SetCornerRadius(UiKit.Dp(activity, 18));
            fallbackBg.Background = grad;
            heroFrame.AddView(fallbackBg, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        }

        // 2b. Subtle cinematic bottom & left scrim so bottom-left Play button & centered marquee read razor-clean
        var scrim = new View(activity);
        scrim.Background = new GradientDrawable(GradientDrawable.Orientation.TopBottom, new int[]
        {
            Color.Argb(85, 0, 0, 0),
            Color.Argb(70, 0, 0, 0),
            Color.Argb(215, 0, 0, 0)
        });
        heroFrame.AddView(scrim, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        // 2c. Top-Left subtle status pills
        var topLeftRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        topLeftRow.SetGravity(GravityFlags.CenterVertical);
        topLeftRow.AddView(UiKit.Pill(
            activity,
            hasSecondScreen ? "DUAL SCREEN" : "SINGLE SCREEN",
            hasSecondScreen ? Color.Argb(220, 99, 184, 107) : Color.Argb(165, 16, 18, 24),
            hasSecondScreen ? Color.ParseColor("#08160A") : Color.ParseColor("#E8E2D8")));

        var smapiPill = UiKit.Pill(
            activity,
            $"SMAPI {ConfigManager.Current.InstalledSmapiVersion}",
            Color.Argb(165, 16, 18, 24),
            theme.Parse(theme.Primary));
        var spLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        spLp.LeftMargin = UiKit.Dp(activity, 6);
        smapiPill.LayoutParameters = spLp;
        topLeftRow.AddView(smapiPill);

        var tlLp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Start);
        tlLp.SetMargins(UiKit.Dp(activity, 16), UiKit.Dp(activity, 14), 0, 0);
        heroFrame.AddView(topLeftRow, tlLp);

        // 2d. Top-Right subtle SteamGridDB Artwork Scraper pill
        var artBtn = new TextView(activity)
        {
            Text = "Artwork",
            TextSize = 11.5f,
            Gravity = GravityFlags.Center,
            Clickable = true,
            Focusable = true
        };
        artBtn.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        artBtn.SetTextColor(Color.ParseColor("#F0ECE4"));
        artBtn.SetPadding(UiKit.Dp(activity, 12), UiKit.Dp(activity, 6), UiKit.Dp(activity, 12), UiKit.Dp(activity, 6));
        artBtn.Background = UiKit.RippleRoundedBox(Color.Argb(165, 14, 16, 22), Color.Argb(60, 255, 255, 255), UiKit.Dp(activity, 18), Color.Argb(90, 255, 255, 255), 1);
        artBtn.Click += (_, _) => activity.OpenSteamGridDbModal();
        var trLp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.End);
        trLp.SetMargins(0, UiKit.Dp(activity, 14), UiKit.Dp(activity, 16), 0);
        heroFrame.AddView(artBtn, trLp);

        // 2e. CENTERED MARQUEE (LOGO) — Cleanly centered, restrained size (NOT too big!)
        var marqueeBmp = SteamGridDbService.LoadMarqueeBitmap();
        if (marqueeBmp != null)
        {
            var marqueeImg = new ImageView(activity);
            marqueeImg.SetScaleType(ImageView.ScaleType.CenterInside);
            marqueeImg.SetImageBitmap(marqueeBmp);
            var mLp = new FrameLayout.LayoutParams(
                UiKit.Dp(activity, isLandscape ? 250 : 215),
                UiKit.Dp(activity, isLandscape ? 88 : 80),
                GravityFlags.Center);
            mLp.BottomMargin = UiKit.Dp(activity, 18); // subtle optical lift above bottom-left play bar
            heroFrame.AddView(marqueeImg, mLp);
        }
        else
        {
            var fallbackMarquee = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            fallbackMarquee.SetGravity(GravityFlags.Center);
            var titleTv = new TextView(activity)
            {
                Text = "STARDEW VALLEY",
                TextSize = isLandscape ? 23f : 20f,
                LetterSpacing = 0.14f,
                Gravity = GravityFlags.Center
            };
            titleTv.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
            titleTv.SetTextColor(Color.ParseColor("#FFF8EE"));
            titleTv.SetShadowLayer(8f, 0f, 3f, Color.Argb(180, 0, 0, 0));
            fallbackMarquee.AddView(titleTv);

            var subTv = new TextView(activity)
            {
                Text = "Desktop Edition  •  Valley Duo",
                TextSize = 11.5f,
                LetterSpacing = 0.06f,
                Gravity = GravityFlags.Center
            };
            subTv.SetTextColor(Color.ParseColor("#CCEDE4D4"));
            subTv.SetPadding(0, UiKit.Dp(activity, 4), 0, 0);
            fallbackMarquee.AddView(subTv);

            var fmLp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center);
            fmLp.BottomMargin = UiKit.Dp(activity, 18);
            heroFrame.AddView(fallbackMarquee, fmLp);
        }

        // 2f. BOTTOM-LEFT PLAY BUTTON ANCHORED RIGHT OVER THE BACKGROUND
        var bottomLeftBar = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        bottomLeftBar.SetGravity(GravityFlags.CenterVertical);

        if (status.IsReadyToPlay)
        {
            var playBtn = UiKit.PrimaryButton(activity, theme, "▶   Play", () => activity.LaunchGame(useSmapi: true));
            playBtn.TextSize = 15f;
            playBtn.SetPadding(UiKit.Dp(activity, 26), UiKit.Dp(activity, 12), UiKit.Dp(activity, 26), UiKit.Dp(activity, 12));
            playBtn.Elevation = UiKit.Dp(activity, 6);
            bottomLeftBar.AddView(playBtn);

            var vanillaBtn = new Button(activity)
            {
                Text = "Vanilla",
                TextSize = 12.5f,
                Focusable = true
            };
            vanillaBtn.SetAllCaps(false);
            vanillaBtn.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
            vanillaBtn.SetTextColor(Color.ParseColor("#F2ECE2"));
            vanillaBtn.SetPadding(UiKit.Dp(activity, 16), UiKit.Dp(activity, 10), UiKit.Dp(activity, 16), UiKit.Dp(activity, 10));
            vanillaBtn.Background = UiKit.RippleRoundedBox(Color.Argb(165, 16, 18, 24), Color.Argb(60, 255, 255, 255), UiKit.Dp(activity, 12), Color.Argb(90, 255, 255, 255), 1);
            vanillaBtn.Click += (_, _) => activity.LaunchGame(useSmapi: false);
            var vLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            vLp.LeftMargin = UiKit.Dp(activity, 8);
            vanillaBtn.LayoutParameters = vLp;
            bottomLeftBar.AddView(vanillaBtn);
        }
        else
        {
            var setupBtn = UiKit.PrimaryButton(activity, theme, "Complete Setup", () => activity.OpenSetupWizard());
            setupBtn.Elevation = UiKit.Dp(activity, 6);
            bottomLeftBar.AddView(setupBtn);

            if (status.HasCinderboxData)
            {
                var impBtn = UiKit.SecondaryButton(activity, theme, "Import Cinderbox", () => activity.PromptImportFromCinderbox());
                var iLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
                iLp.LeftMargin = UiKit.Dp(activity, 8);
                impBtn.LayoutParameters = iLp;
                bottomLeftBar.AddView(impBtn);
            }
        }

        var blLp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.Start);
        blLp.SetMargins(UiKit.Dp(activity, 16), 0, 0, UiKit.Dp(activity, 16));
        heroFrame.AddView(bottomLeftBar, blLp);

        // 2g. Subtle bottom-right live meta summary
        var metaTv = new TextView(activity)
        {
            Text = $"{activeMods} mods  •  {saves.Count} saves",
            TextSize = 11.5f
        };
        metaTv.SetTextColor(Color.ParseColor("#BBE8E2D8"));
        var brLp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.End);
        brLp.SetMargins(0, 0, UiKit.Dp(activity, 18), UiKit.Dp(activity, 20));
        heroFrame.AddView(metaTv, brLp);

        root.AddView(heroFrame);
        UiKit.AnimateRiseUp(heroFrame, 0, travelDp: 16f);

        // 3. Clean Quick Tiles Row (3 animated liftable console cards)
        var actionsRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var aLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        aLp.BottomMargin = UiKit.Dp(activity, 14);
        actionsRow.LayoutParameters = aLp;

        var t1 = QuickTile(activity, theme, "Mods",
            updatesReady > 0 ? $"{activeMods} active • {updatesReady} update(s)" : $"{activeMods} active / {mods.Count} total",
            () => activity.NavigateToTab(1));
        var t2 = QuickTile(activity, theme, "Saves & Cloud",
            $"{saves.Count} local • {(SteamAuthService.IsSignedIn ? SteamAuthService.SignedInAccount : "Sign in")}",
            () => activity.NavigateToTab(3));
        var t3 = QuickTile(activity, theme, "SMAPI Log",
            logSummary.Exists ? $"{logSummary.ErrorCount} err • {logSummary.WarningCount} warn" : "No log yet",
            () => activity.NavigateToTab(3, openLogsSubTab: true));
        ((LinearLayout.LayoutParams)t3.LayoutParameters!).RightMargin = 0;

        actionsRow.AddView(t1);
        actionsRow.AddView(t2);
        actionsRow.AddView(t3);
        root.AddView(actionsRow);
        UiKit.AnimateRiseUp(t1, 1);
        UiKit.AnimateRiseUp(t2, 2);
        UiKit.AnimateRiseUp(t3, 3);

        // 4. Compact Setup Health Card (only expands full checklist if something is missing, otherwise clean summary!)
        if (!status.IsReadyToPlay || !status.HasEssentialPack || !status.HasValleyDuoMod)
        {
            root.AddView(UiKit.SectionHeader(activity, theme, "Setup Checklist"));
            var healthCard = UiKit.Card(activity, theme, 16);
            healthCard.AddView(StatusRow(activity, theme, "PC Stardew Valley Files",
                status.HasGameFiles ? AppPaths.GameFiles : "Download via Steam or import from Cinderbox / microSD",
                status.HasGameFiles, status.HasGameFiles ? null : "Get Files", () => activity.OpenSteamGameDownloadFlow()));
            healthCard.AddView(UiKit.Divider(activity, theme));
            healthCard.AddView(StatusRow(activity, theme, "SMAPI Runtime",
                status.HasSmapi ? $"v{ConfigManager.Current.InstalledSmapiVersion} ready" : "Not extracted yet",
                status.HasSmapi, status.HasSmapi ? null : "Extract", () => activity.RunCoreExtraction(force: true)));
            healthCard.AddView(UiKit.Divider(activity, theme));
            healthCard.AddView(StatusRow(activity, theme, "Essential Controls & Fixes Pack",
                status.HasEssentialPack ? $"Installed ({ConfigManager.Current.InstalledPackVersion})" : "CinderTap, LetMeRemap, SoManyMods, Essentials",
                status.HasEssentialPack, status.HasEssentialPack ? null : "Install Pack", () => activity.RunInstallEssentialPack()));
            healthCard.AddView(UiKit.Divider(activity, theme));
            healthCard.AddView(StatusRow(activity, theme, "Valley Duo Companion Mod",
                status.HasValleyDuoMod ? "Bundled v1.4.0 active" : "Tap to restore",
                status.HasValleyDuoMod, "Configure", () => activity.NavigateToTab(2)));
            root.AddView(healthCard);
            UiKit.AnimateRiseUp(healthCard, 4);
        }

        // 5. Community Mod Highlight
        if (highlight != null)
        {
            root.AddView(UiKit.SectionHeader(activity, theme, "Community Highlight"));
            var hlCard = UiKit.Card(activity, theme, 16);
            UiKit.AttachInteractiveLift(hlCard, theme, radiusDp: 14f);
            hlCard.AddView(UiKit.TitleText(activity, theme, highlight.Name, 15.5f));
            var auth = UiKit.BodyText(activity, theme, $"by {highlight.Author}", 12f, muted: true);
            auth.SetPadding(0, UiKit.Dp(activity, 2), 0, UiKit.Dp(activity, 6));
            hlCard.AddView(auth);
            hlCard.AddView(UiKit.BodyText(activity, theme, highlight.Description, 13f));
            hlCard.Click += (_, _) => activity.OpenExternalUrl(highlight.Url);
            root.AddView(hlCard);
            UiKit.AnimateRiseUp(hlCard, 5);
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
        var dLp = new LinearLayout.LayoutParams(UiKit.Dp(ctx, 9), UiKit.Dp(ctx, 9));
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
        var tile = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        int p = UiKit.Dp(ctx, 13);
        tile.SetPadding(p, p, p, p);
        UiKit.AttachInteractiveLift(tile, theme, radiusDp: 13f);
        var lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        lp.RightMargin = UiKit.Dp(ctx, 10);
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
