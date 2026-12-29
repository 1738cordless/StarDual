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
public sealed record ActionMenuOption(string Title, string Subtitle, Action OnClick, bool Highlight = false, UiIconKind? Icon = null);

/// <summary>
/// Handcrafted Valley Duo Console UI Design System (v0.6):
/// - True OLED & clean theme primitives
/// - Unclipped focus-ring outlines & tactile micro-lift (ZERO cropped borders!)
/// - Deterministic FocusKey tracking so theme switches & toggles NEVER teleport scroll or cursor!
/// - Crisp custom vector icons & custom themed modals (ZERO stock Android AlertDialogs!)
/// </summary>
public static class UiKit
{
    private const int FocusKeyTagId = 0x7F0A1234;

    /// <summary>Temporarily suppresses entrance rise-up animations during in-place state refreshes (theme switch, mod toggle).</summary>
    public static bool SuppressEntranceAnimations { get; set; }

    public static int Dp(Context ctx, float dp)
        => (int)Math.Round(dp * (ctx.Resources?.DisplayMetrics?.Density ?? 2.5f));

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

    public static Drawable RippleRoundedBox(Color fill, Color ripple, float radiusPx, Color? stroke = null, int strokePx = 0)
    {
        var content = RoundedBox(fill, radiusPx, stroke, strokePx);
        var mask = RoundedBox(Color.White, radiusPx);
        return new RippleDrawable(ColorStateList.ValueOf(ripple), content, mask);
    }

    /// <summary>Staggered rise-up + fade-in micro-animation for grid tiles and cards.</summary>
    public static void AnimateRiseUp(View view, int index, int stepDelayMs = 24, float travelDp = 20f)
    {
        if (SuppressEntranceAnimations)
        {
            view.Alpha = 1f;
            view.TranslationY = 0f;
            return;
        }
        int delay = Math.Min(index, 12) * stepDelayMs;
        view.Alpha = 0f;
        view.TranslationY = Dp(view.Context!, travelDp);
        view.Animate()
            ?.Alpha(1f)
            .TranslationY(0f)
            .SetStartDelay(delay)
            .SetDuration(240)
            .SetInterpolator(new DecelerateInterpolator(1.8f))
            .Start();
    }

    /// <summary>
    /// Unclipped, razor-sharp focus & press lift for tiles and cards.
    /// Uses a crisp 2dp glowing primary border + gentle 1.014x lift that stays cleanly inside padded unclipped rows.
    /// </summary>
    public static void AttachInteractiveLift(
        View view,
        ValleyTheme theme,
        float radiusDp = 14f,
        bool elevatedSurface = false,
        bool highlightedBorder = false)
    {
        var ctx = view.Context!;
        float r = Dp(ctx, radiusDp);
        int b = Math.Max(2, Dp(ctx, highlightedBorder ? 1.8f : 1f));
        int bFocus = Math.Max(3, Dp(ctx, 2.2f));
        var primary = theme.Parse(theme.Primary);
        var ripple = Color.Argb(48, primary.R, primary.G, primary.B);
        var fill = theme.Parse(elevatedSurface ? theme.SurfaceElevated : theme.Surface);
        var normalBorder = highlightedBorder ? primary : theme.Parse(theme.Border);

        var normalBg = RippleRoundedBox(fill, ripple, r, normalBorder, b);
        var focusedBg = RippleRoundedBox(theme.Parse(theme.SurfaceElevated), ripple, r, primary, bFocus);

        view.Background = normalBg;
        view.Focusable = true;
        view.Clickable = true;
        view.StateListAnimator = null;

        view.FocusChange += (_, e) =>
        {
            view.Background = e.HasFocus ? focusedBg : normalBg;
            view.Elevation = e.HasFocus ? Dp(ctx, 6) : 0f;
            view.Animate()
                ?.ScaleX(e.HasFocus ? 1.015f : 1f)
                .ScaleY(e.HasFocus ? 1.015f : 1f)
                .TranslationY(e.HasFocus ? -Dp(ctx, 2) : 0f)
                .SetDuration(130)
                .SetInterpolator(new DecelerateInterpolator(1.5f))
                .Start();
        };

        view.Touch += (_, e) =>
        {
            if (e.Event?.ActionMasked == MotionEventActions.Down)
            {
                view.Animate()?.ScaleX(0.982f).ScaleY(0.982f).SetDuration(75).Start();
            }
            else if (e.Event?.ActionMasked is MotionEventActions.Up or MotionEventActions.Cancel)
            {
                float targetScale = view.HasFocus ? 1.015f : 1f;
                view.Animate()?.ScaleX(targetScale).ScaleY(targetScale).SetDuration(110).Start();
            }
            e.Handled = false;
        };
    }

