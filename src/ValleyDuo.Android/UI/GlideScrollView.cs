using System;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;

namespace ValleyDuo.UI;

/// <summary>
/// A ScrollView that glides to whatever gets the focus. Android's own one jumps to the focused view first and only
/// then scrolls the rest of the way, and it stops animating altogether when two moves come shortly after each other.
/// The glide is a spring without bounce that can get a new target on the way, so holding the D-pad stays one movement.
/// </summary>
public class GlideScrollView : ScrollView, Choreographer.IFrameCallback
{
    private const float Stiffness = 13f; // Higher is faster. This arrives in about 0.4 seconds, however far it is.

    private bool _gliding, _touching, _wentDown;
    private int _target;
    private float _at, _speed; // Pixels, and pixels per second
    private long _lastFrame;
    private int _settleId;
    private View? _first, _second;

    public GlideScrollView(Context ctx) : base(ctx) { }

    /// <summary>The height of a first page that is either shown whole or not at all: letting go halfway glides on to
    /// the nearer end of the movement. 0 for a normal scrolling page.</summary>
    public int FirstPageHeight { get; set; }

    /// <summary>Where the scrolling comes to rest: the target while gliding, otherwise the current position.</summary>
    public int RestingY => _gliding ? _target : ScrollY;

    /// <summary>For a page made of a first page that fills the screen and a second one under it. Both get their height
    /// from this view, because the screen's own height can include bars that aren't part of the page.</summary>
    public void SetPages(View first, View second)
    {
        _first = first;
        _second = second;
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        int height = MeasureSpec.GetSize(heightMeasureSpec);
        if (_first?.LayoutParameters is { } size && _second != null && height > 0 && size.Height != height)
        {
            size.Height = FirstPageHeight = height;
            _second.SetMinimumHeight(height);
            _first.ForceLayout();
            _second.ForceLayout();
            GetChildAt(0)?.ForceLayout();
        }
        base.OnMeasure(widthMeasureSpec, heightMeasureSpec);
    }

    private int MaxScroll => GetChildAt(0) is { } page ? Math.Max(0, page.Height + PaddingTop + PaddingBottom - Height) : 0;

    // ==================== Gliding ====================

    public void GlideTo(int y)
    {
        y = Math.Clamp(y, 0, MaxScroll);
        StopFling();
        if (!UiMotion.Enabled || !IsAttachedToWindow)
        {
            JumpTo(y);
            return;
        }
        _target = y;
        _settleId++;
        if (_gliding || y == ScrollY) return;
        _gliding = true;
        _at = ScrollY;
        _speed = 0f;
        _lastFrame = 0;
        Choreographer.Instance!.PostFrameCallback(this);
    }

    /// <summary>Goes there at once, also when it is already there but on its way to somewhere else.</summary>
    public void JumpTo(int y)
    {
        StopGlide();
        base.ScrollTo(0, y);
    }

    public void DoFrame(long frameTimeNanos)
    {
        if (!_gliding) return;
        // A late frame continues where the last one was, instead of skipping ahead.
        float dt = _lastFrame == 0 ? 1f / 120f : Math.Clamp((frameTimeNanos - _lastFrame) / 1e9f, 0f, 1f / 30f);
        _lastFrame = frameTimeNanos;
        _target = Math.Min(_target, MaxScroll);

        float away = _at - _target, pull = _speed + Stiffness * away, fade = MathF.Exp(-Stiffness * dt);
        _at = _target + (away + pull * dt) * fade;
        _speed = (_speed - pull * Stiffness * dt) * fade;

        bool there = Math.Abs(_at - _target) < 0.5f && Math.Abs(_speed) < 30f;
        if (there)
        {
            _gliding = false;
            base.ScrollTo(0, _target);
            return;
        }
        base.ScrollTo(0, (int)MathF.Round(_at));
        Choreographer.Instance!.PostFrameCallback(this);
    }

    private void StopGlide()
    {
        if (!_gliding) return;
        _gliding = false;
        Choreographer.Instance!.RemoveFrameCallback(this);
    }

