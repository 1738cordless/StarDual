using System;
using Android.Animation;
using Android.Content;
using Android.Graphics;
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
    private const int ScrollStopTagId = 0x7F0A1235;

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

    /// <summary>The icon hops up a little while its card has the focus. It only moves, because scaling would make its
    /// pixels uneven.</summary>
    public static void AttachFocusHop(View card, View icon)
    {
        int up = UiKit.Dp(card.Context!, 4);
        card.FocusChange += (_, e) =>
            icon.Animate()?.TranslationY(e.HasFocus ? -up : 0f).SetDuration(e.HasFocus ? 200 : 120).SetInterpolator(Settle).Start();
    }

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

    // ==================== Home screen ====================

    /// <summary>
    /// The picture stays put behind the page. Scrolling down blurs and darkens it, by fading in a blurred copy, and
    /// takes the first page's text away.
    /// </summary>
    public static void AttachBackdrop(ScrollView scroll, View art, View blurred, View firstPage, int pageHeight)
    {
        if (!UiKit.SuppressEntranceAnimations && Enabled)
        {
            art.ScaleX = art.ScaleY = 1.05f;
            art.Animate()?.ScaleX(1f).ScaleY(1f).SetDuration(1100).SetInterpolator(Settle).Start();
        }
        void Show(int y)
        {
            float t = Math.Clamp(y / (pageHeight * 0.8f), 0f, 1f);
            blurred.Alpha = t;
            blurred.Visibility = t > 0f ? ViewStates.Visible : ViewStates.Invisible;
            firstPage.Alpha = Math.Clamp(1f - t * 1.6f, 0f, 1f);
        }
        Show(0);
        scroll.ScrollChange += (_, e) => Show(e.ScrollY);
    }

    /// <summary>Focusing <paramref name="view"/> scrolls to the top of <paramref name="section"/>, instead of just far
    /// enough to show the view. Null means the top of the page.</summary>
    public static void StopsAt(View view, View? section) => view.SetTag(ScrollStopTagId, section ?? view);

    /// <summary>Where to scroll to for a view set up with <see cref="StopsAt"/>. Null when it wasn't, or when it
    /// wouldn't fit on the screen from there.</summary>
    public static int? PageStop(View view, ScrollView scroll)
    {
        if (view.GetTag(ScrollStopTagId) is not View section || scroll.GetChildAt(0) is not ViewGroup page) return null;
        int Top(View v)
        {
            var area = new Rect(0, 0, v.Width, v.Height);
            page.OffsetDescendantRectToMyCoords(v, area);
            return area.Top;
        }
        int stop = ReferenceEquals(section, view) || section.Equals(view) ? 0 : Top(section);
        return Top(view) + view.Height <= stop + scroll.Height ? stop : null;
    }
}