    /// <summary>Creates an unclipped horizontal row container for grid cards so focus outlines NEVER crop.</summary>
    public static LinearLayout GridRow(Context ctx, int bottomMarginDp = 6)
    {
        var row = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
        row.SetClipChildren(false);
        row.SetClipToPadding(false);
        int vPad = Dp(ctx, 4);
        int hPad = Dp(ctx, 4);
        row.SetPadding(hPad, vPad, hPad, vPad);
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
        int p = Dp(ctx, padDp);
        card.SetPadding(p, p, p, p);
        card.Background = RoundedBox(
            theme.Parse(elevated ? theme.SurfaceElevated : theme.Surface),
            Dp(ctx, 16),
            theme.Parse(theme.Border),
            Math.Max(2, Dp(ctx, 1)));
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.BottomMargin = Dp(ctx, 14);
        card.LayoutParameters = lp;
        return card;
    }

    public static TextView SectionHeader(Context ctx, ValleyTheme theme, string text, int topMarginDp = 8)
    {
        var tv = new TextView(ctx)
        {
            Text = text.ToUpperInvariant(),
            TextSize = 11f,
            LetterSpacing = 0.11f
        };
        tv.SetTextColor(theme.Parse(theme.TextMuted));
        tv.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.TopMargin = Dp(ctx, topMarginDp);
        lp.BottomMargin = Dp(ctx, 8);
        lp.LeftMargin = Dp(ctx, 4);
        tv.LayoutParameters = lp;
        return tv;
    }

