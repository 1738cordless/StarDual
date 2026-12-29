using System;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Hardware.Display;
using Android.Text;
using Android.Views;
using Android.Widget;
using ValleyDuo.Services;
using Orientation = Android.Widget.Orientation;

namespace ValleyDuo.UI;

/// <summary>
/// The home screen. The first screenful has all that's needed to play: the artwork, the latest farm, Play, and a dock
/// with the four main pages. Scrolling down shows the farm in detail, tools, and setup steps while any are left.
/// </summary>
public static class HomeView
{
    private const int MatchParent = ViewGroup.LayoutParams.MatchParent;
    private const int WrapContent = ViewGroup.LayoutParams.WrapContent;

    // One colour for each place in the app, muted to sit well on every theme.
    private static readonly Color ModsColor = Color.ParseColor("#86A97F");
    private static readonly Color DualScreenColor = Color.ParseColor("#7F9FC2");
    private static readonly Color SavesColor = Color.ParseColor("#CDAE72");
    private static readonly Color LogColor = Color.ParseColor("#C08C78");
    private static readonly Color SteamColor = Color.ParseColor("#7896B4");
    private static readonly Color ArtworkColor = Color.ParseColor("#AC90B8");

    private sealed record Tile(string Key, UiIconKind Icon, Color Accent, string Title, string Sub, Action Click, string? Badge = null, Color? BadgeColor = null, Color? SubColor = null);

    public static View Build(
        MainActivity activity,
        ValleyTheme theme,
        ReleaseUpdateInfo? pendingAppUpdate,
        FeaturedModHighlight? highlight)
    {
        var home = HomeSnapshot.Latest;
        HomeSnapshot.Refresh(activity.OnHomeSnapshotChanged);

        var scroll = UiKit.ScrollContainer(activity, theme, out var page, fullBleedTop: true);
        var metrics = activity.Resources?.DisplayMetrics;
        int screenW = metrics?.WidthPixels ?? UiKit.Dp(activity, 768);
        int screenH = metrics?.HeightPixels ?? UiKit.Dp(activity, 432);
        bool wide = screenW > screenH;
        int side = UiKit.Dp(activity, 24);
        int animIdx = 0;

        page.AddView(BuildBanner(activity, theme, home, pendingAppUpdate, scroll, screenH, wide, side, ref animIdx));

        var root = new LinearLayout(activity) { Orientation = Orientation.Vertical, Focusable = false };
        UiKit.DisableSystemFocusWash(root);
        root.SetClipChildren(false);
        root.SetClipToPadding(false);
        root.SetPadding(side, 0, side, 0);
        page.AddView(root, new LinearLayout.LayoutParams(MatchParent, WrapContent));

        // Setup steps come first while something is missing.
        if (!home.IsReadyToPlay || !home.HasEssentialPack || !home.HasCompanionMod)
        {
            root.AddView(UiKit.SectionHeader(activity, theme, "Finish setting up", topMarginDp: 6));
            var card = UiKit.Card(activity, theme, 16);
            card.AddView(StatusRow(activity, theme, "Stardew Valley game files",
                home.HasGameFiles ? "Ready" : "Download them with Steam, or import them from Cinderbox or a microSD card",
                home.HasGameFiles, home.HasGameFiles ? null : "Get Files", () => activity.OpenSteamGameDownloadFlow()));
            card.AddView(UiKit.Divider(activity, theme));
            card.AddView(StatusRow(activity, theme, "Mod loader (SMAPI)",
                home.HasSmapi ? $"Version {ConfigManager.Current.InstalledSmapiVersion} is ready" : "Not installed yet",
                home.HasSmapi, home.HasSmapi ? null : "Install", () => activity.RunCoreExtraction(force: true)));
            card.AddView(UiKit.Divider(activity, theme));
            card.AddView(StatusRow(activity, theme, "Controls and touch fixes",
                home.HasEssentialPack ? "Installed" : "A set of mods that makes the PC version comfortable on a handheld",
                home.HasEssentialPack, home.HasEssentialPack ? null : "Install", () => activity.RunInstallEssentialPack()));
            card.AddView(UiKit.Divider(activity, theme));
            card.AddView(StatusRow(activity, theme, "Dual-screen companion",
                home.HasCompanionMod ? $"Version {SetupService.BundledValleyDuoModVersion} is ready" : "Open the Dual Screen page to restore it",
                home.HasCompanionMod, "Open", () => activity.NavigateToTab(2)));
            root.AddView(card);
            UiKit.AnimateRiseUp(card, animIdx++);
        }

        if (home.FarmName != null)
        {
            root.AddView(UiKit.SectionHeader(activity, theme, "Latest farm", topMarginDp: 6));
            AddTileRows(activity, theme, root, 1, ref animIdx, new Tile("hub:farm", UiIconKind.Sprout, ModsColor, home.FarmName, home.FarmDetails ?? "",
                () => activity.NavigateToTab(3, openLogsSubTab: false, returnFocusKey: "hub:farm")));
        }

        root.AddView(UiKit.SectionHeader(activity, theme, "Tools", topMarginDp: 6));
        bool steam = SteamAuthService.IsSignedIn;
        AddTileRows(activity, theme, root, wide ? 3 : 1, ref animIdx,
            new Tile("hub:steam", UiIconKind.Account, SteamColor, "Steam",
                steam ? $"Linked as {SteamAuthService.SignedInAccount}" : "Sign in to download and sync",
                () => { if (SteamAuthService.IsSignedIn) activity.OpenSteamGameDownloadFlow(); else activity.OpenSteamSignInDialog(); }),
            new Tile("hub:artwork", UiIconKind.Artwork, ArtworkColor, "Artwork", "Change the banner and logo", () => activity.OpenSteamGridDbModal()),
            new Tile("hub:install", UiIconKind.Plus, ModsColor, "Install a mod file", "Pick a zip, 7z or rar", () => activity.PickLocalModArchive()));

        if (highlight != null)
        {
            root.AddView(UiKit.SectionHeader(activity, theme, "Popular with players", topMarginDp: 6));
            AddTileRows(activity, theme, root, 1, ref animIdx, new Tile("hub:highlight", UiIconKind.Sparkle, SavesColor, highlight.Name, highlight.Description,
                () => activity.OpenExternalUrl(highlight.Url)));
        }

        return scroll;
    }

