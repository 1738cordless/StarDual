using System;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Util;
using Android.Views;
using Android.Widget;
using ValleyDuo.Services;
using Orientation = Android.Widget.Orientation;

namespace ValleyDuo.UI;

/// <summary>
/// Handcrafted design system helpers for Valley Duo.
/// Keeps spacing, typography, hairline cedar borders, tactile buttons, and gamepad focus
/// consistent across portrait phones and landscape dual-screen handhelds.
/// </summary>
public static class UiKit
{
    public static int Dp(Context ctx, float dp)
        => (int)Math.Round(dp * (ctx.Resources?.DisplayMetrics?.Density ?? 2.5f));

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

    public static LinearLayout Card(Context ctx, ValleyTheme theme, int padDp = 16, bool elevated = false)
    {
        var card = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        int p = Dp(ctx, padDp);
        card.SetPadding(p, p, p, p);
        card.Background = RoundedBox(
            theme.Parse(elevated ? theme.SurfaceElevated : theme.Surface),
            Dp(ctx, 14),
            theme.Parse(theme.Border),
            Math.Max(1, Dp(ctx, 1)));
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.BottomMargin = Dp(ctx, 12);
        card.LayoutParameters = lp;
        return card;
    }

    public static TextView SectionHeader(Context ctx, ValleyTheme theme, string text, int topMarginDp = 8)
    {
        var tv = new TextView(ctx)
        {
            Text = text.ToUpperInvariant(),
            TextSize = 11.5f,
            LetterSpacing = 0.08f
        };
        tv.SetTextColor(theme.Parse(theme.TextMuted));
        tv.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.TopMargin = Dp(ctx, topMarginDp);
        lp.BottomMargin = Dp(ctx, 8);
        tv.LayoutParameters = lp;
        return tv;
    }

    public static TextView TitleText(Context ctx, ValleyTheme theme, string text, float sp = 18f)
    {
        var tv = new TextView(ctx) { Text = text, TextSize = sp };
        tv.SetTextColor(theme.Parse(theme.TextPrimary));
        tv.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        return tv;
    }

    public static TextView BodyText(Context ctx, ValleyTheme theme, string text, float sp = 13.5f, bool muted = false)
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
            TextSize = 11f,
            Gravity = GravityFlags.Center
        };
        tv.SetTextColor(fg);
        tv.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        tv.SetPadding(Dp(ctx, 10), Dp(ctx, 4), Dp(ctx, 10), Dp(ctx, 4));
        tv.Background = RoundedBox(bg, Dp(ctx, 20));
        return tv;
    }

    public static Button PrimaryButton(Context ctx, ValleyTheme theme, string text, Action onClick)
    {
        var btn = new Button(ctx)
        {
            Text = text,
            TextSize = 14f,
            Focusable = true
        };
        btn.SetAllCaps(false);
        btn.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        btn.SetTextColor(theme.Parse(theme.PrimaryText));
        btn.SetPadding(Dp(ctx, 20), Dp(ctx, 12), Dp(ctx, 20), Dp(ctx, 12));
        btn.SetMinimumHeight(Dp(ctx, 46));
        btn.Background = RippleRoundedBox(theme.Parse(theme.Primary), Color.Argb(60, 255, 255, 255), Dp(ctx, 12));
        btn.Click += (_, _) => onClick();
        return btn;
    }

    public static Button SecondaryButton(Context ctx, ValleyTheme theme, string text, Action onClick, bool danger = false)
    {
        var btn = new Button(ctx)
        {
            Text = text,
            TextSize = 13f,
            Focusable = true
        };
        btn.SetAllCaps(false);
        btn.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        var fg = danger ? theme.Parse(theme.Danger) : theme.Parse(theme.TextPrimary);
        var border = danger ? theme.Parse(theme.Danger) : theme.Parse(theme.Border);
        btn.SetTextColor(fg);
        btn.SetPadding(Dp(ctx, 16), Dp(ctx, 10), Dp(ctx, 16), Dp(ctx, 10));
        btn.SetMinimumHeight(Dp(ctx, 42));
        btn.Background = RippleRoundedBox(
            theme.Parse(theme.SurfaceElevated),
            Color.Argb(45, 223, 152, 65),
            Dp(ctx, 10),
            border,
            Math.Max(1, Dp(ctx, 1)));
        btn.Click += (_, _) => onClick();
        return btn;
    }

    public static LinearLayout ToggleRow(Context ctx, ValleyTheme theme, string title, string subtitle, bool initial, Action<bool> onChanged)
    {
        var row = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(0, Dp(ctx, 8), 0, Dp(ctx, 8));

        var left = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        left.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        left.AddView(TitleText(ctx, theme, title, 14.5f));
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var sub = BodyText(ctx, theme, subtitle, 12f);
            sub.SetPadding(0, Dp(ctx, 2), Dp(ctx, 12), 0);
            left.AddView(sub);
        }

        var sw = new Switch(ctx) { Checked = initial, Focusable = true };
        sw.CheckedChange += (_, e) => onChanged(e.IsChecked);

        row.AddView(left);
        row.AddView(sw);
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
        Action<float> onChanged)
    {
        var box = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        box.SetPadding(0, Dp(ctx, 8), 0, Dp(ctx, 8));

        var header = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);

        var lbl = TitleText(ctx, theme, title, 14f);
        lbl.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        var valTv = BodyText(ctx, theme, formatValue(current), 13f);
        valTv.SetTextColor(theme.Parse(theme.Primary));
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
        box.AddView(seek);
        return box;
    }

    public static View Divider(Context ctx, ValleyTheme theme)
    {
        var v = new View(ctx);
        v.SetBackgroundColor(theme.Parse(theme.Border));
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, Dp(ctx, 1)));
        lp.TopMargin = Dp(ctx, 6);
        lp.BottomMargin = Dp(ctx, 6);
        v.LayoutParameters = lp;
        return v;
    }

    public static EditText InputBox(Context ctx, ValleyTheme theme, string hint, string initialValue = "", bool password = false)
    {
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
        et.SetPadding(Dp(ctx, 14), Dp(ctx, 12), Dp(ctx, 14), Dp(ctx, 12));
        et.Background = RoundedBox(
            theme.Parse(theme.SurfaceElevated),
            Dp(ctx, 10),
            theme.Parse(theme.Border),
            Math.Max(1, Dp(ctx, 1)));
        return et;
    }

    public static ScrollView ScrollContainer(Context ctx, ValleyTheme theme, out LinearLayout content)
    {
        var scroll = new ScrollView(ctx) { FillViewport = true };
        scroll.SetBackgroundColor(theme.Parse(theme.Background));

        content = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        int pad = Dp(ctx, 16);
        content.SetPadding(pad, pad, pad, Dp(ctx, 28));
        scroll.AddView(content, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return scroll;
    }
}
