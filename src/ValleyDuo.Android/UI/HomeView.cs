using System;
using System.IO;
using System.Linq;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Hardware.Display;
using Android.Views;
using Android.Widget;
using ValleyDuo.Services;
using Orientation = Android.Widget.Orientation;
using Path = System.IO.Path;

namespace ValleyDuo.UI;

/// <summary>
/// Full-Width Console Home Dashboard (NO sidebar!):
/// - Full-bleed Hero Banner at the top: scraped SteamGridDB background, centered restrained Marquee,
///   bottom-left Play button right over the background, subtle top-right Artwork & Settings chips
/// - Scroll smoothly down into neatly organized, unclipped tiled console sections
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
        bool hasCrashLog = File.Exists(Path.Combine(AppPaths.Logs, "last-crash.txt"));
        bool isLandscape = activity.Resources?.Configuration?.Orientation == Android.Content.Res.Orientation.Landscape;
        int animIdx = 0;

        // 1. In-App Update Ribbon (only when a newer release exists on 1738cordless/StarDual)
        if (pendingAppUpdate != null && pendingAppUpdate.IsUpdateAvailable)
        {
            var banner = UiKit.Card(activity, theme, 14, elevated: true);
            var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            row.SetClipChildren(false);
            row.SetClipToPadding(false);
            row.SetGravity(GravityFlags.CenterVertical);

            var badge = UiKit.IconBadge(activity, UiIconKind.Refresh, theme.Parse(theme.Primary), 36, 18);
            ((LinearLayout.LayoutParams)badge.LayoutParameters!).RightMargin = UiKit.Dp(activity, 12);
            row.AddView(badge);

            var txtCol = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            txtCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            txtCol.AddView(UiKit.TitleText(activity, theme, $"Valley Duo v{pendingAppUpdate.LatestVersion} Ready", 14.5f));
            txtCol.AddView(UiKit.BodyText(activity, theme, $"Installed v{pendingAppUpdate.CurrentVersion}  •  Direct in-app install", 12f));

            var updateBtn = UiKit.PrimaryButton(activity, theme, "Update Now", () => activity.PromptAndInstallAppUpdate(pendingAppUpdate), focusKey: "home:update");
            row.AddView(txtCol);
            row.AddView(updateBtn);
            banner.AddView(row);
            root.AddView(banner);
            UiKit.AnimateRiseUp(banner, animIdx++, travelDp: 14f);
        }

        // 2. FULL-WIDTH IMMERSIVE HERO BANNER (Clean artwork + centered Marquee + bottom-left Play!)
        int bannerHeight = UiKit.Dp(activity, isLandscape ? 320 : 340);
        var heroFrame = new FrameLayout(activity)
        {
            ClipToOutline = true,
            Focusable = false,
            FocusableInTouchMode = false
        };
        UiKit.DisableSystemFocusWash(heroFrame);
        heroFrame.SetClipChildren(false);
        heroFrame.Background = UiKit.RoundedBox(
            theme.Parse(theme.Surface),
            UiKit.Dp(activity, 20),
            Color.Argb(theme.IsDark ? 36 : 50, 255, 255, 255),
            Math.Max(1, UiKit.Dp(activity, 0.85f)));
        var heroLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, bannerHeight);
        heroLp.BottomMargin = UiKit.Dp(activity, 18);
        heroFrame.LayoutParameters = heroLp;

        // 2a. Background: Scraped SteamGridDB Hero OR refined deep console gradient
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
            grad.SetCornerRadius(UiKit.Dp(activity, 20));
            fallbackBg.Background = grad;
            heroFrame.AddView(fallbackBg, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        }

        // 2b. Clean cinematic vignette (crystal-clear top so artwork shines, smooth fade at bottom behind Play)
        var scrim = new View(activity);
        scrim.Background = new GradientDrawable(GradientDrawable.Orientation.TopBottom, new int[]
        {
            Color.Argb(18, 0, 0, 0),
            Color.Argb(45, 0, 0, 0),
            Color.Argb(205, 0, 0, 0)
        });
        heroFrame.AddView(scrim, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        // 2c. CENTERED MARQUEE LOGO (Restrained, crisp optical centering over the full-bleed artwork)
        var marqueeBmp = SteamGridDbService.LoadMarqueeBitmap();
        if (marqueeBmp != null)
        {
            var marqueeImg = new ImageView(activity);
            marqueeImg.SetScaleType(ImageView.ScaleType.CenterInside);
            marqueeImg.SetImageBitmap(marqueeBmp);
            var mLp = new FrameLayout.LayoutParams(
                UiKit.Dp(activity, isLandscape ? 280 : 230),
                UiKit.Dp(activity, isLandscape ? 104 : 88),
                GravityFlags.Center);
            mLp.BottomMargin = UiKit.Dp(activity, 18);
            heroFrame.AddView(marqueeImg, mLp);
        }
        else
        {
            var fallbackMarquee = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            fallbackMarquee.SetGravity(GravityFlags.Center);
            var titleTv = new TextView(activity)
            {
                Text = "STARDEW VALLEY",
                TextSize = isLandscape ? 26f : 22f,
                LetterSpacing = 0.16f,
                Gravity = GravityFlags.Center
            };
            titleTv.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
            titleTv.SetTextColor(Color.ParseColor("#FFFBF4"));
            titleTv.SetShadowLayer(12f, 0f, 3f, Color.Argb(190, 0, 0, 0));
            fallbackMarquee.AddView(titleTv);

            var fmLp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center);
            fmLp.BottomMargin = UiKit.Dp(activity, 18);
            heroFrame.AddView(fallbackMarquee, fmLp);
        }

        // 2d. BOTTOM-LEFT PLAY BUTTON ANCHORED CLEANLY OVER THE BACKGROUND
        var bottomLeftBar = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        bottomLeftBar.SetClipChildren(false);
        bottomLeftBar.SetClipToPadding(false);
        bottomLeftBar.SetGravity(GravityFlags.CenterVertical);

        if (status.IsReadyToPlay)
        {
            var playBtn = UiKit.PrimaryButton(activity, theme, "Play", () => activity.LaunchGame(useSmapi: true), icon: UiIconKind.Play, focusKey: "home:play");
            playBtn.TextSize = 15.5f;
            playBtn.SetPadding(UiKit.Dp(activity, 28), UiKit.Dp(activity, 12), UiKit.Dp(activity, 30), UiKit.Dp(activity, 12));
            bottomLeftBar.AddView(playBtn);

            var vanillaBtn = UiKit.IconChipButton(activity, theme, UiIconKind.SplitStar, "Vanilla", () => activity.LaunchGame(useSmapi: false), overlayGlass: true, focusKey: "home:vanilla");
            var vLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            vLp.LeftMargin = UiKit.Dp(activity, 10);
            vanillaBtn.LayoutParameters = vLp;
            bottomLeftBar.AddView(vanillaBtn);
        }
        else
        {
            var setupBtn = UiKit.PrimaryButton(activity, theme, "Complete Setup", () => activity.OpenSetupWizard(), icon: UiIconKind.Sparkle, focusKey: "home:play");
            bottomLeftBar.AddView(setupBtn);

            if (status.HasCinderboxData)
            {
                var impBtn = UiKit.IconChipButton(activity, theme, UiIconKind.Folder, "Import Cinderbox", () => activity.PromptImportFromCinderbox(), overlayGlass: true, focusKey: "home:import_cb");
                var iLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
                iLp.LeftMargin = UiKit.Dp(activity, 10);
                impBtn.LayoutParameters = iLp;
                bottomLeftBar.AddView(impBtn);
            }
        }

        var blLp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.Start);
        blLp.SetMargins(UiKit.Dp(activity, 20), 0, 0, UiKit.Dp(activity, 20));
        heroFrame.AddView(bottomLeftBar, blLp);

        root.AddView(heroFrame);
        UiKit.AnimateRiseUp(heroFrame, animIdx++, travelDp: 12f);

        // 3. TILED SECTION 1 — LIBRARY & CONSOLE SECTIONS (Clean 4-across in landscape, 2x2 in portrait!)
        root.AddView(UiKit.SectionHeader(activity, theme, "Library & Companion", topMarginDp: 2));

        var primaryTiles = new (string Key, UiIconKind Icon, Color Accent, string Title, string Sub, string? Badge, Action Click)[]
        {
            ("hub:mods", UiIconKind.Mods, theme.Parse(theme.Primary), "Mods",
                updatesReady > 0 ? $"{activeMods} active • {updatesReady} update(s)" : $"{activeMods} active of {mods.Count}",
                updatesReady > 0 ? $"{updatesReady} UPD" : null,
                () => activity.NavigateToTab(1, returnFocusKey: "hub:mods")),

            ("hub:dual", UiIconKind.DualScreen, theme.Parse(theme.Secondary), "Dual Screen",
                hasSecondScreen ? "Display 2 ready • Companion v1.4" : "Standby • Companion v1.4",
                hasSecondScreen ? "READY" : null,
                () => activity.NavigateToTab(2, returnFocusKey: "hub:dual")),

            ("hub:saves", UiIconKind.Saves, theme.Parse(theme.Primary), "Saves & Cloud",
                $"{saves.Count} local • {(SteamAuthService.IsSignedIn ? SteamAuthService.SignedInAccount : "Link Steam")}",
                SteamAuthService.IsSignedIn ? "SYNC" : null,
                () => activity.NavigateToTab(3, openLogsSubTab: false, returnFocusKey: "hub:saves")),

            ("hub:settings", UiIconKind.Settings, theme.Parse(theme.TextSecondary), "Settings",
                $"{theme.Name} • v{AppUpdaterService.GetInstalledAppVersion(activity)}",
                null,
                () => activity.NavigateToTab(4, returnFocusKey: "hub:settings"))
        };

        int cols = isLandscape ? 4 : 2;
        for (int i = 0; i < primaryTiles.Length; i += cols)
        {
            var row = UiKit.GridRow(activity, bottomMarginDp: 12);
            for (int c = 0; c < cols; c++)
            {
                int idx = i + c;
                if (idx >= primaryTiles.Length) break;
                var item = primaryTiles[idx];
                var tile = BuildSectionTile(activity, theme, item.Key, item.Icon, item.Accent, item.Title, item.Sub, item.Badge, item.Click);
                var lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f);
                if (c < cols - 1) lp.RightMargin = UiKit.Dp(activity, 12);
                tile.LayoutParameters = lp;
                row.AddView(tile);
                UiKit.AnimateRiseUp(tile, animIdx++);
            }
            root.AddView(row);
        }

        // 4. TILED SECTION 2 — TOOLS & DIAGNOSTICS (Clean 3-across in landscape, 1-2 in portrait)
        root.AddView(UiKit.SectionHeader(activity, theme, "Tools & Diagnostics", topMarginDp: 8));

        var toolTiles = new (string Key, UiIconKind Icon, Color Accent, string Title, string Sub, string? Badge, Action Click)[]
        {
            ("hub:logs", UiIconKind.Log, hasCrashLog || logSummary.ErrorCount > 0 ? theme.Parse(theme.Danger) : theme.Parse(theme.TextSecondary),
                "SMAPI Log",
                hasCrashLog ? "Crash report available" : (logSummary.Exists ? $"{logSummary.ErrorCount} errors • {logSummary.WarningCount} warnings" : "No session log yet"),
                hasCrashLog ? "CRASH" : null,
                () => activity.NavigateToTab(3, openLogsSubTab: true, returnFocusKey: "hub:logs")),

            ("hub:artwork", UiIconKind.Artwork, theme.Parse(theme.Primary),
                "Artwork Scraper",
                SteamGridDbService.HasApiKey ? "SteamGridDB connected • Pick hero & marquee" : "Connect SteamGridDB token for banners",
                SteamGridDbService.HasHeroArtwork ? "CUSTOM" : null,
                () => activity.OpenSteamGridDbModal()),

            ("hub:steam", UiIconKind.Gamepad, SteamAuthService.IsSignedIn ? theme.Parse(theme.Secondary) : theme.Parse(theme.Primary),
                SteamAuthService.IsSignedIn ? $"Steam: {SteamAuthService.SignedInAccount}" : "Steam Account",
                SteamAuthService.IsSignedIn ? "Download / verify PC files or switch" : "Sign in via QR code or password",
                SteamAuthService.IsSignedIn ? "LINKED" : null,
                () => { if (SteamAuthService.IsSignedIn) activity.OpenSteamGameDownloadFlow(); else activity.OpenSteamSignInDialog(); })
        };

        int toolCols = isLandscape ? 3 : 1;
        for (int i = 0; i < toolTiles.Length; i += toolCols)
        {
            var row = UiKit.GridRow(activity, bottomMarginDp: 12);
            for (int c = 0; c < toolCols; c++)
            {
                int idx = i + c;
                if (idx >= toolTiles.Length) break;
                var item = toolTiles[idx];
                var tile = BuildCompactToolTile(activity, theme, item.Key, item.Icon, item.Accent, item.Title, item.Sub, item.Badge, item.Click);
                var lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f);
                if (c < toolCols - 1) lp.RightMargin = UiKit.Dp(activity, 12);
                tile.LayoutParameters = lp;
                row.AddView(tile);
                UiKit.AnimateRiseUp(tile, animIdx++);
            }
            root.AddView(row);
        }

        // 5. Compact Setup Checklist (only shown when something needs attention)
        if (!status.IsReadyToPlay || !status.HasEssentialPack || !status.HasValleyDuoMod)
        {
            root.AddView(UiKit.SectionHeader(activity, theme, "Setup Checklist", topMarginDp: 10));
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
            UiKit.AnimateRiseUp(healthCard, animIdx++);
        }

        // 6. Community Mod Highlight (in an unclipped row)
        if (highlight != null)
        {
            root.AddView(UiKit.SectionHeader(activity, theme, "Community Highlight", topMarginDp: 10));
            var hlRow = UiKit.GridRow(activity, bottomMarginDp: 6);
            var hlCard = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            int hp = UiKit.Dp(activity, 16);
            hlCard.SetPadding(hp, hp, hp, hp);
            UiKit.AttachInteractiveLift(hlCard, theme, radiusDp: 15f);
            UiKit.SetFocusKey(hlCard, "hub:highlight");
            hlCard.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            hlCard.AddView(UiKit.TitleText(activity, theme, highlight.Name, 15.5f));
            var auth = UiKit.BodyText(activity, theme, $"by {highlight.Author}", 12f, muted: true);
            auth.SetPadding(0, UiKit.Dp(activity, 2), 0, UiKit.Dp(activity, 6));
            hlCard.AddView(auth);
            hlCard.AddView(UiKit.BodyText(activity, theme, highlight.Description, 13f));
            hlCard.Click += (_, _) => activity.OpenExternalUrl(highlight.Url);
            hlRow.AddView(hlCard);
            root.AddView(hlRow);
            UiKit.AnimateRiseUp(hlCard, animIdx++);
        }

        return scroll;
    }

    private static LinearLayout BuildSectionTile(
        Context ctx,
        ValleyTheme theme,
        string focusKey,
        UiIconKind icon,
        Color accent,
        string title,
        string subtitle,
        string? badgeText,
        Action onClick)
    {
        var tile = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        int p = UiKit.Dp(ctx, 14);
        tile.SetPadding(p, p, p, p);
        UiKit.AttachInteractiveLift(tile, theme, radiusDp: 15f);
        UiKit.SetFocusKey(tile, focusKey);

        var top = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);
        top.AddView(UiKit.IconBadge(ctx, icon, accent, 38, 19));

        var spacer = new View(ctx);
        spacer.LayoutParameters = new LinearLayout.LayoutParams(0, 1, 1f);
        top.AddView(spacer);

        if (!string.IsNullOrEmpty(badgeText))
        {
            top.AddView(UiKit.Pill(ctx, badgeText, Color.Argb(45, accent.R, accent.G, accent.B), accent));
        }
        tile.AddView(top);

        var tTv = UiKit.TitleText(ctx, theme, title, 15f);
        tTv.SetPadding(0, UiKit.Dp(ctx, 12), 0, UiKit.Dp(ctx, 3));
        tile.AddView(tTv);

        var sTv = UiKit.BodyText(ctx, theme, subtitle, 12f);
        sTv.SetMaxLines(2);
        tile.AddView(sTv);

        tile.Click += (_, _) => onClick();
        return tile;
    }

    private static LinearLayout BuildCompactToolTile(
        Context ctx,
        ValleyTheme theme,
        string focusKey,
        UiIconKind icon,
        Color accent,
        string title,
        string subtitle,
        string? badgeText,
        Action onClick)
    {
        var tile = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
        tile.SetGravity(GravityFlags.CenterVertical);
        int p = UiKit.Dp(ctx, 13);
        tile.SetPadding(p, p, p, p);
        UiKit.AttachInteractiveLift(tile, theme, radiusDp: 14f);
        UiKit.SetFocusKey(tile, focusKey);

        var badge = UiKit.IconBadge(ctx, icon, accent, 36, 18);
        ((LinearLayout.LayoutParams)badge.LayoutParameters!).RightMargin = UiKit.Dp(ctx, 12);
        tile.AddView(badge);

        var col = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        col.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);

        var headRow = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
        headRow.SetGravity(GravityFlags.CenterVertical);
        var tTv = UiKit.TitleText(ctx, theme, title, 14f);
        tTv.SetSingleLine(true);
        tTv.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        tTv.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        headRow.AddView(tTv);
        if (!string.IsNullOrEmpty(badgeText))
            headRow.AddView(UiKit.Pill(ctx, badgeText, Color.Argb(45, accent.R, accent.G, accent.B), accent));
        col.AddView(headRow);

        var sTv = UiKit.BodyText(ctx, theme, subtitle, 11.5f);
        sTv.SetMaxLines(1);
        sTv.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        sTv.SetPadding(0, UiKit.Dp(ctx, 2), 0, 0);
        col.AddView(sTv);

        tile.AddView(col);
        tile.Click += (_, _) => onClick();
        return tile;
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
        row.SetClipChildren(false);
        row.SetClipToPadding(false);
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