    private static View BuildBanner(MainActivity activity, ValleyTheme theme, HomeSnapshot home, ReleaseUpdateInfo? update,
        ScrollView scroll, int screenH, bool wide, int side, ref int animIdx)
    {
        // A little shorter than the screen, so the next section shows that there is more below.
        int height = screenH - UiKit.Dp(activity, 28);
        var banner = new FrameLayout(activity) { Focusable = false };
        UiKit.DisableSystemFocusWash(banner);
        // The picture moves inside the banner while scrolling and must not spill out below it.
        banner.OutlineProvider = ViewOutlineProvider.Bounds;
        banner.ClipToOutline = true;
        banner.LayoutParameters = new LinearLayout.LayoutParams(MatchParent, WrapContent);
        banner.SetMinimumHeight(height);

        var artwork = SteamGridDbService.LoadHeroBitmap();
        var art = new ImageView(activity);
        art.SetScaleType(ImageView.ScaleType.CenterCrop);
        if (artwork != null) art.SetImageBitmap(artwork);
        else art.Background = new ValleySceneDrawable(theme.IsDark);
        banner.AddView(art, new FrameLayout.LayoutParams(MatchParent, height));

        // Shade for the text on the left, and a fade into the page at the bottom.
        var shade = new View(activity)
        {
            Background = new GradientDrawable(GradientDrawable.Orientation.LeftRight, new int[] { Color.Argb(150, 0, 0, 0), Color.Argb(40, 0, 0, 0), Color.Argb(0, 0, 0, 0) })
        };
        banner.AddView(shade, new FrameLayout.LayoutParams(MatchParent, height));
        var bg = theme.Parse(theme.Background);
        var fade = new View(activity)
        {
            Background = new GradientDrawable(GradientDrawable.Orientation.TopBottom, new int[] { Color.Argb(0, bg.R, bg.G, bg.B), Color.Argb(150, bg.R, bg.G, bg.B), bg })
        };
        banner.AddView(fade, new FrameLayout.LayoutParams(MatchParent, height / 2, GravityFlags.Bottom));

        var content = new LinearLayout(activity) { Orientation = Orientation.Vertical, Focusable = false };
        UiKit.DisableSystemFocusWash(content);
        content.SetClipChildren(false);
        content.SetClipToPadding(false);
        content.SetPadding(side, UiKit.Dp(activity, 14), side, UiKit.Dp(activity, 10));
        content.SetMinimumHeight(height);
        banner.AddView(content, new FrameLayout.LayoutParams(MatchParent, WrapContent));

        // Top: name, update, settings
        var top = Row(activity);
        var name = new TextView(activity) { Text = "Valley Duo", TextSize = 13f };
        name.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        name.SetTextColor(Color.ParseColor("#F5F2EC"));
        top.AddView(name, new LinearLayout.LayoutParams(0, WrapContent, 1f));
        if (update != null)
        {
            var chip = UiKit.IconChipButton(activity, theme, UiIconKind.Refresh, $"Update {update.LatestVersion} ready",
                () => activity.PromptAndInstallAppUpdate(update), overlayGlass: true, focusKey: "home:update");
            UiMotion.ScrollsToTop(chip);
            top.AddView(chip, new LinearLayout.LayoutParams(WrapContent, WrapContent) { RightMargin = UiKit.Dp(activity, 8) });
        }
        var settings = UiKit.IconChipButton(activity, theme, UiIconKind.Settings, "Settings",
            () => activity.NavigateToTab(4, returnFocusKey: "hub:settings"), overlayGlass: true, focusKey: "hub:settings");
        UiMotion.ScrollsToTop(settings);
        top.AddView(settings);
        content.AddView(top);
        content.AddView(new View(activity), new LinearLayout.LayoutParams(MatchParent, 0, 1f));

        // Logo and latest farm
        var logo = SteamGridDbService.LoadMarqueeBitmap();
        if (logo != null)
        {
            var img = new ImageView(activity);
            img.SetScaleType(ImageView.ScaleType.FitStart);
            img.SetImageBitmap(logo);
            int logoH = Math.Min(UiKit.Dp(activity, 104), (int)(screenH * 0.24f));
            content.AddView(img, new LinearLayout.LayoutParams(UiKit.Dp(activity, 270), logoH));
        }
        else
        {
            var title = new TextView(activity) { Text = "STARDEW VALLEY", TextSize = wide ? 34f : 28f, LetterSpacing = 0.02f };
            title.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
            title.SetTextColor(Color.ParseColor("#FFFBF4"));
            title.SetShadowLayer(12f, 0f, 3f, Color.Argb(170, 0, 0, 0));
            content.AddView(title);
        }

        var line = new TextView(activity)
        {
            Text = !home.IsReadyToPlay ? "A few steps left before you can play"
                : home.FarmName != null ? $"{home.FarmName}  •  {home.FarmDate}" : "Ready for a new farm",
            TextSize = 13f
        };
        line.SetTextColor(Color.ParseColor("#E9E4DA"));
        line.SetShadowLayer(8f, 0f, 1f, Color.Argb(200, 0, 0, 0));
        line.SetPadding(0, UiKit.Dp(activity, 5), 0, UiKit.Dp(activity, 12));
        content.AddView(line);

        // Play
        var actions = Row(activity);
        Button main;
        LinearLayout? second = null;
        if (home.IsReadyToPlay)
        {
            main = UiKit.PrimaryButton(activity, theme, "Play", () => activity.LaunchGame(useSmapi: true), icon: UiIconKind.Play, focusKey: "home:play");
            main.TextSize = 16f;
            main.SetPadding(UiKit.Dp(activity, 28), UiKit.Dp(activity, 12), UiKit.Dp(activity, 32), UiKit.Dp(activity, 12));
            second = UiKit.IconChipButton(activity, theme, UiIconKind.SplitStar, "Play without mods", () => activity.LaunchGame(useSmapi: false), overlayGlass: true, focusKey: "home:vanilla");
        }
        else
        {
            main = UiKit.PrimaryButton(activity, theme, "Finish setup", () => activity.OpenSetupWizard(), icon: UiIconKind.Sparkle, focusKey: "home:play");
            if (home.HasCinderboxData)
                second = UiKit.IconChipButton(activity, theme, UiIconKind.Folder, "Import from Cinderbox", () => activity.PromptImportFromCinderbox(), overlayGlass: true, focusKey: "home:import_cb");
        }
        UiMotion.ScrollsToTop(main);
        actions.AddView(main);
        if (second != null)
        {
            UiMotion.ScrollsToTop(second);
            actions.AddView(second, new LinearLayout.LayoutParams(WrapContent, WrapContent) { LeftMargin = UiKit.Dp(activity, 12) });
        }
        content.AddView(actions);
        content.AddView(new View(activity), new LinearLayout.LayoutParams(1, UiKit.Dp(activity, 18)));

        // Dock
        bool dual = DetectSecondaryDisplay(activity);
        bool trouble = home.HasCrash || home.LogErrors > 0;
        AddTileRows(activity, theme, content, wide ? 4 : 2, ref animIdx, onBanner: true, tiles: new[]
        {
            new Tile("hub:mods", UiIconKind.Mods, ModsColor, "Mods",
                home.ModsInstalled == 0 ? "None yet" : home.ModsOn == home.ModsInstalled ? $"{home.ModsOn} on" : $"{home.ModsOn} of {home.ModsInstalled} on",
                () => activity.NavigateToTab(1, returnFocusKey: "hub:mods"),
                home.ModUpdates > 0 ? $"{home.ModUpdates} new" : null, theme.Parse(theme.Success)),
            new Tile("hub:dual", UiIconKind.DualScreen, DualScreenColor, "Dual Screen",
                dual ? "Ready" : "One screen",
                () => activity.NavigateToTab(2, returnFocusKey: "hub:dual")),
            new Tile("hub:saves", UiIconKind.Saves, SavesColor, "Saves",
                home.Farms switch { 0 => "No farms yet", 1 => "1 farm", _ => $"{home.Farms} farms" },
                () => activity.NavigateToTab(3, openLogsSubTab: false, returnFocusKey: "hub:saves")),
            new Tile("hub:logs", UiIconKind.Log, LogColor, "Game Log",
                home.HasCrash ? "Crash report" : !home.HasLog ? "Not played yet" : home.LogErrors > 0 ? Count(home.LogErrors, "error")
                    : home.LogWarnings > 0 ? Count(home.LogWarnings, "warning") : "No problems",
                () => activity.NavigateToTab(3, openLogsSubTab: true, returnFocusKey: "hub:logs"),
                SubColor: trouble ? theme.Parse(theme.Danger) : null)
        });

        UiMotion.AttachBannerDepth(scroll, art, content, height);
        return banner;
    }

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";

