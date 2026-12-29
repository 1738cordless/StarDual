using System;
using System.Collections.Generic;
using Android.App;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using ValleyDuo.Services;
using Orientation = Android.Widget.Orientation;

namespace ValleyDuo.UI;

public sealed record ModalAction(string Label, Action OnClick, bool Primary = false, bool Danger = false, bool DismissOnClick = true);
public sealed record ActionMenuOption(string Title, string Subtitle, Action OnClick, bool Highlight = false, UiIconKind? Icon = null, bool Current = false);

/// <summary>
/// The launcher's shared look. Flat surfaces in the theme's colours, square-ish corners, one-colour icons straight on the
/// surface, and plain rows with thin lines between them. Cards are for main places only, and never sit inside each other.
/// The selected item gets a solid outline. Nothing fades between states, which would ghost on a fast OLED.
/// </summary>
public static class UiKit
{
    private const int FocusKeyTagId = 0x7F0A1234;

    /// <summary>The corner radius of every card, button and picture, in dp.</summary>
    public const float Corner = 4f;

    public static bool SuppressEntranceAnimations { get; set; }

    public static int Dp(Context ctx, float dp)
        => (int)Math.Round(dp * (ctx.Resources?.DisplayMetrics?.Density ?? 2.5f));

    public static void DisableSystemFocusWash(View v)
    {
        if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.O)
            v.DefaultFocusHighlightEnabled = false;
    }

    public static void DisableSystemFocusWashRecursive(View? root)
    {
        if (root == null) return;
        DisableSystemFocusWash(root);
        if (root is ViewGroup vg)
        {
            for (int i = 0; i < vg.ChildCount; i++)
                DisableSystemFocusWashRecursive(vg.GetChildAt(i));
        }
    }

    public static void SetFocusKey(View view, string key)
    {
        if (!string.IsNullOrEmpty(key))
            view.SetTag(FocusKeyTagId, key);
    }

    public static string? GetFocusKey(View? view)
    {
        try { return view?.GetTag(FocusKeyTagId)?.ToString(); }
        catch { return null; }
    }

    public static View? FindViewByFocusKey(View? root, string? key)
    {
        if (root == null || string.IsNullOrEmpty(key)) return null;
        if (string.Equals(GetFocusKey(root), key, StringComparison.Ordinal))
            return root;
        if (root is ViewGroup vg)
        {
            for (int i = 0; i < vg.ChildCount; i++)
            {
                var found = FindViewByFocusKey(vg.GetChildAt(i), key);
                if (found != null) return found;
            }
        }
        return null;
    }

    public static GradientDrawable RoundedBox(Color fill, float radiusPx, Color? stroke = null, int strokePx = 0)
    {
        var gd = new GradientDrawable();
        gd.SetColor(fill);
        gd.SetCornerRadius(radiusPx);
        if (stroke.HasValue && strokePx > 0)
            gd.SetStroke(strokePx, stroke.Value);
        return gd;
    }

    /// <summary>
    /// Pure, zero-fade, 120Hz-crisp StateListDrawable for console buttons & cards.
    /// Deliberately avoids RippleDrawable's slow-fading focus-background overlay (which causes
    /// visible outline/fill ghosting trails when stepping quickly across tiles on 120Hz OLEDs!).
    /// </summary>
    public static Drawable FocusableStateBox(
        Color normalFill,
        Color focusedFill,
        Color normalStroke,
        Color focusedStroke,
        float radiusPx,
        int normalStrokePx,
        int focusedStrokePx,
        Color rippleColor)
    {
        var sld = new StateListDrawable();
        sld.SetEnterFadeDuration(0);
        sld.SetExitFadeDuration(0);

        var pressedFill = BlendColors(focusedFill, focusedStroke, 0.18f);
        var pressedDrawable = RoundedBox(pressedFill, radiusPx, focusedStroke, focusedStrokePx);
        var focusedDrawable = RoundedBox(focusedFill, radiusPx, focusedStroke, focusedStrokePx);
        var normalDrawable = RoundedBox(normalFill, radiusPx, normalStroke, normalStrokePx);

        sld.AddState(new[] { Android.Resource.Attribute.StatePressed }, pressedDrawable);
        sld.AddState(new[] { Android.Resource.Attribute.StateFocused }, focusedDrawable);
        sld.AddState(new[] { Android.Resource.Attribute.StateSelected }, focusedDrawable);
        sld.AddState(Array.Empty<int>(), normalDrawable);
        return sld;
    }

    /// <summary>For filled buttons: with the focus, the outline sits outside the fill with a gap between them, because
    /// an outline right on a light fill can't be seen.</summary>
    public static Drawable SolidStateBox(Context ctx, Color fill, Color outline)
    {
        float radius = Dp(ctx, Corner);
        int line = Math.Max(3, Dp(ctx, 2f)), gap = line * 2;
        Drawable Ringed(Color inner)
        {
            var layers = new LayerDrawable(new Drawable[] { RoundedBox(Color.Transparent, radius + line, outline, line), RoundedBox(inner, radius * 0.6f) });
            layers.SetLayerInset(1, gap, gap, gap, gap);
            return layers;
        }
        var states = new StateListDrawable();
        states.AddState(new[] { Android.Resource.Attribute.StatePressed }, Ringed(BlendColors(fill, Color.Gray, 0.2f)));
        states.AddState(new[] { Android.Resource.Attribute.StateFocused }, Ringed(fill));
        states.AddState(Array.Empty<int>(), RoundedBox(fill, radius));
        return states;
    }

    public static Drawable RippleRoundedBox(Color fill, Color ripple, float radiusPx, Color? stroke = null, int strokePx = 0)
    {
        var content = RoundedBox(fill, radiusPx, stroke, strokePx);
        var mask = RoundedBox(Color.White, radiusPx);
        return new RippleDrawable(ColorStateList.ValueOf(ripple), content, mask);
    }

    public static void AnimateRiseUp(View view, int index, int stepDelayMs = 20, float travelDp = 14f)
    {
        if (SuppressEntranceAnimations)
        {
            view.Alpha = 1f;
            view.TranslationY = 0f;
            return;
        }
        int delay = Math.Min(index, 10) * stepDelayMs;
        view.Alpha = 0f;
        view.TranslationY = Dp(view.Context!, travelDp);
        view.Animate()
            ?.Alpha(1f)
            .TranslationY(0f)
            .SetStartDelay(delay)
            .SetDuration(260)
            .SetInterpolator(new PathInterpolator(0.2f, 0.9f, 0.25f, 1f))
            .Start();
    }

    /// <summary>Makes a view a flat card that can be picked: a lighter fill and a solid outline while it has the focus.</summary>
    public static void AttachInteractiveLift(View view, ValleyTheme theme, bool elevatedSurface = false, bool highlightedBorder = false)
    {
        var ctx = view.Context!;
        var primary = theme.Parse(theme.Primary);
        var fill = theme.Parse(elevatedSurface ? theme.SurfaceElevated : theme.Surface);
        view.Background = FocusableStateBox(
            fill, FocusedFill(theme),
            highlightedBorder ? theme.Parse(theme.TextMuted) : Color.Transparent, primary,
            Dp(ctx, Corner), highlightedBorder ? Math.Max(1, Dp(ctx, 1f)) : 0, Math.Max(3, Dp(ctx, 2f)),
            Color.Transparent);
        view.Focusable = true;
        view.Clickable = true;
        UiMotion.AttachPress(view);
        DisableSystemFocusWash(view);
    }

    public static Color FocusedFill(ValleyTheme theme)
        => BlendColors(theme.Parse(theme.SurfaceElevated), theme.Parse(theme.TextPrimary), theme.IsDark ? 0.08f : 0.04f);

    /// <summary>The fill of buttons that aren't the main one. Stands out from both kinds of surface.</summary>
    public static Color ButtonFill(ValleyTheme theme)
        => BlendColors(theme.Parse(theme.SurfaceElevated), theme.Parse(theme.TextPrimary), theme.IsDark ? 0.07f : 0.06f);

    public static Color BlendColors(Color baseColor, Color overlay, float ratio)
    {
        float inv = 1f - ratio;
        int r = (int)Math.Clamp(baseColor.R * inv + overlay.R * ratio, 0, 255);
        int g = (int)Math.Clamp(baseColor.G * inv + overlay.G * ratio, 0, 255);
        int b = (int)Math.Clamp(baseColor.B * inv + overlay.B * ratio, 0, 255);
        return Color.Argb(baseColor.A, r, g, b);
    }

    /// <summary>Clean unclipped horizontal row container for grid cards.</summary>
    public static LinearLayout GridRow(Context ctx, int bottomMarginDp = 10)
    {
        var row = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
        row.SetClipChildren(false);
        row.SetClipToPadding(false);
        row.Focusable = false;
        DisableSystemFocusWash(row);
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.BottomMargin = Dp(ctx, bottomMarginDp);
        row.LayoutParameters = lp;
        return row;
    }

    public static LinearLayout Card(Context ctx, ValleyTheme theme, int padDp = 16, bool elevated = false)
    {
        var card = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        card.SetClipChildren(false);
        card.SetClipToPadding(false);
        card.Focusable = false;
        DisableSystemFocusWash(card);
        int p = Dp(ctx, padDp);
        card.SetPadding(p, p, p, p);
        card.Background = RoundedBox(
            theme.Parse(elevated ? theme.SurfaceElevated : theme.Surface),
            Dp(ctx, Corner));
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.BottomMargin = Dp(ctx, 14);
        card.LayoutParameters = lp;
        return card;
    }

    public static TextView SectionHeader(Context ctx, ValleyTheme theme, string text, int topMarginDp = 10)
    {
        var tv = new TextView(ctx)
        {
            Text = text,
            TextSize = 14.5f
        };
        tv.SetTextColor(theme.Parse(theme.TextPrimary));
        tv.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.TopMargin = Dp(ctx, topMarginDp);
        lp.BottomMargin = Dp(ctx, 10);
        lp.LeftMargin = Dp(ctx, 2);
        tv.LayoutParameters = lp;
        return tv;
    }

    public static TextView TitleText(Context ctx, ValleyTheme theme, string text, float sp = 16f)
    {
        var tv = new TextView(ctx) { Text = text, TextSize = sp };
        tv.SetTextColor(theme.Parse(theme.TextPrimary));
        tv.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        return tv;
    }

    public static TextView BodyText(Context ctx, ValleyTheme theme, string text, float sp = 13f, bool muted = false)
    {
        var tv = new TextView(ctx) { Text = text, TextSize = sp };
        tv.SetTextColor(theme.Parse(muted ? theme.TextMuted : theme.TextSecondary));
        return tv;
    }

    /// <summary>A short label. Only for text on top of a picture; elsewhere use plain coloured text.</summary>
    public static TextView Pill(Context ctx, string text, Color bg, Color fg)
    {
        var tv = new TextView(ctx)
        {
            Text = text,
            TextSize = 10.5f,
            Gravity = GravityFlags.Center
        };
        tv.SetTextColor(fg);
        tv.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        tv.SetPadding(Dp(ctx, 7), Dp(ctx, 3), Dp(ctx, 7), Dp(ctx, 3));
        tv.Background = RoundedBox(bg, Dp(ctx, Corner * 0.75f));
        return tv;
    }

    /// <summary>An icon straight on the surface. 16, 32 and 48 dp come out sharpest.</summary>
    public static ImageView Icon(Context ctx, UiIconKind icon, Color color, float sizeDp = 32)
    {
        var view = new ImageView(ctx);
        view.SetImageDrawable(UiIcons.Create(ctx, icon, color, sizeDp));
        int size = Dp(ctx, sizeDp);
        view.LayoutParameters = new LinearLayout.LayoutParams(size, size);
        return view;
    }

    /// <summary>
    /// A plain row: icon, title, and text beside it (or below it with <paramref name="stacked"/>). Without
    /// <paramref name="onClick"/> it only shows something. Put a <see cref="RowDivider"/> between rows.
    /// </summary>
    public static LinearLayout PlainRow(
        Context ctx,
        ValleyTheme theme,
        UiIconKind? icon,
        string title,
        string? detail,
        Action? onClick = null,
        string? focusKey = null,
        Color? detailColor = null,
        bool stacked = false)
    {
        var row = new LinearLayout(ctx) { Orientation = Orientation.Horizontal, Focusable = false };
        DisableSystemFocusWash(row);
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetMinimumHeight(Dp(ctx, 52));
        row.SetPadding(Dp(ctx, 12), Dp(ctx, 8), Dp(ctx, 12), Dp(ctx, 8));

        if (icon.HasValue)
        {
            var picture = Icon(ctx, icon.Value, theme.Parse(theme.TextPrimary), 20);
            ((LinearLayout.LayoutParams)picture.LayoutParameters!).RightMargin = Dp(ctx, 14);
            row.AddView(picture);
        }

        var name = TitleText(ctx, theme, title, 14.5f);
        var info = BodyText(ctx, theme, detail ?? "", 12.5f);
        if (detailColor.HasValue) info.SetTextColor(detailColor.Value);
        if (stacked)
        {
            var text = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
            text.AddView(name);
            if (!string.IsNullOrWhiteSpace(detail)) text.AddView(info);
            row.AddView(text, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        }
        else
        {
            foreach (var line in new[] { name, info })
            {
                line.SetSingleLine(true);
                line.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            }
            row.AddView(name, new LinearLayout.LayoutParams(Dp(ctx, 132), ViewGroup.LayoutParams.WrapContent));
            row.AddView(info, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        }

        if (onClick != null)
        {
            row.DescendantFocusability = DescendantFocusability.BlockDescendants;
            row.Focusable = true;
            row.Clickable = true;
            row.Background = FocusableStateBox(
                Color.Transparent, FocusedFill(theme), Color.Transparent, theme.Parse(theme.Primary),
                Dp(ctx, Corner), 0, Math.Max(3, Dp(ctx, 2f)), Color.Transparent);
            row.ContentDescription = string.IsNullOrWhiteSpace(detail) ? title : $"{title}, {detail}";
            row.Click += (_, _) => onClick();
            if (!string.IsNullOrEmpty(focusKey)) SetFocusKey(row, focusKey);
        }
        return row;
    }

    /// <summary>The thin line between two plain rows.</summary>
    public static View RowDivider(Context ctx, ValleyTheme theme)
    {
        var line = new View(ctx);
        line.SetBackgroundColor(theme.Parse(theme.Border));
        line.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, Dp(ctx, 0.75f)))
        {
            LeftMargin = Dp(ctx, 12),
            RightMargin = Dp(ctx, 12)
        };
        return line;
    }

    public static Button PrimaryButton(
        Context ctx,
        ValleyTheme theme,
        string text,
        Action onClick,
        UiIconKind? icon = null,
        string? focusKey = null,
        bool onArt = false)
    {
        // On artwork, which can be dark in any theme, the light theme's near-black button would disappear.
        bool light = onArt && !theme.IsDark;
        var primary = theme.Parse(light ? theme.Surface : theme.Primary);
        var fg = theme.Parse(light ? theme.TextPrimary : theme.PrimaryText);
        var focusBorder = onArt || theme.IsDark ? Color.White : Color.ParseColor("#0F131A");

        var btn = new Button(ctx)
        {
            Text = text,
            TextSize = 13.5f,
            Focusable = true,
            Gravity = GravityFlags.Center
        };
        UiMotion.AttachPress(btn);
        DisableSystemFocusWash(btn);
        btn.SetAllCaps(false);
        btn.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        btn.SetTextColor(fg);
        btn.SetPadding(Dp(ctx, 18), Dp(ctx, 10), Dp(ctx, 18), Dp(ctx, 10));
        btn.SetMinimumHeight(Dp(ctx, 42));
        btn.Background = SolidStateBox(ctx, primary, focusBorder);

        if (icon.HasValue)
        {
            var d = UiIcons.Create(ctx, icon.Value, fg, 20);
            btn.SetCompoundDrawables(d, null, null, null);
            btn.CompoundDrawablePadding = Dp(ctx, 8);
        }

        if (!string.IsNullOrEmpty(focusKey)) SetFocusKey(btn, focusKey);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    public static Button SecondaryButton(
        Context ctx,
        ValleyTheme theme,
        string text,
        Action onClick,
        bool danger = false,
        UiIconKind? icon = null,
        string? focusKey = null)
    {
        var primary = theme.Parse(theme.Primary);
        var fg = danger ? theme.Parse(theme.Danger) : theme.Parse(theme.TextPrimary);
        var focusBorder = danger ? theme.Parse(theme.Danger) : primary;
        var fill = ButtonFill(theme);

        var btn = new Button(ctx)
        {
            Text = text,
            TextSize = 13f,
            Focusable = true,
            Gravity = GravityFlags.Center
        };
        UiMotion.AttachPress(btn);
        DisableSystemFocusWash(btn);
        btn.SetAllCaps(false);
        btn.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        btn.SetTextColor(fg);
        btn.SetPadding(Dp(ctx, 14), Dp(ctx, 9), Dp(ctx, 14), Dp(ctx, 9));
        btn.SetMinimumHeight(Dp(ctx, 40));
        btn.Background = FocusableStateBox(
            fill, FocusedFill(theme), Color.Transparent, focusBorder,
            Dp(ctx, Corner), 0, Math.Max(3, Dp(ctx, 2.0f)),
            Color.Argb(40, primary.R, primary.G, primary.B));

        if (icon.HasValue)
        {
            var d = UiIcons.Create(ctx, icon.Value, fg, 20);
            btn.SetCompoundDrawables(d, null, null, null);
            btn.CompoundDrawablePadding = Dp(ctx, 7);
        }

        if (!string.IsNullOrEmpty(focusKey)) SetFocusKey(btn, focusKey);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    public static LinearLayout IconChipButton(
        Context ctx,
        ValleyTheme theme,
        UiIconKind icon,
        string? label,
        Action onClick,
        bool overlayGlass = false,
        string? focusKey = null)
    {
        var primary = theme.Parse(theme.Primary);
        var fg = overlayGlass ? Color.ParseColor("#F5F2EC") : theme.Parse(theme.TextPrimary);
        var fill = overlayGlass ? Color.Argb(150, 0, 0, 0) : ButtonFill(theme);
        var outline = overlayGlass ? Color.White : primary;

        var pill = new LinearLayout(ctx)
        {
            Orientation = Orientation.Horizontal,
            Focusable = true,
            Clickable = true,
            DescendantFocusability = DescendantFocusability.BlockDescendants
        };
        UiMotion.AttachPress(pill);
        DisableSystemFocusWash(pill);
        pill.SetGravity(GravityFlags.Center);
        pill.SetPadding(Dp(ctx, 12), Dp(ctx, 7), Dp(ctx, string.IsNullOrEmpty(label) ? 12 : 14), Dp(ctx, 7));
        pill.Background = FocusableStateBox(
            fill, overlayGlass ? Color.Argb(205, 0, 0, 0) : FocusedFill(theme),
            Color.Transparent, outline,
            Dp(ctx, Corner), 0, Math.Max(3, Dp(ctx, 2.0f)),
            Color.Argb(50, 255, 255, 255));

        pill.AddView(Icon(ctx, icon, fg, 20));

        if (!string.IsNullOrEmpty(label))
        {
            var tv = new TextView(ctx) { Text = label, TextSize = 12f };
            tv.SetTextColor(fg);
            tv.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
            tv.SetPadding(Dp(ctx, 6), 0, 0, 0);
            pill.AddView(tv);
        }

        if (!string.IsNullOrEmpty(focusKey)) SetFocusKey(pill, focusKey);
        pill.Click += (_, _) => onClick();
        return pill;
    }

    public static void StyleSwitch(Switch sw, ValleyTheme theme)
    {
        var primary = theme.Parse(theme.Primary);
        var thumbOff = theme.Parse(theme.TextMuted);
        var trackOn = Color.Argb(130, primary.R, primary.G, primary.B);
        var trackOff = theme.Parse(theme.Border);

        var states = new int[][]
        {
            new[] { Android.Resource.Attribute.StateChecked },
            Array.Empty<int>()
        };
        sw.ThumbTintList = new ColorStateList(states, new int[] { primary.ToArgb(), thumbOff.ToArgb() });
        sw.TrackTintList = new ColorStateList(states, new int[] { trackOn.ToArgb(), trackOff.ToArgb() });
    }

    public static LinearLayout ToggleRow(
        Context ctx,
        ValleyTheme theme,
        string title,
        string subtitle,
        bool initial,
        Action<bool> onChanged,
        string? focusKey = null)
    {
        var primary = theme.Parse(theme.Primary);
        var row = new LinearLayout(ctx)
        {
            Orientation = Orientation.Horizontal,
            Focusable = true,
            Clickable = true,
            DescendantFocusability = DescendantFocusability.BlockDescendants
        };
        DisableSystemFocusWash(row);
        row.SetGravity(GravityFlags.CenterVertical);
        int hPad = Dp(ctx, 10);
        int vPad = Dp(ctx, 10);
        row.SetPadding(hPad, vPad, hPad, vPad);

        row.Background = FocusableStateBox(
            Color.Transparent, theme.Parse(theme.SurfaceElevated),
            Color.Transparent, primary,
            Dp(ctx, Corner), 0, Math.Max(4, Dp(ctx, 2f)),
            Color.Argb(40, primary.R, primary.G, primary.B));

        var left = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        left.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        left.AddView(TitleText(ctx, theme, title, 14f));
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var sub = BodyText(ctx, theme, subtitle, 12f);
            sub.SetPadding(0, Dp(ctx, 2), Dp(ctx, 12), 0);
            left.AddView(sub);
        }

        var sw = new Switch(ctx)
        {
            Checked = initial,
            Focusable = false,
            Clickable = false
        };
        StyleSwitch(sw, theme);

        row.AddView(left);
        row.AddView(sw);

        row.Click += (_, _) =>
        {
            sw.Checked = !sw.Checked;
            onChanged(sw.Checked);
        };

        if (!string.IsNullOrEmpty(focusKey)) SetFocusKey(row, focusKey);
        return row;
    }

    public static LinearLayout SliderRow(
        Context ctx,
        ValleyTheme theme,
        string title,
        float min,
        float max,
        float current,
        Func<float, string> formatValue,
        Action<float> onChanged,
        string? focusKey = null)
    {
        var primary = theme.Parse(theme.Primary);
        var box = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        DisableSystemFocusWash(box);
        int pad = Dp(ctx, 10);
        box.SetPadding(pad, Dp(ctx, 8), pad, Dp(ctx, 8));

        var normalBg = RoundedBox(Color.Transparent, Dp(ctx, Corner));
        var focusedBg = RoundedBox(theme.Parse(theme.SurfaceElevated), Dp(ctx, Corner), primary, Math.Max(4, Dp(ctx, 2f)));
        box.Background = normalBg;

        var header = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);

        var lbl = TitleText(ctx, theme, title, 14f);
        lbl.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        var valTv = BodyText(ctx, theme, formatValue(current), 13f);
        valTv.SetTextColor(primary);
        valTv.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        header.AddView(lbl);
        header.AddView(valTv);
        box.AddView(header);

        var seek = new SeekBar(ctx)
        {
            Max = 100,
            Progress = (int)Math.Clamp(Math.Round((current - min) / (max - min) * 100f), 0, 100),
            Focusable = true
        };
        DisableSystemFocusWash(seek);
        seek.ProgressTintList = ColorStateList.ValueOf(primary);
        seek.ThumbTintList = ColorStateList.ValueOf(primary);
        seek.FocusChange += (_, e) => box.Background = e.HasFocus ? focusedBg : normalBg;

        var sLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        sLp.TopMargin = Dp(ctx, 4);
        seek.LayoutParameters = sLp;
        seek.ProgressChanged += (_, e) =>
        {
            if (!e.FromUser) return;
            float val = min + (e.Progress / 100f) * (max - min);
            valTv.Text = formatValue(val);
            onChanged(val);
        };
        if (!string.IsNullOrEmpty(focusKey)) SetFocusKey(seek, focusKey);
        box.AddView(seek);
        return box;
    }

    public static View Divider(Context ctx, ValleyTheme theme)
    {
        var v = new View(ctx);
        v.SetBackgroundColor(theme.Parse(theme.Border));
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, Dp(ctx, 1)));
        lp.TopMargin = Dp(ctx, 4);
        lp.BottomMargin = Dp(ctx, 4);
        v.LayoutParameters = lp;
        return v;
    }

    public static EditText InputBox(Context ctx, ValleyTheme theme, string hint, string initialValue = "", bool password = false)
    {
        var primary = theme.Parse(theme.Primary);
        var et = new EditText(ctx)
        {
            Hint = hint,
            Text = initialValue,
            TextSize = 14f,
            InputType = password
                ? (Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationPassword)
                : Android.Text.InputTypes.ClassText
        };
        DisableSystemFocusWash(et);
        et.SetTextColor(theme.Parse(theme.TextPrimary));
        et.SetHintTextColor(theme.Parse(theme.TextMuted));
        et.SetPadding(Dp(ctx, 14), Dp(ctx, 11), Dp(ctx, 14), Dp(ctx, 11));
        et.Background = FocusableStateBox(
            theme.Parse(theme.SurfaceElevated), theme.Parse(theme.SurfaceElevated),
            theme.Parse(theme.Border), primary,
            Dp(ctx, Corner), Math.Max(2, Dp(ctx, 1)), Math.Max(4, Dp(ctx, 2.2f)),
            Color.Argb(30, primary.R, primary.G, primary.B));
        return et;
    }

    /// <summary>
    /// Moves the focus with the left stick and the D-pad.
    ///
    /// Most handhelds (Retroid, AYN, Odin...) report the D-pad as an axis pair, AXIS_HAT_X/Y, in the very same motion
    /// events as the sticks. Android normally turns unhandled ones into D-pad key presses; this class handles them all,
    /// to keep Android from adding its own rapid-fire steps for the stick, so it has to move the focus for the D-pad too.
    /// D-pads that send real key presses go through DispatchKeyEvent instead and never get here.
    ///
    /// The stick gets hysteresis (engages at 0.65, lets go at 0.35), a cone around each direction against accidental
    /// diagonals, a guard against springs snapping back, and a pause between steps. The D-pad is a switch and needs none.
    /// </summary>
    public sealed class StickNavigator
    {
        private readonly Android.OS.Handler _repeat = new(Android.OS.Looper.MainLooper!);
        private readonly Func<bool> _hasFocus;
        private Action<FocusSearchDirection>? _onMove;
        private int _holdId;

        private FocusSearchDirection _heldDir;
        private bool _heldByDpad;
        private FocusSearchDirection _lastReleasedDir;
        private long _lastNavMs;
        private long _lastNeutralMs;

        /// <param name="hasFocus">Whether the window this belongs to still gets input. Once it doesn't, letting go of
        /// the D-pad is reported to another window, so holding must stop by itself.</param>
        public StickNavigator(Func<bool> hasFocus) => _hasFocus = hasFocus;

        /// <summary>Always true for stick and D-pad events, also in the middle: see above.</summary>
        public bool Process(MotionEvent e, Action<FocusSearchDirection> onMove)
        {
            bool isStickSource = e.Source.HasFlag(InputSourceType.Joystick) || e.Source.HasFlag(InputSourceType.Gamepad);
            if (!isStickSource)
                return false;
            _onMove = onMove;

            var dpad = DpadDirection(e.GetAxisValue(Axis.HatX), e.GetAxisValue(Axis.HatY));
            if (dpad != 0)
            {
                if (dpad != _heldDir || !_heldByDpad) Step(dpad, byDpad: true);
                return true;
            }
            if (_heldByDpad) LetGo();

            var dir = StickDirection(e.GetAxisValue(Axis.X), e.GetAxisValue(Axis.Y));
            if (dir == 0)
            {
                if (_heldDir != 0)
                {
                    _lastReleasedDir = _heldDir;
                    _lastNeutralMs = Android.OS.SystemClock.UptimeMillis();
                    LetGo();
                }
                return true;
            }
            if (dir == _heldDir) return true;

            long now = Android.OS.SystemClock.UptimeMillis();
            // The spring can throw the stick past the middle when it's let go.
            if (_heldDir == 0 && now - _lastNeutralMs <= 150 && IsOpposite(dir, _lastReleasedDir)) return true;
            // Rolling the thumb around passes through other directions on the way.
            if (now - _lastNavMs < 170) return true;
            Step(dir, byDpad: false);
            return true;
        }

        private static FocusSearchDirection DpadDirection(float hx, float hy)
        {
            // A corner press counts as up or down, the way the pages run.
            if (hy < -0.5f) return FocusSearchDirection.Up;
            if (hy > 0.5f) return FocusSearchDirection.Down;
            if (hx < -0.5f) return FocusSearchDirection.Left;
            if (hx > 0.5f) return FocusSearchDirection.Right;
            return 0;
        }

        private FocusSearchDirection StickDirection(float ax, float ay)
        {
            float absX = MathF.Abs(ax), absY = MathF.Abs(ay);
            if (MathF.Max(absX, absY) < (_heldDir != 0 ? 0.35f : 0.65f)) return 0;
            if (absX > absY * 1.40f) return ax < 0f ? FocusSearchDirection.Left : FocusSearchDirection.Right;
            if (absY > absX * 1.40f) return ay < 0f ? FocusSearchDirection.Up : FocusSearchDirection.Down;
            return _heldDir;
        }

        private void Step(FocusSearchDirection dir, bool byDpad)
        {
            _heldDir = dir;
            _heldByDpad = byDpad;
            _lastNavMs = Android.OS.SystemClock.UptimeMillis();
            _onMove?.Invoke(dir);
            // Holding still sends no more events (a D-pad never does, a steady stick may not), so count the time here.
            Repeat(++_holdId, byDpad ? 380 : 430);
        }

        private void Repeat(int hold, long afterMs) => _repeat.PostDelayed(() =>
        {
            if (hold != _holdId) return;
            if (!_hasFocus()) { LetGo(); return; }
            _lastNavMs = Android.OS.SystemClock.UptimeMillis();
            _onMove?.Invoke(_heldDir);
            Repeat(hold, _heldByDpad ? 150 : 250);
        }, afterMs);

        private void LetGo()
        {
            _holdId++;
            _heldDir = 0;
            _heldByDpad = false;
        }

        private static bool IsOpposite(FocusSearchDirection a, FocusSearchDirection b)
            => (a == FocusSearchDirection.Left && b == FocusSearchDirection.Right)
            || (a == FocusSearchDirection.Right && b == FocusSearchDirection.Left)
            || (a == FocusSearchDirection.Up && b == FocusSearchDirection.Down)
            || (a == FocusSearchDirection.Down && b == FocusSearchDirection.Up);
    }

    /// <summary>
    /// Full-width ScrollView with zero scrollbars, clean viewport clipping (zero edge ghosting!),
    /// and Focusable=false + DefaultFocusHighlightEnabled=false so Android never paints a grey wash.
    /// </summary>
    public static ScrollView ScrollContainer(Context ctx, ValleyTheme theme, out LinearLayout content, bool fullBleedTop = false)
    {
        var scroll = new ScrollView(ctx)
        {
            FillViewport = true,
            SmoothScrollingEnabled = true,
            VerticalScrollBarEnabled = false,
            HorizontalScrollBarEnabled = false,
            ScrollBarSize = 0,
            Focusable = false,
            FocusableInTouchMode = false,
            DescendantFocusability = DescendantFocusability.AfterDescendants
        };
        DisableSystemFocusWash(scroll);
        scroll.SetClipChildren(true);
        scroll.SetClipToPadding(true);
        scroll.SetBackgroundColor(theme.Parse(theme.Background));

        content = new LinearLayout(ctx)
        {
            Orientation = Orientation.Vertical,
            Focusable = false,
            FocusableInTouchMode = false
        };
        DisableSystemFocusWash(content);
        content.SetClipChildren(false);
        content.SetClipToPadding(false);
        int hPad = fullBleedTop ? 0 : Dp(ctx, 20);
        int tPad = fullBleedTop ? 0 : Dp(ctx, 14);
        content.SetPadding(hPad, tPad, hPad, Dp(ctx, 36));
        scroll.AddView(content, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return scroll;
    }

    // ==================== PRECISION 2D CONSOLE FOCUS ENGINE (D-PAD + ANALOG STICK) ====================

    /// <summary>Left and right move a focused slider. Key presses reach it by themselves; the stick and D-pad axes don't.</summary>
    public static bool NudgeSlider(View? focused, FocusSearchDirection dir)
    {
        if (focused is not SeekBar bar || dir is not (FocusSearchDirection.Left or FocusSearchDirection.Right)) return false;
        var key = dir == FocusSearchDirection.Left ? Keycode.DpadLeft : Keycode.DpadRight;
        bar.OnKeyDown(key, new KeyEvent(KeyEventActions.Down, key));
        bar.OnKeyUp(key, new KeyEvent(KeyEventActions.Up, key));
        return true;
    }

    public static bool MoveFocusSpatial(View? root, View? currentFocus, FocusSearchDirection dir, ScrollView? scrollView = null)
    {
        if (root == null) return false;

        if (currentFocus is SeekBar && dir is FocusSearchDirection.Left or FocusSearchDirection.Right)
            return false;

        var candidates = new List<View>();
        CollectFocusCandidates(root, candidates);
        if (candidates.Count == 0) return false;

        if (currentFocus == null || !candidates.Contains(currentFocus))
        {
            FocusAndScrollIntoView(candidates[0], scrollView);
            return true;
        }

        int[] curLoc = new int[2];
        currentFocus.GetLocationOnScreen(curLoc);
        float curL = curLoc[0];
        float curT = curLoc[1];
        float curR = curL + currentFocus.Width;
        float curB = curT + currentFocus.Height;
        float curCx = (curL + curR) * 0.5f;
        float curCy = (curT + curB) * 0.5f;

        View? best = null;
        double bestScore = double.MaxValue;

        foreach (var cand in candidates)
        {
            if (ReferenceEquals(cand, currentFocus)) continue;

            int[] loc = new int[2];
            cand.GetLocationOnScreen(loc);
            float cL = loc[0];
            float cT = loc[1];
            float cR = cL + cand.Width;
            float cB = cT + cand.Height;
            float cCx = (cL + cR) * 0.5f;
            float cCy = (cT + cB) * 0.5f;

            double primaryDist;
            double secondaryDist;

            switch (dir)
            {
                case FocusSearchDirection.Left:
                {
                    if (cCx >= curCx - 4f) continue;
                    float vOverlap = Math.Min(curB, cB) - Math.Max(curT, cT);
                    float maxH = Math.Max(currentFocus.Height, cand.Height);
                    if (vOverlap <= 0f && Math.Abs(cCy - curCy) > maxH * 0.65f) continue;
                    primaryDist = Math.Max(0f, curL - cR) + (curCx - cCx) * 0.25;
                    secondaryDist = Math.Abs(cCy - curCy) * 2.5;
                    break;
                }
                case FocusSearchDirection.Right:
                {
                    if (cCx <= curCx + 4f) continue;
                    float vOverlap = Math.Min(curB, cB) - Math.Max(curT, cT);
                    float maxH = Math.Max(currentFocus.Height, cand.Height);
                    if (vOverlap <= 0f && Math.Abs(cCy - curCy) > maxH * 0.65f) continue;
                    primaryDist = Math.Max(0f, cL - curR) + (cCx - curCx) * 0.25;
                    secondaryDist = Math.Abs(cCy - curCy) * 2.5;
                    break;
                }
                case FocusSearchDirection.Up:
                {
                    if (cCy >= curT + 4f) continue;
                    float gapY = Math.Max(0f, curT - cB);
                    float hOverlap = Math.Min(curR, cR) - Math.Max(curL, cL);
                    primaryDist = gapY * 5.0 + (curCy - cCy) * 0.45;
                    secondaryDist = hOverlap > 0f ? Math.Abs(cCx - curCx) * 0.20 : Math.Abs(cCx - curCx) * 0.85 + 80.0;
                    break;
                }
                case FocusSearchDirection.Down:
                {
                    if (cCy <= curB - 4f) continue;
                    float gapY = Math.Max(0f, cT - curB);
                    float hOverlap = Math.Min(curR, cR) - Math.Max(curL, cL);
                    primaryDist = gapY * 5.0 + (cCy - curCy) * 0.45;
                    secondaryDist = hOverlap > 0f ? Math.Abs(cCx - curCx) * 0.20 : Math.Abs(cCx - curCx) * 0.85 + 80.0;
                    break;
                }
                default:
                    continue;
            }

            double score = primaryDist + secondaryDist;
            if (score < bestScore)
            {
                bestScore = score;
                best = cand;
            }
        }

        if (best != null)
        {
            FocusAndScrollIntoView(best, scrollView);
            return true;
        }

        if (scrollView != null && dir is FocusSearchDirection.Up or FocusSearchDirection.Down)
        {
            int delta = Dp(root.Context!, dir == FocusSearchDirection.Down ? 130 : -130);
            scrollView.SmoothScrollBy(0, delta);
            return true;
        }

        return true;
    }

    private static WeakReference<View>? _lastTouchModeFocused;

    public static void FocusAndScrollIntoView(View target, ScrollView? scrollView)
    {
        // CRITICAL: Never clear FocusableInTouchMode immediately after RequestFocus()!
        // In Android AOSP, calling setFocusableInTouchMode(false) while isFocused() && isInTouchMode()
        // IMMEDIATELY calls clearFocus(), leaving CurrentFocus=null and painting a grey wash on DecorView!
        // Keeping FocusableInTouchMode=true ONLY on the single currently focused view lets:
        // 1) Controller/Analog Stick focus stay alive even right after a finger tap (IsInTouchMode==true)
        // 2) Tapping the already-focused view STILL click on tap 1 (because isFocused()==true!)
        // 3) Tapping any OTHER view STILL click on tap 1 (because its FocusableInTouchMode==false!)
        if (_lastTouchModeFocused != null && _lastTouchModeFocused.TryGetTarget(out var prev) &&
            !ReferenceEquals(prev, target) && prev is not EditText)
        {
            try { prev.FocusableInTouchMode = false; } catch { }
        }

        if (target is not EditText)
        {
            target.FocusableInTouchMode = true;
            _lastTouchModeFocused = new WeakReference<View>(target);
        }

        target.RequestFocus();

        if (scrollView != null)
        {
            target.Post(() =>
            {
                try
                {
                    if (UiMotion.PageStop(target, scrollView) is { } stop)
                    {
                        scrollView.SmoothScrollTo(0, stop);
                        return;
                    }
                    int margin = Dp(target.Context!, 32);
                    var rect = new Rect(-margin, -margin, target.Width + margin, target.Height + margin);
                    target.RequestRectangleOnScreen(rect, false);
                }
                catch { }
            });
        }
    }

    public static void CollectFocusCandidates(View? view, List<View> output)
    {
        if (view == null || view.Visibility != ViewStates.Visible || !view.Enabled) return;

        bool isInteractiveLeaf = view.Focusable && (view.Clickable || view is SeekBar or EditText);
        if (isInteractiveLeaf && view.Width > 0 && view.Height > 0)
        {
            output.Add(view);
            if (view is ViewGroup vgBlock && vgBlock.DescendantFocusability == DescendantFocusability.BlockDescendants)
                return;
        }

        if (view is ViewGroup vg)
        {
            for (int i = 0; i < vg.ChildCount; i++)
                CollectFocusCandidates(vg.GetChildAt(i), output);
        }
    }

    private sealed class MaxHeightScrollView : ScrollView
    {
        public int MaxHeightPx { get; set; }
        public MaxHeightScrollView(Context ctx, int maxHeightPx) : base(ctx)
        {
            MaxHeightPx = maxHeightPx;
            VerticalScrollBarEnabled = false;
            HorizontalScrollBarEnabled = false;
            ScrollBarSize = 0;
            Focusable = false;
            FocusableInTouchMode = false;
            DescendantFocusability = DescendantFocusability.AfterDescendants;
            DisableSystemFocusWash(this);
        }

        // The card around this view lets its children draw outside it, so without this a long list
        // slides over the title and the buttons.
        protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
        {
            base.OnSizeChanged(w, h, oldw, oldh);
            ClipBounds = new Rect(0, 0, w, h);
        }

        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            if (MaxHeightPx > 0)
            {
                int mode = (int)MeasureSpec.GetMode(heightMeasureSpec);
                int size = MeasureSpec.GetSize(heightMeasureSpec);
                if (mode == (int)MeasureSpecMode.Unspecified || size > MaxHeightPx)
                    heightMeasureSpec = MeasureSpec.MakeMeasureSpec(MaxHeightPx, MeasureSpecMode.AtMost);
            }
            base.OnMeasure(widthMeasureSpec, heightMeasureSpec);
        }
    }

    /// <summary>
    /// Custom console Dialog with built-in D-pad, Left Analog Stick, A-confirm, B-dismiss,
    /// and ZERO Android defaultFocusHighlight grey-wash!
    /// </summary>
    private sealed class ConsoleModalDialog : Dialog
    {
        private readonly bool _cancelable;
        private View? _navRoot;
        private ScrollView? _navScroll;
        private readonly StickNavigator _stickNav;
        private View? _backdrop;
        private View? _card;
        private bool _closing;

        public ConsoleModalDialog(Activity activity, bool cancelable)
            : base(activity, Resource.Style.ValleyDuoModalTheme)
        {
            _cancelable = cancelable;
            _stickNav = new StickNavigator(() => IsShowing && Window?.DecorView?.HasWindowFocus == true);
        }

        public void BindNavigation(View navRoot, ScrollView navScroll)
        {
            _navRoot = navRoot;
            _navScroll = navScroll;
        }

        public void BindMotion(View backdrop, View card)
        {
            _backdrop = backdrop;
            _card = card;
        }

        /// <summary>Fades out before closing. While it does, it swallows input so nothing gets pressed twice.</summary>
        public override void Dismiss()
        {
            if (Android.OS.Looper.MyLooper() != Android.OS.Looper.MainLooper || !IsShowing || OwnerActivity is { IsFinishing: true })
            {
                base.Dismiss();
                return;
            }
            if (_closing) return;
            _closing = true;
            UiMotion.ClosePopup(_backdrop, _card, () =>
            {
                // The screen behind it can be gone by now.
                try { base.Dismiss(); } catch (Java.Lang.IllegalArgumentException) { }
            });
        }

        public override bool DispatchTouchEvent(MotionEvent ev) => _closing || base.DispatchTouchEvent(ev);

        public override bool DispatchKeyEvent(KeyEvent e)
        {
            if (_closing) return true;
            if (e.Action == KeyEventActions.Down)
            {
                if (e.KeyCode is Keycode.ButtonB or Keycode.Back)
                {
                    if (_cancelable) Dismiss();
                    return true;
                }

                if (e.KeyCode is Keycode.ButtonA or Keycode.DpadCenter or Keycode.Enter)
                {
                    var cur = CurrentFocus;
                    if (cur != null && cur is not EditText && cur.Clickable)
                    {
                        UiMotion.ClickWithPress(cur);
                        return true;
                    }
                    // If nothing focused yet, focus first item so user is never stuck!
                    var cands = new List<View>();
                    CollectFocusCandidates(_navRoot, cands);
                    if (cands.Count > 0)
                    {
                        FocusAndScrollIntoView(cands[0], _navScroll);
                        return true;
                    }
                }

                if (e.KeyCode is Keycode.DpadUp or Keycode.DpadDown or Keycode.DpadLeft or Keycode.DpadRight)
                {
                    var dir = e.KeyCode switch
                    {
                        Keycode.DpadUp => FocusSearchDirection.Up,
                        Keycode.DpadDown => FocusSearchDirection.Down,
                        Keycode.DpadLeft => FocusSearchDirection.Left,
                        _ => FocusSearchDirection.Right
                    };
                    if (MoveFocusSpatial(_navRoot, CurrentFocus, dir, _navScroll))
                        return true;
                }
            }
            else if (e.Action == KeyEventActions.Up &&
                     e.KeyCode is Keycode.DpadUp or Keycode.DpadDown or Keycode.DpadLeft or Keycode.DpadRight or Keycode.ButtonB)
            {
                return true;
            }
            return base.DispatchKeyEvent(e);
        }

        public override bool DispatchGenericMotionEvent(MotionEvent ev)
        {
            if (_closing) return true;
            if (_stickNav.Process(ev, dir => { if (!NudgeSlider(CurrentFocus, dir)) MoveFocusSpatial(_navRoot, CurrentFocus, dir, _navScroll); }))
                return true;
            return base.DispatchGenericMotionEvent(ev);
        }
    }

    private sealed class OneShotAutoFocusListener : Java.Lang.Object, ViewTreeObserver.IOnGlobalLayoutListener
    {
        private readonly View _card;
        private readonly View _body;
        private readonly View? _footer;
        private readonly ScrollView _scroll;

        public OneShotAutoFocusListener(View card, View body, View? footer, ScrollView scroll)
        {
            _card = card;
            _body = body;
            _footer = footer;
            _scroll = scroll;
        }

        public void OnGlobalLayout()
        {
            if (_card.Width <= 0 || _card.Height <= 0) return;
            try { _card.ViewTreeObserver?.RemoveOnGlobalLayoutListener(this); } catch { }

            var bodyCands = new List<View>();
            CollectFocusCandidates(_body, bodyCands);
            if (bodyCands.Count > 0)
            {
                FocusAndScrollIntoView(bodyCands[0], _scroll);
                return;
            }
            if (_footer != null)
            {
                var footCands = new List<View>();
                CollectFocusCandidates(_footer, footCands);
                if (footCands.Count > 0)
                    FocusAndScrollIntoView(footCands[^1], null);
            }
        }
    }

    // ==================== CUSTOM THEMED CONSOLE MODALS (ZERO STOCK ANDROID POPUPS!) ====================

    public static Dialog ShowModal(
        Activity activity,
        string title,
        string? subtitle,
        Action<LinearLayout, Dialog> buildBody,
        ModalAction[]? actions = null,
        bool cancelable = true,
        int maxWidthDp = 520)
    {
        var theme = ThemeService.Active;
        var dlg = new ConsoleModalDialog(activity, cancelable);
        dlg.RequestWindowFeature((int)WindowFeatures.NoTitle);
        dlg.SetCancelable(cancelable);
        dlg.SetCanceledOnTouchOutside(cancelable);

        // Backdrop MUST be Focusable=false & DefaultFocusHighlightEnabled=false so Android NEVER paints a grey focus wash over the screen!
        var backdrop = new FrameLayout(activity)
        {
            Focusable = false,
            FocusableInTouchMode = false
        };
        DisableSystemFocusWash(backdrop);
        backdrop.SetBackgroundColor(Color.Argb(185, 0, 0, 0));
        int outerPad = Dp(activity, 20);
        backdrop.SetPadding(outerPad, outerPad, outerPad, outerPad);
        if (cancelable)
        {
            backdrop.Touch += (_, e) =>
            {
                if (e.Event?.ActionMasked == MotionEventActions.Up)
                    dlg.Dismiss();
                e.Handled = true;
            };
        }

        // Card is non-focusable (stops touches from passing to backdrop without ever stealing D-pad focus!)
        var card = new LinearLayout(activity)
        {
            Orientation = Orientation.Vertical,
            Focusable = false,
            FocusableInTouchMode = false
        };
        DisableSystemFocusWash(card);
        card.Touch += (_, e) => { e.Handled = true; };
        card.SetClipChildren(false);
        card.SetClipToPadding(false);
        card.Background = RoundedBox(
            theme.Parse(theme.Surface),
            Dp(activity, Corner),
            theme.Parse(theme.Border),
            Math.Max(1, Dp(activity, 1f)));
        int p = Dp(activity, 20);
        card.SetPadding(p, p, p, p);

        // Header row
        var header = new LinearLayout(activity) { Orientation = Orientation.Horizontal, Focusable = false };
        header.SetGravity(GravityFlags.CenterVertical);
        var titleCol = new LinearLayout(activity) { Orientation = Orientation.Vertical, Focusable = false };
        titleCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        titleCol.AddView(TitleText(activity, theme, title, 17.5f));
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var sub = BodyText(activity, theme, subtitle, 12f, muted: true);
            sub.SetPadding(0, Dp(activity, 2), 0, 0);
            titleCol.AddView(sub);
        }
        header.AddView(titleCol);

        if (cancelable)
        {
            var closeBtn = IconChipButton(activity, theme, UiIconKind.Close, null, () => dlg.Dismiss());
            header.AddView(closeBtn);
        }
        card.AddView(header);
        card.AddView(Divider(activity, theme));

        int screenW = activity.Resources?.DisplayMetrics?.WidthPixels ?? 1080;
        int screenH = activity.Resources?.DisplayMetrics?.HeightPixels ?? 1080;
        // On a short screen the title and buttons need their room first, or the buttons get cut off.
        int around = Dp(activity, actions is { Length: > 0 } ? 206 : 146);
        int maxBodyH = Math.Max(Dp(activity, 96), Math.Min((int)(screenH * 0.62f), screenH - around));

        var scroll = new MaxHeightScrollView(activity, maxBodyH) { FillViewport = false };
        scroll.SetClipChildren(true);
        scroll.SetClipToPadding(true);
        scroll.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);

        var body = new LinearLayout(activity)
        {
            Orientation = Orientation.Vertical,
            Focusable = false,
            FocusableInTouchMode = false
        };
        DisableSystemFocusWash(body);
        body.SetClipChildren(false);
        body.SetClipToPadding(false);
        body.SetPadding(Dp(activity, 2), Dp(activity, 8), Dp(activity, 2), Dp(activity, 8));
        buildBody(body, dlg);
        scroll.AddView(body, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        card.AddView(scroll);

        LinearLayout? footer = null;
        if (actions != null && actions.Length > 0)
        {
            footer = new LinearLayout(activity) { Orientation = Orientation.Horizontal, Focusable = false };
            footer.SetClipChildren(false);
            footer.SetClipToPadding(false);
            footer.SetGravity(GravityFlags.End | GravityFlags.CenterVertical);
            var fLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            fLp.TopMargin = Dp(activity, 14);
            footer.LayoutParameters = fLp;

            for (int i = 0; i < actions.Length; i++)
            {
                var act = actions[i];
                Action handler = () =>
                {
                    if (act.DismissOnClick) dlg.Dismiss();
                    act.OnClick();
                };
                var btn = act.Primary
                    ? PrimaryButton(activity, theme, act.Label, handler)
                    : SecondaryButton(activity, theme, act.Label, handler, danger: act.Danger);
                var bLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
                if (i > 0) bLp.LeftMargin = Dp(activity, 8);
                btn.LayoutParameters = bLp;
                footer.AddView(btn);
            }
            card.AddView(footer);
        }

        int targetW = Math.Min(screenW - Dp(activity, 40), Dp(activity, maxWidthDp));
        var cardLp = new FrameLayout.LayoutParams(targetW, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center);
        backdrop.AddView(card, cardLp);

        dlg.BindNavigation(card, scroll);
        dlg.BindMotion(backdrop, card);
        dlg.SetContentView(backdrop);
        UiMotion.OpenPopup(backdrop, card);
        dlg.Show();

        if (dlg.Window != null)
        {
            dlg.Window.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
            dlg.Window.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
            dlg.Window.ClearFlags(WindowManagerFlags.DimBehind);
            DisableSystemFocusWashRecursive(dlg.Window.DecorView);
            if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.R)
            {
                dlg.Window.SetDecorFitsSystemWindows(false);
                var ctrl = dlg.Window.InsetsController;
                ctrl?.Hide(WindowInsets.Type.StatusBars() | WindowInsets.Type.NavigationBars());
            }
        }

        // Wait for actual layout measurement before focusing the first interactive item!
        card.ViewTreeObserver?.AddOnGlobalLayoutListener(new OneShotAutoFocusListener(card, body, footer, scroll));

        return dlg;
    }

    public static Dialog ShowConfirmModal(
        Activity activity,
        string title,
        string message,
        string confirmLabel,
        Action onConfirm,
        bool danger = false,
        string cancelLabel = "Cancel")
    {
        var theme = ThemeService.Active;
        return ShowModal(
            activity,
            title,
            null,
            (body, _) =>
            {
                var tv = BodyText(activity, theme, message, 13.5f);
                tv.SetLineSpacing(0f, 1.25f);
                body.AddView(tv);
            },
            new[]
            {
                new ModalAction(cancelLabel, () => { }),
                new ModalAction(confirmLabel, onConfirm, Primary: !danger, Danger: danger)
            });
    }

    public static Dialog ShowMessageModal(Activity activity, string title, string message, string buttonLabel = "OK", Action? onClose = null)
    {
        var theme = ThemeService.Active;
        return ShowModal(
            activity,
            title,
            null,
            (body, _) =>
            {
                var tv = BodyText(activity, theme, message, 13.5f);
                tv.SetLineSpacing(0f, 1.25f);
                body.AddView(tv);
            },
            new[] { new ModalAction(buttonLabel, () => onClose?.Invoke(), Primary: true) });
    }

    public static Dialog ShowActionMenu(
        Activity activity,
        string title,
        string? subtitle,
        IReadOnlyList<ActionMenuOption> options)
    {
        var theme = ThemeService.Active;
        return ShowModal(
            activity,
            title,
            subtitle,
            (body, dlg) =>
            {
                for (int i = 0; i < options.Count; i++)
                {
                    var opt = options[i];
                    if (i > 0) body.AddView(RowDivider(activity, theme));
                    var tile = PlainRow(activity, theme, opt.Icon, opt.Title, opt.Subtitle, () =>
                    {
                        dlg.Dismiss();
                        opt.OnClick();
                    }, stacked: true);
                    if (opt.Current) tile.AddView(Icon(activity, UiIconKind.Check, theme.Parse(theme.TextPrimary), 20));
                    body.AddView(tile);
                }
            });
    }

    public static (Dialog Dialog, ProgressBar Bar, TextView Message, TextView SubText) ShowProgressModal(
        Activity activity,
        string title,
        string initialMessage,
        Action? onCancel = null,
        Action? onScreenOff = null)
    {
        var theme = ThemeService.Active;
        ProgressBar? barRef = null;
        TextView? msgRef = null;
        TextView? subRef = null;

        var actList = new List<ModalAction>();
        if (onScreenOff != null)
            actList.Add(new ModalAction("Screen Off", onScreenOff, DismissOnClick: false));
        if (onCancel != null)
            actList.Add(new ModalAction("Cancel", onCancel, Danger: true, DismissOnClick: false));
        var actions = actList.Count > 0 ? actList.ToArray() : null;

        var dlg = ShowModal(
            activity,
            title,
            null,
            (body, _) =>
            {
                msgRef = BodyText(activity, theme, initialMessage, 13.5f);
                body.AddView(msgRef);

                barRef = new ProgressBar(activity, null, Android.Resource.Attribute.ProgressBarStyleHorizontal)
                {
                    Max = 100,
                    Progress = 0,
                    Indeterminate = true
                };
                barRef.ProgressTintList = ColorStateList.ValueOf(theme.Parse(theme.Primary));
                barRef.IndeterminateTintList = ColorStateList.ValueOf(theme.Parse(theme.Primary));
                var bLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                bLp.TopMargin = Dp(activity, 14);
                barRef.LayoutParameters = bLp;
                body.AddView(barRef);

                subRef = BodyText(activity, theme, "", 12f, muted: true);
                subRef.SetPadding(0, Dp(activity, 8), 0, 0);
                body.AddView(subRef);
            },
            actions,
            cancelable: false);

        return (dlg, barRef!, msgRef!, subRef!);
    }
}
