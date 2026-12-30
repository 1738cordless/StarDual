using System;
using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Runtime;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using ValleyDuo.Services;

namespace ValleyDuo.UI;

public enum PageMove { None, Forward, Back }

/// <summary>
/// The launcher's shared animations. They only move, fade or scale whole views, which the GPU does without redrawing,
/// and never blend two pages at half strength, because that looks like ghosting on a fast OLED.
/// </summary>
public static class UiMotion
{
    private const int ScrollStopTagId = 0x7F0A1235;

    /// <summary>For anything arriving: quick at first, then coming to rest softly.</summary>
    public static readonly IInterpolator Settle = new PathInterpolator(0.2f, 0.9f, 0.25f, 1f);
    /// <summary>For anything going away.</summary>
    public static readonly IInterpolator Leave = new AccelerateInterpolator(1.4f);

    /// <summary>False when the person turned animations off, here or in Android's settings. Check it before every
    /// animation, and put things straight where they belong when it's false.</summary>
    public static bool Enabled
        => !ConfigManager.Current.ReduceAnimations && (!OperatingSystem.IsAndroidVersionAtLeast(26) || ValueAnimator.AreAnimatorsEnabled());

    // ==================== Single views ====================

    /// <summary>Fades a view in from nothing.</summary>
    public static void FadeIn(View view, int ms = 180)
    {
        view.Animate()?.Cancel();
        view.Alpha = Enabled ? 0f : 1f;
        if (Enabled) view.Animate()?.Alpha(1f).SetStartDelay(0).SetDuration(ms).Start();
    }

    /// <summary>Takes a view away after a while, for hints.</summary>
    public static void FadeOutLater(View view, int afterMs, int ms = 500)
    {
        view.Animate()?.Cancel();
        if (Enabled)
        {
            view.Animate()?.Alpha(0f).SetStartDelay(afterMs).SetDuration(ms).Start();
            return;
        }
        // Android leaves out the delay too when its own animations are off, so the hint would never be seen.
        var turn = new Java.Lang.String("hint");
        view.Tag = turn;
        view.PostDelayed(() => { if (ReferenceEquals(turn, view.Tag)) view.Alpha = 0f; }, afterMs);
    }

    /// <summary>The views in a column or row come up one after another.</summary>
    public static void RiseIn(ViewGroup parent, int stepDelayMs = 24)
    {
        for (int i = 0; i < parent.ChildCount; i++)
            if (parent.GetChildAt(i) is { } child) UiKit.AnimateRiseUp(child, i, stepDelayMs);
    }

    /// <summary>For content that was just replaced in place, such as another section. It comes in from the side the
    /// person is moving to: from the right or below when going forward.</summary>
    public static void SwapContent(View content, bool forward, bool vertical = false)
    {
        content.Animate()?.Cancel();
        content.Alpha = 1f;
        content.TranslationX = content.TranslationY = 0f;
        if (UiKit.SuppressEntranceAnimations || !Enabled) return;
        int from = UiKit.Dp(content.Context!, forward ? 26 : -26);
        content.Alpha = 0f;
        if (vertical) content.TranslationY = from; else content.TranslationX = from;
        content.Animate()?.Alpha(1f).TranslationX(0f).TranslationY(0f).SetStartDelay(0).SetDuration(260).SetInterpolator(Settle).WithLayer().Start();
    }

    /// <summary>Puts another picture in an image view, fading from the old one.</summary>
    public static void ChangePicture(ImageView view, Drawable picture, int ms = 320)
    {
        if (!Enabled)
        {
            view.SetImageDrawable(picture);
            return;
        }
        var fade = new TransitionDrawable(new[] { view.Drawable is TransitionDrawable old ? old.GetDrawable(1)! : view.Drawable ?? new ColorDrawable(Color.Transparent), picture });
        view.SetImageDrawable(fade);
        fade.StartTransition(ms);
    }

    /// <summary>Moves a progress bar on without a jump.</summary>
    public static void SetProgress(ProgressBar bar, int percent) => bar.SetProgress(percent, Enabled);

