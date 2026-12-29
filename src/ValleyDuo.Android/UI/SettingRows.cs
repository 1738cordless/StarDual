using System;
using System.Collections.Generic;
using Android.Animation;
using Android.Content;
using Android.Graphics;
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
        var tv = UiKit.BodyText(ctx, theme, text, 12.5f);
        tv.SetTypeface(Typeface.Create("sans-serif-medium", TypefaceStyle.Normal), TypefaceStyle.Normal);
        tv.SetPadding(UiKit.Dp(ctx, 12), UiKit.Dp(ctx, first ? 4 : 22), UiKit.Dp(ctx, 12), UiKit.Dp(ctx, 6));
        return tv;
    }

    /// <summary>Adds rows with a thin line between them.</summary>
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

        var label = new TextView(ctx) { Text = action, TextSize = 13f };
        label.SetTypeface(Typeface.Create("sans-serif-medium", TypefaceStyle.Normal), TypefaceStyle.Normal);
        label.SetTextColor(theme.Parse(filled ? theme.PrimaryText : danger ? theme.Danger : theme.TextPrimary));
        if (filled)
        {
            label.SetPadding(UiKit.Dp(ctx, 14), UiKit.Dp(ctx, 7), UiKit.Dp(ctx, 14), UiKit.Dp(ctx, 7));
            label.Background = UiKit.RoundedBox(theme.Parse(theme.Primary), UiKit.Dp(ctx, UiKit.Corner));
        }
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
        row.AddView(sw, new LinearLayout.LayoutParams(UiKit.Dp(ctx, 38), UiKit.Dp(ctx, 22)) { LeftMargin = UiKit.Dp(ctx, 16) });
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
        seek.ProgressTintList = Android.Content.Res.ColorStateList.ValueOf(primary);
        seek.ThumbTintList = Android.Content.Res.ColorStateList.ValueOf(primary);
        seek.ProgressBackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(theme.Parse(theme.TextMuted));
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
        box.Background = UiKit.RoundedBox(theme.Parse(theme.Surface), UiKit.Dp(ctx, UiKit.Corner));
        foreach (var (id, label) in options)
        {
            bool on = string.Equals(id, selected, StringComparison.OrdinalIgnoreCase);
            var key = focusKeyPrefix + id;
            var tv = new TextView(ctx) { Text = label, TextSize = 13f, Gravity = GravityFlags.Center, Focusable = true, Clickable = true, Selected = false };
            UiKit.DisableSystemFocusWash(tv);
            tv.SetTypeface(Typeface.Create("sans-serif-medium", TypefaceStyle.Normal), TypefaceStyle.Normal);
            tv.SetTextColor(theme.Parse(on ? theme.PrimaryText : theme.TextSecondary));
            tv.SetPadding(UiKit.Dp(ctx, 4), UiKit.Dp(ctx, 11), UiKit.Dp(ctx, 4), UiKit.Dp(ctx, 11));
            var primary = theme.Parse(theme.Primary);
            tv.Background = on
                ? UiKit.SolidStateBox(ctx, primary, primary)
                : UiKit.FocusableStateBox(Color.Transparent, UiKit.FocusedFill(theme), Color.Transparent, primary,
                    UiKit.Dp(ctx, UiKit.Corner), 0, UiKit.Dp(ctx, 2), Color.Transparent);
            tv.ContentDescription = on ? $"{label}, chosen" : label;
            UiKit.SetFocusKey(tv, key);
            tv.Click += (_, _) => { if (!on) onPick(id, key); };
            box.AddView(tv, new LinearLayout.LayoutParams(0, WrapContent, 1f));
        }
        return box;
    }

    private static Android.Graphics.Drawables.Drawable Fill(Context ctx, ValleyTheme theme, bool focused) => focused
        ? UiKit.RoundedBox(UiKit.FocusedFill(theme), UiKit.Dp(ctx, UiKit.Corner), theme.Parse(theme.Primary), UiKit.Dp(ctx, 2))
        : UiKit.RoundedBox(Color.Transparent, UiKit.Dp(ctx, UiKit.Corner));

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
            _trackOff = UiKit.BlendColors(theme.Parse(theme.Border), theme.Parse(theme.TextMuted), 0.35f);
            _knobOff = theme.Parse(theme.IsDark ? theme.TextSecondary : theme.Surface);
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
            float w = Width, h = Height, r = h / 2f, gap = h * 0.15f;
            _paint.Color = UiKit.BlendColors(_trackOff, _trackOn, _at);
            canvas.DrawRoundRect(0, 0, w, h, r, r, _paint);
            _paint.Color = UiKit.BlendColors(_knobOff, _knobOn, _at);
            canvas.DrawCircle(r + (w - h) * _at, r, r - gap, _paint);
        }
    }
}
