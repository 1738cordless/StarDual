using System;
using System.Collections.Generic;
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
/// The home screen. The first page is only the artwork, the game's logo and Play. Scrolling down blurs the artwork
/// behind the second page, which has the four main places as cards and the rest as plain rows.
/// </summary>
public static class HomeView
{
    private const int MatchParent = ViewGroup.LayoutParams.MatchParent;
    private const int WrapContent = ViewGroup.LayoutParams.WrapContent;

    /// <summary>The home screen's root: the artwork, with the scrolling part on top.</summary>
    public sealed class Page : FrameLayout
    {
        public ScrollView Scroll { get; }

        public Page(Context ctx, ScrollView scroll) : base(ctx)
        {
            Scroll = scroll;
            Focusable = false;
            UiKit.DisableSystemFocusWash(this);
        }
    }

    public static View Build(
        MainActivity activity,
        ValleyTheme theme,
        ReleaseUpdateInfo? pendingAppUpdate,
        FeaturedModHighlight? highlight)
    {
        var home = HomeSnapshot.Latest;
        HomeSnapshot.Refresh(activity.OnHomeSnapshotChanged);

        var metrics = activity.Resources?.DisplayMetrics;
        int screenW = metrics?.WidthPixels ?? UiKit.Dp(activity, 768);
        int screenH = metrics?.HeightPixels ?? UiKit.Dp(activity, 432);
        bool wide = screenW > screenH;
        int side = UiKit.Dp(activity, 28);

        var scroll = UiKit.ScrollContainer(activity, theme, out var content, fullBleedTop: true);
        scroll.SetBackgroundColor(Color.Transparent);
        var root = new Page(activity, scroll);

        var art = Picture(activity, HomeArt.Picture(activity));
        root.AddView(art, new FrameLayout.LayoutParams(MatchParent, MatchParent));

        var blurred = new FrameLayout(activity) { Focusable = false };
        blurred.AddView(Picture(activity, HomeArt.Blurred(activity)), new FrameLayout.LayoutParams(MatchParent, MatchParent));
        var dim = new View(activity);
        dim.SetBackgroundColor(Faded(theme.Parse(theme.Background), theme.IsDark ? 0.66f : 0.80f));
        blurred.AddView(dim, new FrameLayout.LayoutParams(MatchParent, MatchParent));
        root.AddView(blurred, new FrameLayout.LayoutParams(MatchParent, MatchParent));

        root.AddView(scroll, new FrameLayout.LayoutParams(MatchParent, MatchParent));

        var first = BuildFirstPage(activity, theme, home, pendingAppUpdate, screenW, screenH, side);
        content.AddView(first, new LinearLayout.LayoutParams(MatchParent, screenH));
        var second = BuildSecondPage(activity, theme, home, highlight, wide, screenH, side);
        content.AddView(second, new LinearLayout.LayoutParams(MatchParent, WrapContent));

        UiMotion.AttachBackdrop(scroll, art, blurred, first, screenH, second);
        return root;
    }

    // ==================== First page ====================