    private static LinearLayout Row(Context ctx)
    {
        var row = new LinearLayout(ctx) { Orientation = Orientation.Horizontal, Focusable = false };
        UiKit.DisableSystemFocusWash(row);
        row.SetClipChildren(false);
        row.SetClipToPadding(false);
        row.SetGravity(GravityFlags.CenterVertical);
        return row;
    }

    private static void AddTileRows(Context ctx, ValleyTheme theme, LinearLayout parent, int columns, ref int animIdx, params Tile[] tiles)
        => AddTileRows(ctx, theme, parent, columns, ref animIdx, onBanner: false, tiles);

    private static void AddTileRows(Context ctx, ValleyTheme theme, LinearLayout parent, int columns, ref int animIdx, bool onBanner, Tile[] tiles)
    {
        int gap = UiKit.Dp(ctx, 12);
        for (int i = 0; i < tiles.Length; i += columns)
        {
            var row = UiKit.GridRow(ctx, bottomMarginDp: 12);
            for (int c = 0; c < columns && i + c < tiles.Length; c++)
            {
                var view = BuildTile(ctx, theme, tiles[i + c]);
                if (onBanner) UiMotion.ScrollsToTop(view);
                row.AddView(view, new LinearLayout.LayoutParams(0, MatchParent, 1f) { RightMargin = c < columns - 1 ? gap : 0 });
                UiKit.AnimateRiseUp(view, animIdx++, stepDelayMs: 30);
            }
            parent.AddView(row);
        }
    }

