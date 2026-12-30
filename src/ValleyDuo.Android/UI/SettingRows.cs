using System;
using System.Collections.Generic;
using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Views;
using Android.Widget;
using ValleyDuo.Services;
using Orientation = Android.Widget.Orientation;

namespace ValleyDuo.UI;

/// <summary>The plain rows a settings page is made of: a name on the left, a value or an action on the right.</summary>
public static class SettingRows
{
    private const int MatchParent = ViewGroup.LayoutParams.MatchParent;
    private const int WrapContent = ViewGroup.LayoutParams.WrapContent;

    public static TextView GroupTitle(Context ctx, ValleyTheme theme, string text, bool first = false)
    {
        var tv = UiKit.BodyText(ctx, theme, text, 13f);
        tv.SetTypeface(UiKit.Medium, TypefaceStyle.Normal);
        tv.SetPadding(UiKit.Dp(ctx, 16), UiKit.Dp(ctx, first ? 4 : 26), UiKit.Dp(ctx, 16), UiKit.Dp(ctx, 8));
        return tv;
    }

    /// <summary>Adds rows with a small gap between them.</summary>
    public static void AddRows(LinearLayout parent, ValleyTheme theme, params View?[] rows)
    {
        bool any = false;
        foreach (var row in rows)
        {
            if (row == null) continue;
            if (any) parent.AddView(UiKit.RowDivider(parent.Context!, theme));
            parent.AddView(row, new LinearLayout.LayoutParams(MatchParent, WrapContent));
            any = true;
        }
    }

    /// <summary>A row that only tells something.</summary>
    public static LinearLayout Info(Context ctx, ValleyTheme theme, string title, string detail, bool wrong = false)
        => UiKit.PlainRow(ctx, theme, null, title, detail, detailColor: wrong ? theme.Parse(theme.Danger) : null, stacked: true);

    /// <summary>A row that does something when pressed. The label on the right says what.</summary>
    public static LinearLayout Action(Context ctx, ValleyTheme theme, string title, string detail, string action, Action onClick,
        string focusKey, bool filled = false, bool danger = false)
    {
        var row = UiKit.PlainRow(ctx, theme, null, title, detail, onClick, focusKey, stacked: true);

        // Looks like a button, but the whole row is what gets pressed, so it lights up with the row.
        var red = theme.Parse(theme.Danger);
        var label = new TextView(ctx) { Text = action, TextSize = 13.5f, DuplicateParentStateEnabled = true };
        label.SetTypeface(UiKit.Medium, TypefaceStyle.Normal);
        label.SetTextColor(UiKit.FocusColors(danger ? red : theme.Parse(theme.TextPrimary),
            theme.Parse(danger && !theme.IsDark ? theme.Surface : theme.PrimaryText)));
        label.SetPadding(UiKit.Dp(ctx, 16), UiKit.Dp(ctx, 8), UiKit.Dp(ctx, 16), UiKit.Dp(ctx, 8));
        label.Background = UiKit.ButtonBox(filled ? UiKit.WithAlpha(theme.Parse(theme.Primary), theme.IsDark ? 0.30f : 0.22f) : UiKit.ButtonFill(theme),
            danger ? red : theme.Parse(theme.Primary));
        row.AddView(label, new LinearLayout.LayoutParams(WrapContent, WrapContent) { LeftMargin = UiKit.Dp(ctx, 16) });
        row.ContentDescription = $"{title}. {detail}. {action}";
        return row;
    }

    public static LinearLayout Toggle(Context ctx, ValleyTheme theme, string title, string detail, bool initial, Action<bool> onChanged, string? focusKey)
    {
        var sw = new SwitchView(ctx, theme, initial);
        LinearLayout row = null!;
        void Describe() => row.ContentDescription = $"{title}, {(sw.On ? "on" : "off")}. {detail}";
        row = UiKit.PlainRow(ctx, theme, null, title, detail, () =>
        {
            sw.Flip();
            Describe();
            onChanged(sw.On);
        }, focusKey, stacked: true);
        row.AddView(sw, new LinearLayout.LayoutParams(UiKit.Dp(ctx, 46), UiKit.Dp(ctx, 26)) { LeftMargin = UiKit.Dp(ctx, 16) });
        Describe();
        return row;
    }

    public static LinearLayout Slider(Context ctx, ValleyTheme theme, string title, float min, float max, float current,
        Func<float, string> format, Action<float> onChanged, string? focusKey)
    {
        var primary = theme.Parse(theme.Primary);
        var row = UiKit.PlainRow(ctx, theme, null, title, null, stacked: true);
        var normal = Fill(ctx, theme, focused: false);
        var focused = Fill(ctx, theme, focused: true);
        row.Background = normal;

        var seek = new SeekBar(ctx)
        {
            Max = 100,
            Progress = (int)Math.Clamp(Math.Round((current - min) / (max - min) * 100f), 0, 100),
            Focusable = true,
            ContentDescription = title
        };
        UiKit.DisableSystemFocusWash(seek);
        seek.SplitTrack = false;
        seek.ProgressDrawable = Track(ctx, theme);
        seek.SetThumb(Knob(ctx, primary));
        seek.ThumbOffset = 0;
        seek.FocusChange += (_, e) => row.Background = e.HasFocus ? focused : normal;
        if (!string.IsNullOrEmpty(focusKey)) UiKit.SetFocusKey(seek, focusKey);
        // Share the width with the name, so a narrow screen can't squeeze either of them away.
        row.AddView(seek, new LinearLayout.LayoutParams(0, WrapContent, 1f));

        var value = new TextView(ctx) { Text = format(current), TextSize = 13f, Gravity = GravityFlags.End };
        value.SetTextColor(theme.Parse(theme.TextPrimary));
        row.AddView(value, new LinearLayout.LayoutParams(UiKit.Dp(ctx, 50), WrapContent));

        seek.ProgressChanged += (_, e) =>
        {
            if (!e.FromUser) return;
            float v = min + e.Progress / 100f * (max - min);
            value.Text = format(v);
            onChanged(v);
        };
        return row;
    }