    private static View BuildFirstPage(MainActivity activity, ValleyTheme theme, HomeSnapshot home, ReleaseUpdateInfo? update, int screenW, int screenH, int side)
    {
        int Dp(float v) => UiKit.Dp(activity, v);
        var page = new FrameLayout(activity) { Focusable = false };
        UiKit.DisableSystemFocusWash(page);
        page.SetClipChildren(false);

        // Just enough shade at the bottom to keep the text next to Play readable on bright artwork.
        var shade = new View(activity)
        {
            Background = new GradientDrawable(GradientDrawable.Orientation.TopBottom, new int[] { Color.Argb(0, 0, 0, 0), Color.Argb(110, 0, 0, 0) })
        };
        page.AddView(shade, new FrameLayout.LayoutParams(MatchParent, screenH * 2 / 5, GravityFlags.Bottom));

        // The logo
        View logo;
        FrameLayout.LayoutParams logoAt;
        if (SteamGridDbService.LoadMarqueeBitmap() is { } marquee)
        {
            var picture = new ImageView(activity) { ContentDescription = "Stardew Valley" };
            picture.SetScaleType(ImageView.ScaleType.FitCenter);
            picture.SetImageBitmap(marquee);
            logo = picture;
            logoAt = new FrameLayout.LayoutParams(Math.Min((int)(screenW * 0.72f), Dp(360)), Math.Min((int)(screenH * 0.36f), Dp(150)), GravityFlags.Center);
        }
        else
        {
            var title = new TextView(activity) { Text = "STARDEW VALLEY", TextSize = screenW > screenH ? 40f : 30f, LetterSpacing = 0.05f, Gravity = GravityFlags.Center };
            title.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
            title.SetTextColor(Color.ParseColor("#FFFBF4"));
            title.SetShadowLayer(Dp(3), 0f, Dp(2), Color.Argb(150, 0, 0, 0));
            logo = title;
            logoAt = new FrameLayout.LayoutParams(WrapContent, WrapContent, GravityFlags.Center);
        }
        logoAt.BottomMargin = Dp(34);
        page.AddView(logo, logoAt);
        UiKit.AnimateRiseUp(logo, 2, stepDelayMs: 40);

        // Play
        var actions = new LinearLayout(activity) { Orientation = Orientation.Horizontal, Focusable = false };
        UiKit.DisableSystemFocusWash(actions);
        actions.SetClipChildren(false);
        actions.SetGravity(GravityFlags.CenterVertical);
        Button main;
        View? second = null;
        if (home.IsReadyToPlay)
        {
            main = UiKit.PrimaryButton(activity, theme, "Play", () => activity.LaunchGame(useSmapi: true), icon: UiIconKind.Play, focusKey: "home:play", onArt: true);
            second = TextOnArt(activity, "Play without mods", () => activity.LaunchGame(useSmapi: false), "home:vanilla");
        }
        else
        {
            main = UiKit.PrimaryButton(activity, theme, "Finish setup", () => activity.OpenSetupWizard(), focusKey: "home:play", onArt: true);
            if (home.HasCinderboxData)
                second = TextOnArt(activity, "Import from Cinderbox", () => activity.PromptImportFromCinderbox(), "home:import_cb");
        }
        main.TextSize = 17f;
        main.SetPadding(Dp(26), Dp(13), Dp(32), Dp(13));
        UiMotion.StopsAt(main, null);
        actions.AddView(main);
        if (second != null)
        {
            UiMotion.StopsAt(second, null);
            actions.AddView(second, new LinearLayout.LayoutParams(WrapContent, WrapContent) { LeftMargin = Dp(10) });
        }
        page.AddView(actions, new FrameLayout.LayoutParams(WrapContent, WrapContent, GravityFlags.Bottom | GravityFlags.Start) { LeftMargin = side, BottomMargin = side });
        UiKit.AnimateRiseUp(actions, 4, stepDelayMs: 40);

        // Only while there is an update to get
        if (update != null)
        {
            var chip = TextOnArt(activity, $"Update to {update.LatestVersion}", () => activity.PromptAndInstallAppUpdate(update), "home:update");
            UiMotion.StopsAt(chip, null);
            page.AddView(chip, new FrameLayout.LayoutParams(WrapContent, WrapContent, GravityFlags.Bottom | GravityFlags.End) { RightMargin = side - Dp(14), BottomMargin = side });
        }
        return page;
    }

    /// <summary>A button that is only text until it has the focus.</summary>
    private static TextView TextOnArt(Context ctx, string text, Action onClick, string focusKey)
    {
        var button = new TextView(ctx) { Text = text, TextSize = 13.5f, Gravity = GravityFlags.Center, Focusable = true, Clickable = true };
        button.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        button.SetTextColor(Color.White);
        button.SetShadowLayer(UiKit.Dp(ctx, 3), 0f, UiKit.Dp(ctx, 1), Color.Argb(210, 0, 0, 0));
        button.SetPadding(UiKit.Dp(ctx, 14), 0, UiKit.Dp(ctx, 14), 0);
        button.SetMinimumHeight(UiKit.Dp(ctx, 46));
        button.Background = UiKit.FocusableStateBox(Color.Transparent, Color.Argb(150, 0, 0, 0), Color.Transparent, Color.White,
            UiKit.Dp(ctx, UiKit.Corner), 0, Math.Max(3, UiKit.Dp(ctx, 2f)), Color.Transparent);
        UiMotion.AttachPress(button);
        UiKit.DisableSystemFocusWash(button);
        UiKit.SetFocusKey(button, focusKey);
        button.Click += (_, _) => onClick();
        return button;
    }

