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
public sealed record ActionMenuOption(string Title, string Subtitle, Action OnClick, bool Highlight = false);

/// <summary>
/// Handcrafted Valley Duo UI design system:
/// - True OLED & clean theme primitives
/// - Tactile rise-up & focus-lift micro-animations
/// - Custom themed modal sheets & action menus (ZERO stock Android AlertDialogs!)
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

    /// <summary>Staggered rise-up + fade-in micro-animation for grid tiles and cards.</summary>
    public static void AnimateRiseUp(View view, int index, int stepDelayMs = 26, float travelDp = 24f)
    {
        int delay = Math.Min(index, 14) * stepDelayMs;
        view.Alpha = 0f;
        view.TranslationY = Dp(view.Context!, travelDp);
        view.Animate()
            ?.Alpha(1f)
            .TranslationY(0f)
            .SetStartDelay(delay)
            .SetDuration(260)
            .SetInterpolator(new DecelerateInterpolator(1.8f))
            .Start();
    }

    /// <summary>Subtle lift & accent-border glow on D-pad focus or touch press (feels awesome on handhelds!).</summary>
    public static void AttachInteractiveLift(View view, ValleyTheme theme, float radiusDp = 14f, bool elevatedSurface = false)
    {
        var ctx = view.Context!;
        float r = Dp(ctx, radiusDp);
        int b = Math.Max(1, Dp(ctx, 1));
        int bFocus = Math.Max(2, Dp(ctx, 1.8f));
        var fill = theme.Parse(elevatedSurface ? theme.SurfaceElevated : theme.Surface);
        var normalBg = RippleRoundedBox(fill, Color.Argb(45, 229, 162, 67), r, theme.Parse(theme.Border), b);
        var focusedBg = RippleRoundedBox(theme.Parse(theme.SurfaceElevated), Color.Argb(60, 229, 162, 67), r, theme.Parse(theme.Primary), bFocus);

        view.Background = normalBg;
        view.Focusable = true;
        view.Clickable = true;

        view.FocusChange += (_, e) =>
        {
            view.Background = e.HasFocus ? focusedBg : normalBg;
            view.Animate()
                ?.ScaleX(e.HasFocus ? 1.028f : 1f)
                .ScaleY(e.HasFocus ? 1.028f : 1f)
                .TranslationY(e.HasFocus ? -Dp(ctx, 3) : 0f)
                .SetDuration(140)
                .SetInterpolator(new DecelerateInterpolator(1.5f))
                .Start();
        };

        view.Touch += (_, e) =>
        {
            if (e.Event?.ActionMasked == MotionEventActions.Down)
            {
                view.Animate()?.ScaleX(0.975f).ScaleY(0.975f).SetDuration(80).Start();
            }
            else if (e.Event?.ActionMasked is MotionEventActions.Up or MotionEventActions.Cancel)
            {
                float targetScale = view.HasFocus ? 1.028f : 1f;
                view.Animate()?.ScaleX(targetScale).ScaleY(targetScale).SetDuration(120).Start();
            }
            e.Handled = false;
        };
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
            TextSize = 11f,
            LetterSpacing = 0.10f
        };
        tv.SetTextColor(theme.Parse(theme.TextMuted));
        tv.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.TopMargin = Dp(ctx, topMarginDp);
        lp.BottomMargin = Dp(ctx, 8);
        tv.LayoutParameters = lp;
        return tv;
    }

    public static TextView TitleText(Context ctx, ValleyTheme theme, string text, float sp = 17f)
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

    public static Button PrimaryButton(Context ctx, ValleyTheme theme, string text, Action onClick)
    {
        var btn = new Button(ctx)
        {
            Text = text,
            TextSize = 13.5f,
            Focusable = true
        };
        btn.SetAllCaps(false);
        btn.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        btn.SetTextColor(theme.Parse(theme.PrimaryText));
        btn.SetPadding(Dp(ctx, 20), Dp(ctx, 11), Dp(ctx, 20), Dp(ctx, 11));
        btn.SetMinimumHeight(Dp(ctx, 44));
        btn.Background = RippleRoundedBox(theme.Parse(theme.Primary), Color.Argb(65, 255, 255, 255), Dp(ctx, 12));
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
        btn.SetPadding(Dp(ctx, 15), Dp(ctx, 9), Dp(ctx, 15), Dp(ctx, 9));
        btn.SetMinimumHeight(Dp(ctx, 40));
        btn.Background = RippleRoundedBox(
            theme.Parse(theme.SurfaceElevated),
            Color.Argb(45, 229, 162, 67),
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
        left.AddView(TitleText(ctx, theme, title, 14f));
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

    // ==================== CUSTOM THEMED CONSOLE MODALS (ZERO STOCK ANDROID POPUPS!) ====================

    public static Dialog ShowModal(
        Activity activity,
        string title,
        string? subtitle,
        Action<LinearLayout, Dialog> buildBody,
        ModalAction[]? actions = null,
        bool cancelable = true,
        int maxWidthDp = 500)
    {
        var theme = ThemeService.Active;
        var dlg = new Dialog(activity);
        dlg.RequestWindowFeature((int)WindowFeatures.NoTitle);
        dlg.SetCancelable(cancelable);
        dlg.SetCanceledOnTouchOutside(cancelable);

        var backdrop = new FrameLayout(activity);
        backdrop.SetBackgroundColor(Color.Argb(195, 0, 0, 0));
        int outerPad = Dp(activity, 20);
        backdrop.SetPadding(outerPad, outerPad, outerPad, outerPad);
        if (cancelable)
            backdrop.Click += (_, _) => dlg.Dismiss();

        var card = new LinearLayout(activity)
        {
            Orientation = Orientation.Vertical,
            Clickable = true
        };
        card.Background = RoundedBox(
            theme.Parse(theme.Surface),
            Dp(activity, 18),
            theme.Parse(theme.Border),
            Math.Max(1, Dp(activity, 1.2f)));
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
            var closeBtn = new TextView(activity)
            {
                Text = "✕",
                TextSize = 14f,
                Gravity = GravityFlags.Center,
                Clickable = true,
                Focusable = true
            };
            closeBtn.SetTextColor(theme.Parse(theme.TextSecondary));
            closeBtn.Background = RippleRoundedBox(theme.Parse(theme.SurfaceElevated), Color.Argb(45, 255, 255, 255), Dp(activity, 16));
            closeBtn.LayoutParameters = new LinearLayout.LayoutParams(Dp(activity, 32), Dp(activity, 32));
            closeBtn.Click += (_, _) => dlg.Dismiss();
            header.AddView(closeBtn);
        }
        card.AddView(header);
        card.AddView(Divider(activity, theme));

        // Scrollable body
        var scroll = new ScrollView(activity);
        var scrollLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f);
        scroll.LayoutParameters = scrollLp;
        var body = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        body.SetPadding(0, Dp(activity, 6), 0, Dp(activity, 6));
        buildBody(body, dlg);
        scroll.AddView(body);
        card.AddView(scroll);

        // Action footer
        if (actions != null && actions.Length > 0)
        {
            var footer = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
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
            // Keep exclusive fullscreen even while modal is open!
            if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.R)
            {
                dlg.Window.SetDecorFitsSystemWindows(false);
                var ctrl = dlg.Window.InsetsController;
                ctrl?.Hide(WindowInsets.Type.StatusBars() | WindowInsets.Type.NavigationBars());
            }
        }

        // Smooth rise-up + scale-in modal entrance
        card.Alpha = 0f;
        card.ScaleX = 0.94f;
        card.ScaleY = 0.94f;
        card.TranslationY = Dp(activity, 18);
        dlg.Show();
        card.Animate()
            ?.Alpha(1f).ScaleX(1f).ScaleY(1f).TranslationY(0f)
            .SetDuration(200)
            .SetInterpolator(new DecelerateInterpolator(1.8f))
            .Start();

        // Constrain max height dynamically after layout if very tall
        scroll.Post(() =>
        {
            int maxBodyH = (int)(screenH * 0.60f);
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
                    var tile = new LinearLayout(activity) { Orientation = Orientation.Vertical };
                    int tp = Dp(activity, 13);
                    tile.SetPadding(tp, tp, tp, tp);
                    AttachInteractiveLift(tile, theme, radiusDp: 12f, elevatedSurface: opt.Highlight);
                    var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                    lp.BottomMargin = Dp(activity, 8);
                    tile.LayoutParameters = lp;

                    var tTv = TitleText(activity, theme, opt.Title, 14.5f);
                    if (opt.Highlight) tTv.SetTextColor(theme.Parse(theme.Primary));
                    tile.AddView(tTv);
                    if (!string.IsNullOrWhiteSpace(opt.Subtitle))
                    {
                        var sTv = BodyText(activity, theme, opt.Subtitle, 12f);
                        sTv.SetPadding(0, Dp(activity, 2), 0, 0);
                        tile.AddView(sTv);
                    }
                    tile.Click += (_, _) =>
                    {
                        dlg.Dismiss();
                        opt.OnClick();
                    };
                    body.AddView(tile);
                    AnimateRiseUp(tile, i, stepDelayMs: 22, travelDp: 14f);
                }
            });
    }

    public static (Dialog Dialog, ProgressBar Bar, TextView Message, TextView SubText) ShowProgressModal(
        Activity activity,
        string title,
        string initialMessage,
        Action? onCancel = null)
    {
        var theme = ThemeService.Active;
        ProgressBar? barRef = null;
        TextView? msgRef = null;
        TextView? subRef = null;

        var actions = onCancel != null
            ? new[] { new ModalAction("Cancel", onCancel, DismissOnClick: false) }
            : null;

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