    /// <summary>Android has no call for this. The second scroll within a quarter second cancels the running one.</summary>
    private void StopFling()
    {
        SmoothScrollBy(0, 0);
        SmoothScrollBy(0, 0);
    }

    // Android calls this with the current position after every layout, which must not end the glide.
    public override void ScrollTo(int x, int y)
    {
        if (y != ScrollY) StopGlide();
        base.ScrollTo(x, y);
    }

    protected override void OnDetachedFromWindow()
    {
        StopGlide();
        _settleId++;
        base.OnDetachedFromWindow();
    }

    // ==================== Following the focus ====================

    // 0 switches off the jump. RequestChildFocus and RequestChildRectangleOnScreen glide instead.
    protected override int ComputeScrollDeltaToGetChildRectOnScreen(Rect? rect) => 0;

    public override void RequestChildFocus(View? child, View? focused)
    {
        base.RequestChildFocus(child, focused);
        if (focused is not { Height: > 0 }) return;
        if (UiMotion.PageStop(focused, this) is { } stop) GlideTo(stop);
        else Reveal(focused);
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        // The keyboard came up: keep the text box being typed in above it.
        if (h < oldh && FindFocus() is { } focused && !ReferenceEquals(focused, this)) Post(() => Reveal(focused));
    }

    private void Reveal(View view)
    {
        try
        {
            var area = new Rect(0, 0, view.Width, view.Height);
            OffsetDescendantRectToMyCoords(view, area);
            Reveal(area);
        }
        catch (Java.Lang.IllegalArgumentException) { } // It has left the page in the meantime.
    }

    public override bool RequestChildRectangleOnScreen(View? child, Rect? rectangle, bool immediate)
    {
        if (child == null || rectangle == null) return false;
        var area = new Rect(rectangle);
        area.Offset(child.Left - child.ScrollX, child.Top - child.ScrollY);
        return Reveal(area);
    }

    /// <summary>Glides just far enough to show an area of the page.</summary>
    private bool Reveal(Rect area)
    {
        int top = RestingY, bottom = top + Height, room = Height;
        int by = 0;
        if (area.Bottom > bottom && area.Top > top) by = area.Height() > room ? area.Top - top : area.Bottom - bottom;
        else if (area.Top < top && area.Bottom < bottom) by = area.Height() > room ? area.Bottom - bottom : area.Top - top;
        if (by == 0) return false;
        GlideTo(top + by);
        return true;
    }

    // ==================== Touch ====================

    public override bool DispatchTouchEvent(MotionEvent? e)
    {
        switch (e?.ActionMasked)
        {
            case MotionEventActions.Down:
                _touching = true;
                StopGlide();
                break;
            case MotionEventActions.Up:
            case MotionEventActions.Cancel:
                _touching = false;
                SettleSoon();
                break;
        }
        return base.DispatchTouchEvent(e);
    }

    public override void Fling(int velocityY)
    {
        if (!BetweenPages || !UiMotion.Enabled)
        {
            base.Fling(velocityY);
            return;
        }
        GlideTo(velocityY > 0 ? FirstPageHeight : 0);
        if (!_gliding) return;
        // Carries on at the finger's speed, but not so fast that it would shoot past the page and come back.
        float most = Stiffness * Math.Abs(_target - _at);
        _speed = Math.Clamp(velocityY, -most, most);
    }

    protected override void OnScrollChanged(int l, int t, int oldl, int oldt)
    {
        base.OnScrollChanged(l, t, oldl, oldt);
        if (t != oldt) _wentDown = t > oldt;
        if (!_gliding && !_touching) SettleSoon();
    }

    private bool BetweenPages => FirstPageHeight > 0 && ScrollY > 0 && ScrollY < FirstPageHeight;

    private void SettleSoon()
    {
        if (!BetweenPages) return;
        int id = ++_settleId;
        PostDelayed(() =>
        {
            if (id != _settleId || _gliding || _touching || !BetweenPages) return;
            // A small nudge goes back; anything more goes on.
            float moved = ScrollY / (float)FirstPageHeight;
            GlideTo((_wentDown ? moved > 0.12f : moved > 0.88f) ? FirstPageHeight : 0);
        }, 70);
    }
}