    /// <summary>Runs once, after the layout and before anything is drawn.</summary>
    public static void BeforeNextFrame(View view, Action action)
    {
        view.ViewTreeObserver?.AddOnPreDrawListener(new OncePreDraw(view, action));
        view.Invalidate();
    }

    private sealed class OncePreDraw : Java.Lang.Object, ViewTreeObserver.IOnPreDrawListener
    {
        private readonly View _view;
        private readonly Action _action;

        public OncePreDraw(View view, Action action)
        {
            _view = view;
            _action = action;
        }

        public bool OnPreDraw()
        {
            _view.ViewTreeObserver?.RemoveOnPreDrawListener(this);
            _action();
            return true;
        }
    }

    // ==================== Scrolling ====================

    /// <summary>Scrolls there at once and ends any movement.</summary>
    public static void JumpTo(ScrollView scroll, int y)
    {
        if (scroll is GlideScrollView glide) glide.JumpTo(y);
        else scroll.ScrollTo(0, y);
    }

    public static void GlideTo(ScrollView scroll, int y)
    {
        if (scroll is GlideScrollView glide) glide.GlideTo(y);
        else if (Enabled) scroll.SmoothScrollTo(0, y);
        else scroll.ScrollTo(0, y);
    }

    public static void GlideBy(ScrollView scroll, int dy) => GlideTo(scroll, RestingY(scroll) + dy);

    /// <summary>Where the page will be once it stops moving.</summary>
    public static int RestingY(ScrollView scroll) => scroll is GlideScrollView glide ? glide.RestingY : scroll.ScrollY;

    // ==================== Buttons and cards ====================