    // ==================== Second page ====================

    private static LinearLayout BuildSecondPage(MainActivity activity, ValleyTheme theme, HomeSnapshot home, FeaturedModHighlight? highlight, bool wide, int screenH, int side)
    {
        int Dp(float v) => UiKit.Dp(activity, v);
        var page = new LinearLayout(activity) { Orientation = Orientation.Vertical, Focusable = false };
        UiKit.DisableSystemFocusWash(page);
        page.SetClipChildren(false);
        page.SetClipToPadding(false);
        page.SetPadding(side, Dp(28), side, Dp(20));
        page.SetMinimumHeight(screenH);

        var cards = new[]
        {
            Card(activity, theme, "hub:mods", UiIconKind.Mods, "Mods", ModsLine(home), () => activity.NavigateToTab(1, returnFocusKey: "hub:mods")),
            Card(activity, theme, "hub:dual", UiIconKind.DualScreen, "Dual Screen", DetectSecondaryDisplay(activity) ? "Second screen ready" : "No second screen",
                () => activity.NavigateToTab(2, returnFocusKey: "hub:dual")),
            Card(activity, theme, "hub:saves", UiIconKind.Saves, "Saves", home.FarmName == null ? "No farms yet" : home.FarmName,
                () => activity.NavigateToTab(3, openLogsSubTab: false, returnFocusKey: "hub:saves")),
            Card(activity, theme, "hub:settings", UiIconKind.Settings, "Settings", theme.Name, () => activity.NavigateToTab(4, returnFocusKey: "hub:settings"))
        };
        int columns = wide ? 4 : 2, gap = Dp(10);
        for (int i = 0; i < cards.Length; i += columns)
        {
            var line = UiKit.GridRow(activity, bottomMarginDp: 10);
            for (int c = 0; c < columns; c++)
            {
                UiMotion.StopsAt(cards[i + c], page);
                line.AddView(cards[i + c], new LinearLayout.LayoutParams(0, Dp(wide ? 164 : 140), 1f) { RightMargin = c < columns - 1 ? gap : 0 });
            }
            page.AddView(line);
        }

        // Lighter than usual, because these rows sit on a picture.
        var soft = UiKit.BlendColors(theme.Parse(theme.TextSecondary), theme.Parse(theme.TextPrimary), 0.5f);
        var warning = theme.Parse(theme.Warning);
        var rows = new List<View>();
        void Row(string key, UiIconKind icon, string title, string detail, Action onClick, Color? color = null)
            => rows.Add(UiKit.PlainRow(activity, theme, icon, title, detail, onClick, key, color ?? soft));

        // Whatever is still missing comes first.
        if (!home.HasGameFiles) Row("hub:files", UiIconKind.Download, "Game files", "Not here yet. Get them with Steam", () => activity.OpenSteamGameDownloadFlow(), warning);
        if (!home.HasSmapi) Row("hub:smapi", UiIconKind.Warning, "Mod loader", "Not installed yet. Install it now", () => activity.RunCoreExtraction(force: true), warning);
        if (!home.HasEssentialPack) Row("hub:pack", UiIconKind.Gamepad, "Controls", "Install the mods that make the game comfortable on a handheld", () => activity.RunInstallEssentialPack(), warning);
        if (!home.HasCompanionMod) Row("hub:companion", UiIconKind.DualScreen, "Second screen", "Its mod is missing. Restore it on the Dual Screen page", () => activity.NavigateToTab(2, returnFocusKey: "hub:companion"), warning);

        bool trouble = home.HasCrash || home.LogErrors > 0;
        Row("hub:logs", UiIconKind.Log, "Game log",
            home.HasCrash ? "The game closed by itself last time. See what happened" : !home.HasLog ? "Nothing yet. Play the game first"
                : home.LogErrors > 0 ? $"{Count(home.LogErrors, "error")} last time you played"
                : home.LogWarnings > 0 ? $"{Count(home.LogWarnings, "warning")} last time you played" : "No problems last time you played",
            () => activity.NavigateToTab(3, openLogsSubTab: true, returnFocusKey: "hub:logs"), trouble ? theme.Parse(theme.Danger) : null);
        Row("hub:steam", UiIconKind.Account, "Steam", SteamAuthService.IsSignedIn ? $"Linked as {SteamAuthService.SignedInAccount}" : "Sign in to download the game and sync saves",
            () => { if (SteamAuthService.IsSignedIn) activity.OpenSteamGameDownloadFlow(); else activity.OpenSteamSignInDialog(); });
        Row("hub:artwork", UiIconKind.Artwork, "Artwork", "Change the background and logo", () => activity.OpenSteamGridDbModal());
        if (highlight != null)
            Row("hub:highlight", UiIconKind.Star, "Mod to try", highlight.Name, () => activity.OpenExternalUrl(highlight.Url));

        for (int i = 0; i < rows.Count; i++)
        {
            if (i > 0) page.AddView(Line(activity, theme));
            UiMotion.StopsAt(rows[i], page);
            page.AddView(rows[i]);
        }
        return page;
    }