    public static TextView TitleText(Context ctx, ValleyTheme theme, string text, float sp = 16.5f)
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
        tv.SetPadding(Dp(ctx, 10), Dp(ctx, 4), Dp(ctx, 10), Dp(ctx, 4));
        tv.Background = RoundedBox(bg, Dp(ctx, 20));
        return tv;
    }

    /// <summary>Rounded soft icon badge for console hub tiles and cards.</summary>
    public static FrameLayout IconBadge(Context ctx, UiIconKind icon, Color accent, int boxDp = 38, int iconDp = 20)
    {
        var frame = new FrameLayout(ctx);
        var bg = Color.Argb(34, accent.R, accent.G, accent.B);
        var stroke = Color.Argb(75, accent.R, accent.G, accent.B);
        frame.Background = RoundedBox(bg, Dp(ctx, 11), stroke, Math.Max(1, Dp(ctx, 1)));
        int sz = Dp(ctx, boxDp);
        frame.LayoutParameters = new LinearLayout.LayoutParams(sz, sz);

        var iv = new ImageView(ctx);
        iv.SetImageDrawable(UiIcons.Create(ctx, icon, accent, iconDp));
        frame.AddView(iv, new FrameLayout.LayoutParams(Dp(ctx, iconDp), Dp(ctx, iconDp), GravityFlags.Center));
        return frame;
    }

    public static Button PrimaryButton(
        Context ctx,
        ValleyTheme theme,
        string text,
        Action onClick,
        UiIconKind? icon = null,
        string? focusKey = null)
    {
        var primary = theme.Parse(theme.Primary);
        var fg = theme.Parse(theme.PrimaryText);
        var focusBorder = theme.IsDark ? Color.White : Color.ParseColor("#140D04");

        var normalBg = RippleRoundedBox(primary, Color.Argb(70, 255, 255, 255), Dp(ctx, 12));
        var focusedBg = RippleRoundedBox(primary, Color.Argb(80, 255, 255, 255), Dp(ctx, 12), focusBorder, Math.Max(3, Dp(ctx, 2.2f)));

        var btn = new Button(ctx)
        {
            Text = text,
            TextSize = 13.5f,
            Focusable = true,
            Gravity = GravityFlags.Center,
            StateListAnimator = null
        };
        btn.SetAllCaps(false);
        btn.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        btn.SetTextColor(fg);
        btn.SetPadding(Dp(ctx, 18), Dp(ctx, 10), Dp(ctx, 18), Dp(ctx, 10));
        btn.SetMinimumHeight(Dp(ctx, 42));
        btn.Background = normalBg;

        if (icon.HasValue)
        {
            var d = UiIcons.Create(ctx, icon.Value, fg, 16, 2.0f);
            btn.SetCompoundDrawables(d, null, null, null);
            btn.CompoundDrawablePadding = Dp(ctx, 8);
        }

        btn.FocusChange += (_, e) =>
        {
            btn.Background = e.HasFocus ? focusedBg : normalBg;
            btn.Elevation = e.HasFocus ? Dp(ctx, 6) : 0f;
            btn.Animate()?.ScaleX(e.HasFocus ? 1.03f : 1f).ScaleY(e.HasFocus ? 1.03f : 1f).SetDuration(110).Start();
        };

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
        var border = danger ? theme.Parse(theme.Danger) : theme.Parse(theme.Border);
        var focusBorder = danger ? theme.Parse(theme.Danger) : primary;
        var ripple = Color.Argb(45, primary.R, primary.G, primary.B);

        var normalBg = RippleRoundedBox(theme.Parse(theme.SurfaceElevated), ripple, Dp(ctx, 11), border, Math.Max(2, Dp(ctx, 1)));
        var focusedBg = RippleRoundedBox(theme.Parse(theme.SurfaceElevated), ripple, Dp(ctx, 11), focusBorder, Math.Max(3, Dp(ctx, 2.2f)));

        var btn = new Button(ctx)
        {
            Text = text,
            TextSize = 13f,
            Focusable = true,
            Gravity = GravityFlags.Center,
            StateListAnimator = null
        };
        btn.SetAllCaps(false);
        btn.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        btn.SetTextColor(fg);
        btn.SetPadding(Dp(ctx, 14), Dp(ctx, 9), Dp(ctx, 14), Dp(ctx, 9));
        btn.SetMinimumHeight(Dp(ctx, 40));
        btn.Background = normalBg;

        if (icon.HasValue)
        {
            var d = UiIcons.Create(ctx, icon.Value, fg, 15, 1.9f);
            btn.SetCompoundDrawables(d, null, null, null);
            btn.CompoundDrawablePadding = Dp(ctx, 7);
        }

        btn.FocusChange += (_, e) =>
        {
            btn.Background = e.HasFocus ? focusedBg : normalBg;
            btn.Elevation = e.HasFocus ? Dp(ctx, 4) : 0f;
            btn.Animate()?.ScaleX(e.HasFocus ? 1.025f : 1f).ScaleY(e.HasFocus ? 1.025f : 1f).SetDuration(110).Start();
        };

        if (!string.IsNullOrEmpty(focusKey)) SetFocusKey(btn, focusKey);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    /// <summary>Compact translucent glass/console chip button with crisp vector icon (for hero & top bar).</summary>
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
        var fill = overlayGlass ? Color.Argb(175, 12, 14, 20) : theme.Parse(theme.SurfaceElevated);
        var border = overlayGlass ? Color.Argb(95, 255, 255, 255) : theme.Parse(theme.Border);

        var normalBg = RippleRoundedBox(fill, Color.Argb(55, 255, 255, 255), Dp(ctx, 20), border, Math.Max(2, Dp(ctx, 1)));
        var focusedBg = RippleRoundedBox(fill, Color.Argb(65, 255, 255, 255), Dp(ctx, 20), primary, Math.Max(3, Dp(ctx, 2.2f)));

        var pill = new LinearLayout(ctx)
        {
            Orientation = Orientation.Horizontal,
            Focusable = true,
            Clickable = true
        };
        pill.SetGravity(GravityFlags.Center);
        pill.SetPadding(Dp(ctx, 12), Dp(ctx, 7), Dp(ctx, string.IsNullOrEmpty(label) ? 12 : 14), Dp(ctx, 7));
        pill.Background = normalBg;

        var iv = new ImageView(ctx);
        iv.SetImageDrawable(UiIcons.Create(ctx, icon, fg, 15, 2.0f));
        pill.AddView(iv, new LinearLayout.LayoutParams(Dp(ctx, 15), Dp(ctx, 15)));

        if (!string.IsNullOrEmpty(label))
        {
            var tv = new TextView(ctx) { Text = label, TextSize = 12f };
            tv.SetTextColor(fg);
            tv.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
            tv.SetPadding(Dp(ctx, 6), 0, 0, 0);
            pill.AddView(tv);
        }

        pill.FocusChange += (_, e) =>
        {
            pill.Background = e.HasFocus ? focusedBg : normalBg;
            pill.Animate()?.ScaleX(e.HasFocus ? 1.04f : 1f).ScaleY(e.HasFocus ? 1.04f : 1f).SetDuration(110).Start();
        };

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

    /// <summary>
    /// Controller-friendly single-focus ToggleRow: D-pad focuses the entire row cleanly and A / Tap toggles the Switch in place!
    /// </summary>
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
        row.SetGravity(GravityFlags.CenterVertical);
        int hPad = Dp(ctx, 10);
        int vPad = Dp(ctx, 10);
        row.SetPadding(hPad, vPad, hPad, vPad);

        var normalBg = RippleRoundedBox(Color.Transparent, Color.Argb(35, primary.R, primary.G, primary.B), Dp(ctx, 10));
        var focusedBg = RippleRoundedBox(theme.Parse(theme.SurfaceElevated), Color.Argb(45, primary.R, primary.G, primary.B), Dp(ctx, 10), primary, Math.Max(3, Dp(ctx, 2f)));
        row.Background = normalBg;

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

        row.FocusChange += (_, e) => row.Background = e.HasFocus ? focusedBg : normalBg;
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
        int pad = Dp(ctx, 10);
        box.SetPadding(pad, Dp(ctx, 8), pad, Dp(ctx, 8));

        var normalBg = RoundedBox(Color.Transparent, Dp(ctx, 10));
        var focusedBg = RoundedBox(theme.Parse(theme.SurfaceElevated), Dp(ctx, 10), primary, Math.Max(3, Dp(ctx, 2f)));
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
        et.SetTextColor(theme.Parse(theme.TextPrimary));
        et.SetHintTextColor(theme.Parse(theme.TextMuted));
        et.SetPadding(Dp(ctx, 14), Dp(ctx, 11), Dp(ctx, 14), Dp(ctx, 11));
        var normalBg = RoundedBox(theme.Parse(theme.SurfaceElevated), Dp(ctx, 11), theme.Parse(theme.Border), Math.Max(2, Dp(ctx, 1)));
        var focusedBg = RoundedBox(theme.Parse(theme.SurfaceElevated), Dp(ctx, 11), primary, Math.Max(3, Dp(ctx, 2)));
        et.Background = normalBg;
        et.FocusChange += (_, e) => et.Background = e.HasFocus ? focusedBg : normalBg;
        return et;
    }

    /// <summary>
    /// Unclipped full-width ScrollView so glowing focus borders & elevated cards NEVER get cropped!
    /// </summary>
    public static ScrollView ScrollContainer(Context ctx, ValleyTheme theme, out LinearLayout content)
    {
        var scroll = new ScrollView(ctx)
        {
            FillViewport = true,
            SmoothScrollingEnabled = true
        };
        scroll.SetClipChildren(false);
        scroll.SetClipToPadding(false);
        scroll.SetBackgroundColor(theme.Parse(theme.Background));

        content = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        content.SetClipChildren(false);
        content.SetClipToPadding(false);
        int hPad = Dp(ctx, 18);
        content.SetPadding(hPad, Dp(ctx, 14), hPad, Dp(ctx, 36));
        scroll.AddView(content, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return scroll;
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
        var dlg = new Dialog(activity);
        dlg.RequestWindowFeature((int)WindowFeatures.NoTitle);
        dlg.SetCancelable(cancelable);
        dlg.SetCanceledOnTouchOutside(cancelable);

        var backdrop = new FrameLayout(activity);
        backdrop.SetBackgroundColor(Color.Argb(205, 0, 0, 0));
        int outerPad = Dp(activity, 20);
        backdrop.SetPadding(outerPad, outerPad, outerPad, outerPad);
        if (cancelable)
            backdrop.Click += (_, _) => dlg.Dismiss();

        var card = new LinearLayout(activity)
        {
            Orientation = Orientation.Vertical,
            Clickable = true
        };
        card.SetClipChildren(false);
        card.SetClipToPadding(false);
        card.Background = RoundedBox(
            theme.Parse(theme.Surface),
            Dp(activity, 18),
            theme.Parse(theme.Border),
            Math.Max(2, Dp(activity, 1.2f)));
        int p = Dp(activity, 20);
        card.SetPadding(p, p, p, p);

        // Header row
        var header = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        var titleCol = new LinearLayout(activity) { Orientation = Orientation.Vertical };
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

        // Scrollable body (unclipped!)
        var scroll = new ScrollView(activity);
        scroll.SetClipChildren(false);
        scroll.SetClipToPadding(false);
        var scrollLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f);
        scroll.LayoutParameters = scrollLp;
        var body = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        body.SetClipChildren(false);
        body.SetClipToPadding(false);
        body.SetPadding(Dp(activity, 4), Dp(activity, 8), Dp(activity, 4), Dp(activity, 8));
        buildBody(body, dlg);
        scroll.AddView(body);
        card.AddView(scroll);

        // Action footer
        if (actions != null && actions.Length > 0)
        {
            var footer = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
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

        int screenW = activity.Resources?.DisplayMetrics?.WidthPixels ?? 1080;
        int screenH = activity.Resources?.DisplayMetrics?.HeightPixels ?? 1080;
        int targetW = Math.Min(screenW - Dp(activity, 40), Dp(activity, maxWidthDp));
        var cardLp = new FrameLayout.LayoutParams(targetW, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center);
        backdrop.AddView(card, cardLp);

        dlg.SetContentView(backdrop);
        if (dlg.Window != null)
        {
            dlg.Window.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
            dlg.Window.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
            dlg.Window.ClearFlags(WindowManagerFlags.DimBehind);
            if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.R)
            {
                dlg.Window.SetDecorFitsSystemWindows(false);
                var ctrl = dlg.Window.InsetsController;
                ctrl?.Hide(WindowInsets.Type.StatusBars() | WindowInsets.Type.NavigationBars());
            }
        }

        card.Alpha = 0f;
        card.ScaleX = 0.95f;
        card.ScaleY = 0.95f;
        card.TranslationY = Dp(activity, 16);
        dlg.Show();
        card.Animate()
            ?.Alpha(1f).ScaleX(1f).ScaleY(1f).TranslationY(0f)
            .SetDuration(190)
            .SetInterpolator(new DecelerateInterpolator(1.8f))
            .Start();

        scroll.Post(() =>
        {
            int maxBodyH = (int)(screenH * 0.62f);
            if (scroll.Height > maxBodyH)
            {
                var lp = scroll.LayoutParameters!;
                lp.Height = maxBodyH;
                scroll.LayoutParameters = lp;
            }
        });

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
                    var tile = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
                    tile.SetGravity(GravityFlags.CenterVertical);
                    int tp = Dp(activity, 13);
                    tile.SetPadding(tp, tp, tp, tp);
                    AttachInteractiveLift(tile, theme, radiusDp: 12f, elevatedSurface: opt.Highlight, highlightedBorder: opt.Highlight);
                    var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                    lp.BottomMargin = Dp(activity, 8);
                    tile.LayoutParameters = lp;

                    if (opt.Icon.HasValue)
                    {
                        var badge = IconBadge(activity, opt.Icon.Value, opt.Highlight ? theme.Parse(theme.Primary) : theme.Parse(theme.TextSecondary), 34, 17);
                        ((LinearLayout.LayoutParams)badge.LayoutParameters!).RightMargin = Dp(activity, 12);
                        tile.AddView(badge);
                    }

                    var col = new LinearLayout(activity) { Orientation = Orientation.Vertical };
                    col.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
                    var tTv = TitleText(activity, theme, opt.Title, 14.5f);
                    if (opt.Highlight) tTv.SetTextColor(theme.Parse(theme.Primary));
                    col.AddView(tTv);
                    if (!string.IsNullOrWhiteSpace(opt.Subtitle))
                    {
                        var sTv = BodyText(activity, theme, opt.Subtitle, 12f);
                        sTv.SetPadding(0, Dp(activity, 2), 0, 0);
                        col.AddView(sTv);
                    }
                    tile.AddView(col);

                    tile.Click += (_, _) =>
                    {
                        dlg.Dismiss();
                        opt.OnClick();
                    };
                    body.AddView(tile);
                    AnimateRiseUp(tile, i, stepDelayMs: 20, travelDp: 12f);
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