    /// <summary>One choice out of a few, side by side.</summary>
    public static LinearLayout Choice(Context ctx, ValleyTheme theme, IReadOnlyList<(string Id, string Label)> options, string selected,
        string focusKeyPrefix, Action<string, string> onPick)
    {
        var box = new LinearLayout(ctx) { Orientation = Orientation.Horizontal, Focusable = false };
        UiKit.DisableSystemFocusWash(box);
        box.Background = UiKit.RoundedBox(UiKit.Glass(theme, 0.08f), UiKit.Dp(ctx, 999));
        foreach (var (id, label) in options)
        {
            bool on = string.Equals(id, selected, StringComparison.OrdinalIgnoreCase);
            var key = focusKeyPrefix + id;
            var tv = new TextView(ctx) { Text = label, TextSize = 13f, Gravity = GravityFlags.Center, Focusable = true, Clickable = true, Selected = false };
            UiKit.DisableSystemFocusWash(tv);
            tv.SetTypeface(UiKit.Medium, TypefaceStyle.Normal);
            var ink = UiKit.FocusColors(on ? theme.Parse(theme.TextPrimary) : UiKit.Glass(theme, 0.6f), theme.Parse(theme.PrimaryText));
            tv.SetTextColor(ink);
            tv.SetSingleLine(true);
            tv.Ellipsize = TextUtils.TruncateAt.End;
            tv.SetPadding(UiKit.Dp(ctx, 6), UiKit.Dp(ctx, 11), UiKit.Dp(ctx, 6), UiKit.Dp(ctx, 11));
            tv.Background = UiKit.ButtonBox(on ? UiKit.Glass(theme, 0.18f) : Color.Transparent, theme.Parse(theme.Primary));
            tv.ContentDescription = on ? $"{label}, chosen" : label;
            UiKit.SetFocusKey(tv, key);
            tv.Click += (_, _) => { if (!on) onPick(id, key); };
            box.AddView(tv, new LinearLayout.LayoutParams(0, WrapContent, 1f));
        }
        return box;
    }

    private static Drawable Fill(Context ctx, ValleyTheme theme, bool focused)
        => UiKit.RoundedBox(focused ? UiKit.RowFocus(theme) : Color.Transparent, UiKit.Dp(ctx, UiKit.Corner));

    private static Drawable Track(Context ctx, ValleyTheme theme)
    {
        int height = UiKit.Dp(ctx, 5);
        var filled = new ClipDrawable(UiKit.RoundedBox(theme.Parse(theme.Primary), height), GravityFlags.Start, ClipDrawableOrientation.Horizontal);
        var layers = new LayerDrawable(new Drawable[] { UiKit.RoundedBox(UiKit.Glass(theme, 0.2f), height), filled });
        layers.SetId(0, Android.Resource.Id.Background);
        layers.SetId(1, Android.Resource.Id.Progress);
        for (int i = 0; i < 2; i++)
        {
            layers.SetLayerHeight(i, height);
            layers.SetLayerGravity(i, GravityFlags.CenterVertical | GravityFlags.FillHorizontal);
        }
        return layers;
    }

    private static Drawable Knob(Context ctx, Color color)
    {
        int size = UiKit.Dp(ctx, 18);
        var knob = UiKit.RoundedBox(color, size);
        knob.SetSize(size, size);
        return knob;
    }

    /// <summary>A switch in the theme's own colours. The row around it takes the press.</summary>
    private sealed class SwitchView : View
    {
        private readonly Paint _paint = new(PaintFlags.AntiAlias);
        private readonly Color _trackOn, _trackOff, _knobOn, _knobOff;
        private float _at;
        private ValueAnimator? _move;

        public bool On { get; private set; }

        public SwitchView(Context ctx, ValleyTheme theme, bool on) : base(ctx)
        {
            On = on;
            _at = on ? 1f : 0f;
            _trackOn = theme.Parse(theme.Primary);
            _knobOn = theme.Parse(theme.PrimaryText);
            _trackOff = UiKit.BlendColors(theme.Parse(theme.SurfaceElevated), theme.Parse(theme.TextPrimary), 0.22f);
            _knobOff = theme.Parse(theme.IsDark ? theme.TextPrimary : theme.Surface);
        }

        public void Flip()
        {
            On = !On;
            _move?.Cancel();
            float to = On ? 1f : 0f;
            if (!UiMotion.Enabled)
            {
                _at = to;
                Invalidate();
                return;
            }
            _move = ValueAnimator.OfFloat(_at, to)!;
            _move.SetDuration(130);
            _move.Update += (_, e) =>
            {
                _at = (float)e.Animation.AnimatedValue!;
                Invalidate();
            };
            _move.Start();
        }

        protected override void OnDraw(Canvas canvas)
        {
            float w = Width, h = Height, r = h / 2f, gap = h * 0.13f;
            _paint.Color = UiKit.BlendColors(_trackOff, _trackOn, _at);
            canvas.DrawRoundRect(0, 0, w, h, r, r, _paint);
            _paint.Color = UiKit.BlendColors(_knobOff, _knobOn, _at);
            canvas.DrawCircle(r + (w - h) * _at, r, r - gap, _paint);
        }
    }
}
