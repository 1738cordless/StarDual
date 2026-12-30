using System;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using ValleyDuo.Services;
using Orientation = Android.Widget.Orientation;

namespace ValleyDuo.UI;

/// <summary>What one card shows: an installed mod, a mod from Nexus, or both when they are the same mod.</summary>
public sealed class ModEntry
{
    public InstalledModInfo? Installed { get; set; }
    public NexusModSummary? Nexus { get; set; }

    public string Name => Installed?.Name ?? Nexus?.Name ?? "";
    public string Author => Installed?.Author ?? Nexus?.Author ?? "";
    public int? NexusModId => Installed?.NexusModId ?? Nexus?.ModId;
    /// <summary>Stays the same when the list is loaded again, so the grid can keep its place.</summary>
    public string Key => Installed != null ? "i:" + Installed.FolderPath.Replace("/.", "/") : "n:" + Nexus?.ModId;
}

/// <summary>
/// A mod in the grid: its cover, with the name straight on the backdrop below it. Cards are reused while scrolling and
/// only their contents change. The outline is drawn on top of the cover, without fading, so fast movement leaves no trail.
/// </summary>
public sealed class ModCard : LinearLayout
{
    private const int TextHeightDp = 54;

    private readonly ValleyTheme _theme;
    private readonly ModImageView _cover;
    private readonly ImageView _placeholder;
    private readonly TextView _badge, _title, _detail, _downloads;
    private readonly ImageView _warning, _requirement;

    public ModEntry? Entry { get; private set; }
    /// <summary>The part with the picture, which grows into the banner when the mod opens.</summary>
    public FrameLayout Cover { get; }
    /// <summary>While the picture is on its way to or from the banner, it must not be here as well.</summary>
    public bool CoverHidden { set => Cover.Visibility = value ? ViewStates.Invisible : ViewStates.Visible; }

    /// <summary>The height of a card this wide, with a cover the shape of a screenshot.</summary>
    public static int HeightFor(Context ctx, int width) => width * 9 / 16 + UiKit.Dp(ctx, TextHeightDp);

    public Action<ModCard>? Opened { get; set; }
    public Action<ModCard>? Toggled { get; set; }