    /// <summary>The view dips a little while pressed.</summary>
    public static void AttachPress(View view)
        => view.StateListAnimator = !Enabled ? null : AnimatorInflater.LoadStateListAnimator(view.Context!, Resource.Animator.press_feedback);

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
        {
            if (!Enabled)
            {
                icon.TranslationY = 0f;
                return;
            }
            icon.Animate()?.TranslationY(e.HasFocus ? -up : 0f).SetDuration(e.HasFocus ? 200 : 120).SetInterpolator(Settle).Start();
        };
    }

    // ==================== Pages ====================

    private static long _pageStillAt;

    /// <summary>Runs something that rebuilds the page, but not in the middle of a page change, which would cut it off.</summary>
    public static void WhenPageIsStill(View host, Action action)
    {
        long wait = _pageStillAt - Android.OS.SystemClock.UptimeMillis();
        if (wait <= 0) action();
        else host.PostDelayed(() => WhenPageIsStill(host, action), wait);
    }

    /// <summary>
    /// Swaps the page. Going into a page moves towards it: the old one grows a little as it goes and the new one comes
    /// up from below. Going back does the opposite. The old one is gone before the new one can be read, so they never
    /// ghost. It is only painted on top while it fades, so it can't take the focus or a tap meant for the new one.
    /// </summary>
    public static void SwapPage(FrameLayout host, View next, PageMove move)
    {
        var overlay = host.Overlay.JavaCast<ViewGroupOverlay>();
        overlay?.Clear();

        var old = host.ChildCount > 0 ? host.GetChildAt(0) : null;
        host.RemoveAllViews();
        host.AddView(next, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        if (move == PageMove.None || !Enabled) return;

        bool into = move == PageMove.Forward;
        const int leave = 130, arrive = 320, gap = 80;
        _pageStillAt = Android.OS.SystemClock.UptimeMillis() + gap + arrive + 40;

        next.Alpha = 0f;
        if (into) next.TranslationY = UiKit.Dp(host.Context!, 26);
        else next.ScaleX = next.ScaleY = 1.03f;
        next.Animate()?.Alpha(1f).TranslationY(0f).ScaleX(1f).ScaleY(1f)
            .SetStartDelay(old == null ? 0 : gap).SetDuration(arrive).SetInterpolator(Settle).WithLayer().Start();

        if (old == null || overlay == null) return;
        overlay.Add(old);
        old.Animate()?.Cancel();
        var going = old.Animate()?.Alpha(0f).SetStartDelay(0).SetDuration(leave).SetInterpolator(Leave).WithLayer()
            .WithEndAction(new Java.Lang.Runnable(() => overlay.Remove(old)));
        if (into) going?.ScaleX(1.03f).ScaleY(1.03f);
        else going?.TranslationY(UiKit.Dp(host.Context!, 26));
        going?.Start();
    }

    /// <summary>The launcher goes dark and moves in a little before the game takes over.</summary>
    public static void LeaveForGame(View shell, Action done)
    {
        if (!Enabled)
        {
            done();
            return;
        }
        shell.Animate()?.Cancel(); // or it would keep the layer of an animation still running
        shell.Animate()?.Alpha(0f).ScaleX(1.05f).ScaleY(1.05f).SetStartDelay(0).SetDuration(280).SetInterpolator(Leave).WithLayer().Start();
        shell.PostDelayed(done, 280);
    }

    public static void ComeBackFromGame(View shell)
    {
        shell.Animate()?.Cancel();
        if (Enabled) shell.Animate()?.Alpha(1f).ScaleX(1f).ScaleY(1f).SetStartDelay(0).SetDuration(420).SetInterpolator(Settle).WithLayer().Start();
        else shell.Alpha = shell.ScaleX = shell.ScaleY = 1f;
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
    /// The picture stays put behind the page. Scrolling down moves in on it a little, blurs and darkens it by fading in
    /// a blurred copy, takes the first page's text away and brings up the second page row by row. All of it follows the
    /// scroll position, so going back up is the same movement in reverse.
    /// </summary>
    public static void AttachBackdrop(ScrollView scroll, View art, View blurred, View firstPage, int pageHeight, ViewGroup? secondPage = null)
    {
        var glide = scroll as GlideScrollView;
        if (glide is { FirstPageHeight: 0 }) glide.FirstPageHeight = pageHeight;
        float entrance = 1f;
        int rise = UiKit.Dp(scroll.Context!, 22), step = UiKit.Dp(scroll.Context!, 12);
        // Drawn once and then moved as a picture. Fading a group is slow without it.
        blurred.SetLayerType(LayerType.Hardware, null);

        void Show(int y)
        {
            float t = Math.Clamp(y / (float)Math.Max(1, glide?.FirstPageHeight ?? pageHeight), 0f, 1f);
            bool moving = t > 0f && t < 1f, move = Enabled;
            blurred.Alpha = Math.Clamp(t * 1.25f, 0f, 1f);
            blurred.Visibility = t > 0f ? ViewStates.Visible : ViewStates.Invisible;
            art.ScaleX = art.ScaleY = entrance * (move ? 1f + 0.06f * t : 1f);
            blurred.ScaleX = blurred.ScaleY = move ? 1f + 0.06f * t : 1f;

            Layer(firstPage, moving);
            firstPage.Alpha = Math.Clamp(1f - t * 1.8f, 0f, 1f);
            if (secondPage == null) return;
            Layer(secondPage, moving);
            secondPage.Alpha = Math.Clamp(t * 1.6f - 0.35f, 0f, 1f);
            float left = move ? (1f - t) * (1f - t) : 0f;
            for (int i = 0; i < secondPage.ChildCount; i++)
                if (secondPage.GetChildAt(i) is { } row) row.TranslationY = left * (rise + step * i);
        }

        static void Layer(View view, bool on)
        {
            var type = on && Enabled ? LayerType.Hardware : LayerType.None;
            if (view.LayerType != type) view.SetLayerType(type, null);
        }

        if (!UiKit.SuppressEntranceAnimations && Enabled)
        {
            entrance = 1.06f;
            var arrive = ValueAnimator.OfFloat(entrance, 1f)!;
            arrive.SetDuration(1200);
            arrive.SetInterpolator(Settle);
            arrive.Update += (_, e) =>
            {
                entrance = (float)e.Animation!.AnimatedValue!;
                Show(scroll.ScrollY);
            };
            arrive.Start();
        }
        Show(scroll.ScrollY);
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
