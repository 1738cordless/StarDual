using System;
using Android.Animation;
using Android.Content;
using Android.Runtime;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;

namespace ValleyDuo.UI;

public enum PageMove { None, Forward, Back }

/// <summary>
/// The launcher's shared animations. They only move, fade or scale whole views, which the GPU does without redrawing,
/// and never blend two pages at half strength, because that looks like ghosting on a fast OLED.
/// </summary>
public static class UiMotion
{
    private const int ScrollTopTagId = 0x7F0A1235;

    private static readonly IInterpolator Settle = new PathInterpolator(0.2f, 0.9f, 0.25f, 1f);
    private static readonly IInterpolator Leave = new AccelerateInterpolator(1.4f);

    /// <summary>False when the person turned animations off in Android's settings.</summary>
    public static bool Enabled
        => !OperatingSystem.IsAndroidVersionAtLeast(26) || ValueAnimator.AreAnimatorsEnabled();

    // ==================== Buttons and cards ====================

    /// <summary>The view dips a little while pressed.</summary>
    public static void AttachPress(View view)
        => view.StateListAnimator = AnimatorInflater.LoadStateListAnimator(view.Context!, Resource.Animator.press_feedback);

    /// <summary>Clicks a view for the A button, showing the same press as a finger would.</summary>
    public static void ClickWithPress(View view)
    {
        view.Pressed = true;
        view.PostDelayed(() => { try { view.Pressed = false; } catch (ObjectDisposedException) { } }, 90);
        view.PerformClick();
    }

    /// <summary>The icon grows a little while its card has the focus. The card itself stays still, so its text stays sharp.</summary>
    public static void AttachFocusPop(View card, View icon)
        => card.FocusChange += (_, e) =>
        {
            float scale = e.HasFocus ? 1.1f : 1f;
            icon.Animate()?.ScaleX(scale).ScaleY(scale).SetDuration(e.HasFocus ? 200 : 120).SetInterpolator(Settle).Start();
        };

    // ==================== Pages ====================

    /// <summary>
    /// Swaps the page. The old one is only painted on top while it fades, so it can't take the focus or a tap meant
    /// for the new one.
    /// </summary>
    public static void SwapPage(FrameLayout host, View next, PageMove move)
    {
        var overlay = host.Overlay.JavaCast<ViewGroupOverlay>();
        overlay?.Clear();

        var old = host.ChildCount > 0 ? host.GetChildAt(0) : null;
        host.RemoveAllViews();
        host.AddView(next, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        if (move == PageMove.None || !Enabled) return;

        int shift = UiKit.Dp(host.Context!, move == PageMove.Forward ? 28 : -28);
        next.TranslationX = shift;
        next.Animate()?.TranslationX(0f).SetDuration(240).SetInterpolator(Settle).WithLayer().Start();

        if (old == null || overlay == null) return;
        overlay.Add(old);
        old.Animate()?.Alpha(0f).TranslationX(-shift * 0.5f).SetDuration(110).SetInterpolator(Leave).WithLayer()
            .WithEndAction(new Java.Lang.Runnable(() => overlay.Remove(old))).Start();
    }

    // ==================== Pop-ups ====================

    public static void OpenPopup(View backdrop, View card)
    {
        if (!Enabled) return;
        backdrop.Alpha = 0f;
        backdrop.Animate()?.Alpha(1f).SetDuration(140).Start();
        card.ScaleX = card.ScaleY = 0.95f;
        card.TranslationY = UiKit.Dp(card.Context!, 10);
        card.Animate()?.ScaleX(1f).ScaleY(1f).TranslationY(0f).SetDuration(220).SetInterpolator(Settle).Start();
    }

    /// <summary>Always runs <paramref name="done"/>, straight away when nothing can be animated.</summary>
    public static void ClosePopup(View? backdrop, View? card, Action done)
    {
        if (!Enabled || backdrop is not { IsAttachedToWindow: true } || card == null)
        {
            done();
            return;
        }
        card.Animate()?.ScaleX(0.97f).ScaleY(0.97f).SetDuration(100).SetInterpolator(Leave).Start();
        backdrop.Animate()?.Alpha(0f).SetDuration(100).Start();
        // Not an end action: those are skipped if the animation gets cancelled, and the pop-up has to close.
        backdrop.PostDelayed(done, 110);
    }

    // ==================== Home banner ====================

    /// <summary>The picture settles into place and scrolls slower than the page; the text on it fades as it leaves.</summary>
    public static void AttachBannerDepth(ScrollView scroll, View art, View content, int bannerHeight)
    {
        if (!UiKit.SuppressEntranceAnimations && Enabled)
        {
            art.ScaleX = art.ScaleY = 1.06f;
            art.Animate()?.ScaleX(1f).ScaleY(1f).SetDuration(900).SetInterpolator(Settle).Start();
        }
        scroll.ScrollChange += (_, e) =>
        {
            float y = Math.Clamp(e.ScrollY, 0, bannerHeight);
            art.TranslationY = y * 0.35f;
            content.Alpha = 1f - 0.6f * y / bannerHeight;
        };
    }

    /// <summary>Focusing this view scrolls the page all the way up instead of just far enough to show the view.</summary>
    public static void ScrollsToTop(View view) => view.SetTag(ScrollTopTagId, "1");

    public static bool WantsTop(View view) => view.GetTag(ScrollTopTagId) != null;
}
