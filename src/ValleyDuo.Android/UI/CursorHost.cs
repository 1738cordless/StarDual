using System;
using System.Collections.Generic;
using Android.Content;
using Android.Graphics;
using Android.Runtime;
using Android.Views;
using Android.Widget;

namespace ValleyDuo.UI;

/// <summary>A page that knows best where its cursor belongs, such as a list whose cards are swapped while they load.</summary>
public interface ICursorPage
{
    /// <param name="key">The focus key of the view it was on.</param>
    /// <returns>False to let the <see cref="CursorHost"/> find the place.</returns>
    bool RestoreCursor(string? key);
}

/// <summary>
/// Holds the open page and keeps the controller's cursor where the person left it. When the focused view goes away,
/// for example because a list is filled again, Android moves the focus to the first button on the page. This view turns
/// that down, and puts the focus back before the next frame is drawn: on the view with the same focus key, or else on
/// the one nearest to where the cursor was.
/// </summary>
public sealed class CursorHost : FrameLayout, ViewTreeObserver.IOnPreDrawListener
{
    private readonly int[] _at = new int[2];
    private string? _key;
    private Rect? _place;
    private bool _lost, _changingPage, _touching;
    private ViewTreeObserver? _observer;

    public CursorHost(Context ctx) : base(ctx)
    {
        Focusable = false;
        FocusableInTouchMode = false;
        UiKit.DisableSystemFocusWash(this);
    }

    /// <summary>Call before swapping the page. The cursor then waits for the new page to say where it starts.</summary>
    /// <param name="samePage">Whether this is the same page built again, so the cursor should stay where it is.</param>
    public void PageChanging(bool samePage)
    {
        _changingPage = true;
        if (samePage) return;
        _key = null;
        _place = null;
    }

    /// <summary>The new page is in place. Puts the cursor back if nothing has taken it yet.</summary>
    public void PageReady()
    {
        _changingPage = false;
        if (FindFocus() == null) PutBack();
    }

    /// <summary>The person moves with the controller again. After a touch the cursor isn't put back until then, because
    /// that would work against a finger scrolling. Android's own touch mode doesn't tell: sticks don't end it.</summary>
    public void ControllerUsed() => _touching = false;

    public override bool DispatchTouchEvent(MotionEvent? e)
    {
        _touching = true;
        return base.DispatchTouchEvent(e);
    }

    // Both of these are Android picking a view by itself. Everything the person does focuses its view directly.
    protected override bool OnRequestFocusInDescendants(int direction, Rect? previouslyFocusedRect)
    {
        _lost = true;
        Invalidate();
        return false;
    }

    public override void FocusableViewAvailable(View? v)
    {
        if (FindFocus() == null) _lost = true;
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        _observer = ViewTreeObserver;
        _observer?.AddOnPreDrawListener(this);
    }

    protected override void OnDetachedFromWindow()
    {
        if (_observer is { IsAlive: true }) _observer.RemoveOnPreDrawListener(this);
        base.OnDetachedFromWindow();
    }

    public bool OnPreDraw()
    {
        if (FindFocus() is { } focused)
        {
            _changingPage = _lost = false;
            Remember(focused);
        }
        else if (_lost && !_changingPage && !_touching) PutBack();
        return true;
    }

    private void Remember(View view)
    {
        _key = UiKit.GetFocusKey(view);
        view.GetLocationInWindow(_at);
        _place ??= new Rect();
        _place.Set(_at[0], _at[1], _at[0] + view.Width, _at[1] + view.Height);
    }

    private void PutBack()
    {
        _lost = false;
        if (ChildCount == 0 || GetChildAt(ChildCount - 1) is not { } page) return;
        if (page is ICursorPage own && own.RestoreCursor(_key)) return;
        if ((UiKit.FindViewByFocusKey(page, _key) ?? Nearest(page)) is { } view) UiKit.FocusAndScrollIntoView(view, null);
    }

    private View? Nearest(View page)
    {
        if (_place == null) return null;
        var views = new List<View>();
        UiKit.CollectFocusCandidates(page, views);
        View? best = null;
        long shortest = long.MaxValue;
        foreach (var view in views)
        {
            view.GetLocationInWindow(_at);
            long dx = _at[0] + view.Width / 2 - _place.CenterX(), dy = _at[1] + view.Height / 2 - _place.CenterY();
            long far = dx * dx + dy * dy;
            if (far >= shortest) continue;
            shortest = far;
            best = view;
        }
        return best;
    }
}
