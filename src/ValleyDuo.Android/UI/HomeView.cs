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

        // 2. FULL-WIDTH HERO BANNER AT THE TOP
        int bannerHeight = UiKit.Dp(activity, isLandscape ? 270 : 285);
        var heroFrame = new FrameLayout(activity) { ClipToOutline = true };
        heroFrame.SetClipChildren(false);
        heroFrame.Background = UiKit.RoundedBox(theme.Parse(theme.Surface), UiKit.Dp(activity, 20), theme.Parse(theme.Border), Math.Max(2, UiKit.Dp(activity, 1)));
        var heroLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, bannerHeight);
        heroLp.BottomMargin = UiKit.Dp(activity, 16);
        heroFrame.LayoutParameters = heroLp;

        // 2a. Background: Scraped SteamGridDB Hero OR refined midnight gradient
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

        // 2b. Clean cinematic gradient scrim
        var scrim = new View(activity);
        scrim.Background = new GradientDrawable(GradientDrawable.Orientation.TopBottom, new int[]
        {
            Color.Argb(90, 0, 0, 0),
            Color.Argb(65, 0, 0, 0),
            Color.Argb(220, 0, 0, 0)
        });
        heroFrame.AddView(scrim, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        // 2c. Top-Left subtle brand mark & status pills
        var topLeftRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        topLeftRow.SetGravity(GravityFlags.CenterVertical);

        var brandIcon = new ImageView(activity);
        brandIcon.SetImageResource(Resource.Mipmap.ic_launcher_round);
        var biLp = new LinearLayout.LayoutParams(UiKit.Dp(activity, 26), UiKit.Dp(activity, 26));
        biLp.RightMargin = UiKit.Dp(activity, 8);
        brandIcon.LayoutParameters = biLp;
        topLeftRow.AddView(brandIcon);

        topLeftRow.AddView(UiKit.Pill(
            activity,
            hasSecondScreen ? "DUAL SCREEN" : "SINGLE SCREEN",
            hasSecondScreen ? Color.Argb(225, 99, 201, 120) : Color.Argb(170, 14, 16, 22),
            hasSecondScreen ? Color.ParseColor("#07180B") : Color.ParseColor("#EAE4DA")));

        var smapiPill = UiKit.Pill(
            activity,
            $"SMAPI {ConfigManager.Current.InstalledSmapiVersion}",
            Color.Argb(170, 14, 16, 22),
            theme.Parse(theme.Primary));
        var spLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        spLp.LeftMargin = UiKit.Dp(activity, 6);
        smapiPill.LayoutParameters = spLp;
        topLeftRow.AddView(smapiPill);

        var tlLp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Start);
        tlLp.SetMargins(UiKit.Dp(activity, 16), UiKit.Dp(activity, 14), 0, 0);
        heroFrame.AddView(topLeftRow, tlLp);

        // 2d. Top-Right clean glass chips (Artwork + Settings)
        var topRightRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        topRightRow.SetClipChildren(false);
        topRightRow.SetClipToPadding(false);

        var artChip = UiKit.IconChipButton(activity, theme, UiIconKind.Artwork, "Artwork", () => activity.OpenSteamGridDbModal(), overlayGlass: true, focusKey: "home:artwork");
        topRightRow.AddView(artChip);

        var cfgChip = UiKit.IconChipButton(activity, theme, UiIconKind.Settings, null, () => activity.NavigateToTab(4, returnFocusKey: "home:settings_chip"), overlayGlass: true, focusKey: "home:settings_chip");
        var ccLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        ccLp.LeftMargin = UiKit.Dp(activity, 8);
        cfgChip.LayoutParameters = ccLp;
        topRightRow.AddView(cfgChip);

        var trLp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.End);
        trLp.SetMargins(0, UiKit.Dp(activity, 14), UiKit.Dp(activity, 16), 0);
        heroFrame.AddView(topRightRow, trLp);

        // 2e. CENTERED MARQUEE LOGO (Restrained size, crisp optical centering)
        var marqueeBmp = SteamGridDbService.LoadMarqueeBitmap();
        if (marqueeBmp != null)
        {
            var marqueeImg = new ImageView(activity);
            marqueeImg.SetScaleType(ImageView.ScaleType.CenterInside);
            marqueeImg.SetImageBitmap(marqueeBmp);
            var mLp = new FrameLayout.LayoutParams(
                UiKit.Dp(activity, isLandscape ? 255 : 215),
                UiKit.Dp(activity, isLandscape ? 90 : 80),
                GravityFlags.Center);
            mLp.BottomMargin = UiKit.Dp(activity, 20);
            heroFrame.AddView(marqueeImg, mLp);
        }
        else
        {
            var fallbackMarquee = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            fallbackMarquee.SetGravity(GravityFlags.Center);
            var titleTv = new TextView(activity)
            {
                Text = "STARDEW VALLEY",
                TextSize = isLandscape ? 24f : 20f,
                LetterSpacing = 0.14f,
                Gravity = GravityFlags.Center
            };
            titleTv.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
            titleTv.SetTextColor(Color.ParseColor("#FFF8EE"));
            titleTv.SetShadowLayer(10f, 0f, 3f, Color.Argb(180, 0, 0, 0));
            fallbackMarquee.AddView(titleTv);

            var subTv = new TextView(activity)
            {
                Text = $"Valley Duo  v{AppUpdaterService.GetInstalledAppVersion(activity)}",
                TextSize = 11.5f,
                LetterSpacing = 0.08f,
                Gravity = GravityFlags.Center
            };
            subTv.SetTextColor(Color.ParseColor("#CCEDE4D4"));
            subTv.SetPadding(0, UiKit.Dp(activity, 4), 0, 0);
            fallbackMarquee.AddView(subTv);

            var fmLp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center);
            fmLp.BottomMargin = UiKit.Dp(activity, 20);
            heroFrame.AddView(fallbackMarquee, fmLp);
        }

        // 2f. BOTTOM-LEFT PLAY BUTTON ANCHORED DIRECTLY OVER THE BACKGROUND
        var bottomLeftBar = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        bottomLeftBar.SetClipChildren(false);
        bottomLeftBar.SetClipToPadding(false);
        bottomLeftBar.SetGravity(GravityFlags.CenterVertical);

        if (status.IsReadyToPlay)
        {
            var playBtn = UiKit.PrimaryButton(activity, theme, "Play", () => activity.LaunchGame(useSmapi: true), icon: UiIconKind.Play, focusKey: "home:play");
            playBtn.TextSize = 15f;
            playBtn.SetPadding(UiKit.Dp(activity, 26), UiKit.Dp(activity, 11), UiKit.Dp(activity, 28), UiKit.Dp(activity, 11));
            playBtn.Elevation = UiKit.Dp(activity, 6);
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
            setupBtn.Elevation = UiKit.Dp(activity, 6);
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
        blLp.SetMargins(UiKit.Dp(activity, 16), 0, 0, UiKit.Dp(activity, 16));
        heroFrame.AddView(bottomLeftBar, blLp);

        // 2g. Subtle bottom-right live meta summary
        var metaTv = new TextView(activity)
        {
            Text = $"{activeMods} active mods  •  {saves.Count} save{(saves.Count == 1 ? "" : "s")}",
            TextSize = 11.5f
        };
        metaTv.SetTextColor(Color.ParseColor("#C4EAE3D8"));
        var brLp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.End);
        brLp.SetMargins(0, 0, UiKit.Dp(activity, 18), UiKit.Dp(activity, 20));
        heroFrame.AddView(metaTv, brLp);

        root.AddView(heroFrame);
        UiKit.AnimateRiseUp(heroFrame, animIdx++, travelDp: 14f);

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
            var row = UiKit.GridRow(activity, bottomMarginDp: 6);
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
            var row = UiKit.GridRow(activity, bottomMarginDp: 6);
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