    private static LinearLayout BuildTile(Context ctx, ValleyTheme theme, Tile tile)
    {
        var card = Row(ctx);
        int pad = UiKit.Dp(ctx, 12);
        card.SetPadding(pad, pad, pad, pad);
        card.DescendantFocusability = DescendantFocusability.BlockDescendants;
        UiKit.AttachInteractiveLift(card, theme, radiusDp: 16f);
        UiKit.SetFocusKey(card, tile.Key);

        var icon = UiKit.IconBadge(ctx, tile.Icon, tile.Accent, 40, 22);
        ((LinearLayout.LayoutParams)icon.LayoutParameters!).RightMargin = UiKit.Dp(ctx, 11);
        card.AddView(icon);
        UiMotion.AttachFocusPop(card, icon);

        var text = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        var heading = Row(ctx);
        var title = OneLine(UiKit.TitleText(ctx, theme, tile.Title, 14f));
        heading.AddView(title, new LinearLayout.LayoutParams(0, WrapContent, 1f));
        if (tile.Badge != null)
        {
            var badge = new TextView(ctx) { Text = tile.Badge, TextSize = 10.5f };
            badge.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
            badge.SetTextColor(tile.BadgeColor ?? tile.Accent);
            heading.AddView(badge, new LinearLayout.LayoutParams(WrapContent, WrapContent) { LeftMargin = UiKit.Dp(ctx, 8) });
        }
        text.AddView(heading);
        var sub = OneLine(UiKit.BodyText(ctx, theme, tile.Sub, 11.5f));
        sub.SetPadding(0, UiKit.Dp(ctx, 2), 0, 0);
        if (tile.SubColor.HasValue) sub.SetTextColor(tile.SubColor.Value);
        text.AddView(sub);
        card.AddView(text, new LinearLayout.LayoutParams(0, WrapContent, 1f));

        card.ContentDescription = $"{tile.Title}, {tile.Sub}";
        card.Click += (_, _) => tile.Click();
        return card;
    }

    private static TextView OneLine(TextView tv)
    {
        tv.SetSingleLine(true);
        tv.Ellipsize = TextUtils.TruncateAt.End;
        return tv;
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