    public ModCard(Context ctx, ValleyTheme theme) : base(ctx)
    {
        _theme = theme;
        int Dp(float v) => UiKit.Dp(ctx, v);
        var primary = theme.Parse(theme.Primary);

        Orientation = Orientation.Vertical;
        DescendantFocusability = DescendantFocusability.BlockDescendants;
        Focusable = true;
        Clickable = true;
        UiKit.DisableSystemFocusWash(this);
        SetClipChildren(false);
        UiMotion.AttachPress(this);

        var ring = new StateListDrawable();
        ring.AddState(new[] { Android.Resource.Attribute.StatePressed }, UiKit.RoundedBox(Color.Argb(40, 255, 255, 255), Dp(UiKit.Corner), primary, Dp(2.5f)));
        ring.AddState(new[] { Android.Resource.Attribute.StateFocused }, UiKit.RoundedBox(Color.Transparent, Dp(UiKit.Corner), primary, Dp(2.5f)));
        ring.AddState(Array.Empty<int>(), new ColorDrawable(Color.Transparent));

        var top = Cover = new FrameLayout(ctx)
        {
            Background = UiKit.RoundedBox(UiKit.Glass(theme, 0.09f), Dp(UiKit.Corner)),
            ClipToOutline = true,
            DuplicateParentStateEnabled = true,
            Foreground = ring
        };
        AddView(top, new LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

        // For mods without a picture of their own
        _placeholder = UiKit.Icon(ctx, UiIconKind.Mods, UiKit.Glass(theme, 0.30f), 32);
        top.AddView(_placeholder, new FrameLayout.LayoutParams(Dp(32), Dp(32), GravityFlags.Center));

        _cover = new ModImageView(ctx);
        _cover.SetScaleType(ImageView.ScaleType.CenterCrop);
        // A turned-off mod's cover is see-through, so the icon behind it has to go.
        _cover.Loaded = (_, _) => _placeholder.Visibility = ViewStates.Invisible;
        top.AddView(_cover, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        _badge = UiKit.Pill(ctx, "", Color.Argb(215, 12, 14, 18), Color.White);
        var badgeLp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.End);
        badgeLp.SetMargins(0, Dp(8), Dp(8), 0);
        top.AddView(_badge, badgeLp);
        _badge.Click += (_, _) => { if (Entry?.Installed != null && Toggled != null) Toggled(this); else Opened?.Invoke(this); };

        var body = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        body.SetPadding(Dp(4), Dp(8), Dp(4), 0);
        AddView(body, new LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(TextHeightDp)));

        _title = UiKit.TitleText(ctx, theme, "", 14f);
        OneLine(_title);
        body.AddView(_title);

        var footer = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
        footer.SetGravity(GravityFlags.CenterVertical);
        footer.SetPadding(0, Dp(2), 0, 0);
        body.AddView(footer);

        ImageView Icon(UiIconKind kind, string colour)
        {
            var icon = new ImageView(ctx);
            icon.SetImageDrawable(UiIcons.Create(ctx, kind, theme.Parse(colour), 15));
            var lp = new LayoutParams(Dp(15), Dp(15)) { RightMargin = Dp(6) };
            footer.AddView(icon, lp);
            return icon;
        }
        _warning = Icon(UiIconKind.Warning, theme.Danger);
        _requirement = Icon(UiIconKind.Link, theme.TextSecondary);

        _detail = UiKit.BodyText(ctx, theme, "", 12f, muted: true);
        OneLine(_detail);
        footer.AddView(_detail, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        _downloads = UiKit.BodyText(ctx, theme, "", 12f);
        _downloads.SetSingleLine(true);
        _downloads.SetCompoundDrawables(UiIcons.Create(ctx, UiIconKind.Download, theme.Parse(theme.TextSecondary), 15), null, null, null);
        _downloads.CompoundDrawablePadding = Dp(4);
        _downloads.SetPadding(Dp(8), 0, 0, 0);
        footer.AddView(_downloads);

        Click += (_, _) => { if (Entry != null) Opened?.Invoke(this); };
    }

    private static void OneLine(TextView tv)
    {
        tv.SetSingleLine(true);
        tv.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
    }

    public void Bind(ModEntry? entry, int coverWidth)
    {
        Entry = entry;
        Alpha = 1f;
        var mod = entry?.Installed;
        var nexus = entry?.Nexus;
        bool off = mod is { IsEnabled: false };

        _title.Text = entry?.Name ?? "";
        _title.SetTextColor(_theme.Parse(off ? _theme.TextSecondary : _theme.TextPrimary));
        CoverHidden = false;
        _placeholder.Visibility = entry == null ? ViewStates.Invisible : ViewStates.Visible;
        _cover.Load(CoverUrl(nexus), coverWidth);
        _cover.ImageAlpha = off ? 90 : 255;

        bool isInstalledPage = mod != null && Toggled != null;
        _detail.Text = entry == null ? "" : isInstalledPage ? $"v{mod!.Version}  {entry.Author}" : nexus?.Category is { Length: > 0 } c ? c : entry.Author;
        _downloads.Text = nexus is { Downloads: > 0 } ? FormatCount(nexus.Downloads) : "";
        _downloads.Visibility = nexus is { Downloads: > 0 } ? ViewStates.Visible : ViewStates.Gone;

        _warning.Visibility = Problems(entry) ? ViewStates.Visible : ViewStates.Gone;
        bool needsMods = mod != null ? mod.Requirements.Count > 0 : nexus?.Requirements.Count > 0;
        bool unmet = mod is { IsEnabled: true } && mod.MissingDependencies.Count > 0;
        _requirement.Visibility = needsMods ? ViewStates.Visible : ViewStates.Gone;
        _requirement.Drawable?.SetColorFilter(new PorterDuffColorFilter(_theme.Parse(unmet ? _theme.Warning : _theme.TextSecondary), PorterDuff.Mode.SrcIn!));

        var (text, colour) = entry == null ? ("", _theme.TextMuted)
            : isInstalledPage && !string.IsNullOrEmpty(mod!.AvailableUpdateVersion) ? ("Update", _theme.Primary)
            : isInstalledPage ? (off ? "Off" : "On", off ? _theme.TextSecondary : _theme.Success)
            : mod != null ? ("Installed", _theme.Success)
            : ("", _theme.TextMuted);
        _badge.Text = text;
        _badge.Clickable = isInstalledPage;
        _badge.SetTextColor(_theme.IsDark ? _theme.Parse(colour) : Color.White);
        _badge.Visibility = text.Length > 0 ? ViewStates.Visible : ViewStates.Gone;

        ContentDescription = entry == null ? "Loading" : string.Join(", ", new[]
        {
            entry.Name, text,
            _warning.Visibility == ViewStates.Visible ? "won't work" : "",
            needsMods ? (unmet ? "a required mod is missing" : "needs other mods") : "",
            nexus is { Downloads: > 0 } ? $"{FormatCount(nexus.Downloads)} downloads" : ""
        }.Where(s => s.Length > 0));
    }

    public static string? CoverUrl(NexusModSummary? mod)
        => mod == null ? null : mod.ThumbnailUrl.Length > 0 ? mod.ThumbnailUrl : mod.PictureUrl;

    public static bool Problems(ModEntry? entry)
        => entry?.Installed != null ? entry.Installed.Problems.Count > 0
            : entry?.Nexus != null && Services.Mods.NexusCatalog.FindKnownProblem(entry.Nexus, ModManagerService.KnownStatuses) != null;

    public static string FormatCount(long n)
        => n >= 1_000_000 ? $"{n / 1_000_000.0:0.#}M" : n >= 1_000 ? $"{n / 1_000.0:0.#}k" : n.ToString();
}