    private static View Line(Context ctx, ValleyTheme theme)
    {
        var line = UiKit.RowDivider(ctx, theme);
        line.SetBackgroundColor(Faded(theme.Parse(theme.TextPrimary), 0.15f));
        return line;
    }

    private static string ModsLine(HomeSnapshot home)
    {
        if (home.ModsInstalled == 0) return "None yet";
        string on = home.ModsOn == home.ModsInstalled ? $"{home.ModsOn} on" : $"{home.ModsOn} of {home.ModsInstalled} on";
        return home.ModUpdates > 0 ? $"{on}, {Count(home.ModUpdates, "update")}" : on;
    }

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";

    private static LinearLayout Card(Context ctx, ValleyTheme theme, string key, UiIconKind icon, string title, string detail, Action onClick)
    {
        var card = new LinearLayout(ctx) { Orientation = Orientation.Vertical, DescendantFocusability = DescendantFocusability.BlockDescendants };
        int pad = UiKit.Dp(ctx, 16);
        card.SetPadding(pad, pad, pad, pad);
        card.SetClipToPadding(false); // The icon hops into the padding.
        UiKit.AttachInteractiveLift(card, theme);
        // The artwork shows through a little.
        card.Background = UiKit.FocusableStateBox(Faded(theme.Parse(theme.Surface), 0.74f), Faded(UiKit.FocusedFill(theme), 0.94f), Color.Transparent,
            theme.Parse(theme.Primary), UiKit.Dp(ctx, UiKit.Corner), 0, Math.Max(3, UiKit.Dp(ctx, 2f)), Color.Transparent);
        UiKit.SetFocusKey(card, key);

        var picture = UiKit.Icon(ctx, icon, theme.Parse(theme.TextPrimary), 32);
        UiMotion.AttachFocusHop(card, picture);
        card.AddView(picture);
        card.AddView(new View(ctx), new LinearLayout.LayoutParams(MatchParent, 0, 1f));
        card.AddView(OneLine(UiKit.TitleText(ctx, theme, title, 17f)));
        var line = OneLine(UiKit.BodyText(ctx, theme, detail, 12.5f));
        line.SetTextColor(UiKit.BlendColors(theme.Parse(theme.TextSecondary), theme.Parse(theme.TextPrimary), 0.4f));
        line.SetPadding(0, UiKit.Dp(ctx, 2), 0, 0);
        card.AddView(line);

        card.ContentDescription = $"{title}, {detail}";
        card.Click += (_, _) => onClick();
        return card;
    }

    private static ImageView Picture(Context ctx, Drawable picture)
    {
        var view = new ImageView(ctx);
        view.SetScaleType(ImageView.ScaleType.CenterCrop);
        view.SetImageDrawable(picture);
        return view;
    }

    private static Color Faded(Color color, float strength) => Color.Argb((int)(255 * strength), color.R, color.G, color.B);

    private static TextView OneLine(TextView tv)
    {
        tv.SetSingleLine(true);
        tv.Ellipsize = TextUtils.TruncateAt.End;
        return tv;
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
