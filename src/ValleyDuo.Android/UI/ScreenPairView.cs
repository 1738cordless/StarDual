using System;
using System.Collections.Generic;
using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.Animations;
using ValleyDuo.Services;

namespace ValleyDuo.UI;

/// <summary>The parts of the game's screen that can move to the second one.</summary>
public enum HudPart { Toolbar, Clock, Bars, Buffs, ModToolbars }

/// <summary>
/// A small picture of the handheld's two screens, one above the other, with the person's artwork on them. The second
/// one is dark glass while it isn't in use. It can also show where the parts of the game's screen are: glass shapes
/// that go to the other screen when their setting changes. Give it a height; the width follows from that.
/// </summary>
public sealed class ScreenPairView : View
{
    private const float Aspect = 16f / 9f;
    private const int MoveMs = 220;

    /// <summary>One glass shape: which part it belongs to, and its place on each screen, from 0 to 1.</summary>
    private readonly record struct Piece(HudPart Part, RectF Main, RectF Second);

    private static readonly int PartCount = Enum.GetValues<HudPart>().Length;
    private static readonly Piece[] Pieces = Arrange();
    private static readonly IInterpolator Settle = new PathInterpolator(0.2f, 0.9f, 0.25f, 1f);

    private readonly Func<bool> _inUse;
    private readonly Func<HudPart, bool>? _onSecond;
    private readonly Bitmap? _mainPicture, _secondPicture;
    private readonly Paint _mainArt, _secondArt;
    private readonly Paint _glass = new(PaintFlags.AntiAlias), _shapes = new(PaintFlags.AntiAlias);
    private readonly Color _dark;
    private readonly RectF _main = new(), _second = new();

    /// <summary>How far each part is on its way to the second screen, and last how brightly that screen is lit.</summary>
    private readonly float[] _now = new float[PartCount + 1];
    private ValueAnimator? _move;

    /// <param name="inUse">Whether the second screen is lit.</param>
    /// <param name="onSecond">Whether a part is on the second screen. Null leaves the parts out.</param>
    public ScreenPairView(Context ctx, ValleyTheme theme, Func<bool> inUse, Func<HudPart, bool>? onSecond = null) : base(ctx)
    {
        _inUse = inUse;
        _onSecond = onSecond;
        // Darker under the shapes, so they stand out on a bright picture too.
        _mainPicture = (HomeArt.Picture(ctx) as BitmapDrawable)?.Bitmap;
        _secondPicture = (HomeArt.Soft(ctx) as BitmapDrawable)?.Bitmap;
        _mainArt = ArtPaint(_mainPicture, onSecond == null ? 0f : 0.38f);
        _secondArt = ArtPaint(_secondPicture, onSecond == null ? 0.3f : 0.45f);
        // On a light theme this is dark ink; on a dark one clear glass, as black would vanish into the page.
        _dark = UiKit.Glass(theme, theme.IsDark ? 0.09f : 0.72f);
        Focusable = false;
        ImportantForAccessibility = ImportantForAccessibility.Yes;
        for (int i = 0; i < _now.Length; i++) _now[i] = Target(i);
        Describe();
    }

    /// <summary>Call this after a setting changed.</summary>
    public void Update()
    {
        Describe();
        _move?.Cancel();
        var to = new float[_now.Length];
        for (int i = 0; i < to.Length; i++) to[i] = Target(i);
        if (!UiMotion.Enabled || !IsAttachedToWindow)
        {
            to.CopyTo(_now, 0);
            Invalidate();
            return;
        }
        var from = (float[])_now.Clone();
        _move = ValueAnimator.OfFloat(0f, 1f)!;
        _move.SetDuration(MoveMs);
        _move.SetInterpolator(Settle);
        _move.Update += (_, e) =>
        {
            float t = (float)e.Animation.AnimatedValue!;
            for (int i = 0; i < to.Length; i++) _now[i] = Mix(from[i], to[i], t);
            Invalidate();
        };
        _move.Start();
    }

    private float Target(int index)
        => (index == PartCount ? _inUse() : _onSecond?.Invoke((HudPart)index) == true) ? 1f : 0f;

    private void Describe()
    {
        string text = _inUse() ? "The two screens. Both are in use." : "The two screens. The second one is dark.";
        if (_onSecond != null)
        {
            var names = new[] { "toolbar", "clock and gold", "energy and health", "buffs", "mod toolbars" };
            string List(bool second)
            {
                var found = string.Join(", ", Array.FindAll(names, n => _onSecond((HudPart)Array.IndexOf(names, n)) == second));
                return found.Length == 0 ? "nothing" : found;
            }
            text += $" On the main screen: {List(false)}. On the second screen: {List(true)}.";
        }
        ContentDescription = text;
    }

    protected override void OnDetachedFromWindow()
    {
        base.OnDetachedFromWindow();
        _move?.End();
    }

    // ==================== Drawing ====================

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        int height = MeasureSpec.GetSize(heightMeasureSpec);
        SetMeasuredDimension((int)MathF.Ceiling(ScreenHeight(height) * Aspect), height);
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        float screen = ScreenHeight(h);
        _main.Set(0, 0, w, screen);
        _second.Set(0, h - screen, w, h);
        Fit(_mainArt, _mainPicture, _main);
        Fit(_secondArt, _secondPicture, _second);
    }

    private float ScreenHeight(int height) => (height - UiKit.Dp(Context!, 5)) / 2f;

    protected override void OnDraw(Canvas canvas)
    {
        float corner = UiKit.Dp(Context!, 7), lit = _now[PartCount];
        canvas.DrawRoundRect(_main, corner, corner, _mainArt);
        if (lit < 1f)
        {
            _glass.Color = _dark;
            canvas.DrawRoundRect(_second, corner, corner, _glass);
        }
        if (lit > 0f)
        {
            _secondArt.Alpha = (int)(255 * lit);
            canvas.DrawRoundRect(_second, corner, corner, _secondArt);
        }
        if (_onSecond == null) return;

        float round = UiKit.Dp(Context!, 1.5f);
        foreach (var (part, main, second) in Pieces)
        {
            float t = _now[(int)part];
            _shapes.Color = Color.Argb(part == HudPart.ModToolbars ? 85 : 150, 255, 255, 255);
            canvas.DrawRoundRect(
                Mix(X(_main, main.Left), X(_second, second.Left), t), Mix(Y(_main, main.Top), Y(_second, second.Top), t),
                Mix(X(_main, main.Right), X(_second, second.Right), t), Mix(Y(_main, main.Bottom), Y(_second, second.Bottom), t),
                round, round, _shapes);
        }
    }

    private static float Mix(float from, float to, float t) => from + (to - from) * t;
    private static float X(RectF screen, float x) => screen.Left + screen.Width() * x;
    private static float Y(RectF screen, float y) => screen.Top + screen.Height() * y;

    /// <summary>Paints with the picture itself, because clipping to round corners would leave them jagged.</summary>
    private static Paint ArtPaint(Bitmap? picture, float dim)
    {
        var paint = new Paint(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
        if (dim > 0f) paint.SetColorFilter(new PorterDuffColorFilter(Color.Argb((int)(255 * dim), 0, 0, 0), PorterDuff.Mode.SrcAtop!));
        // Large artwork would shimmer at this size without smaller copies to draw from.
        if (picture != null) picture.HasMipMap = true;
        return paint;
    }

    /// <summary>Fills the screen with the middle of the picture.</summary>
    private static void Fit(Paint paint, Bitmap? picture, RectF screen)
    {
        if (picture == null || screen.IsEmpty) return;
        float scale = Math.Max(screen.Width() / picture.Width, screen.Height() / picture.Height);
        var place = new Matrix();
        place.SetScale(scale, scale);
        place.PostTranslate(screen.CenterX() - picture.Width * scale / 2f, screen.CenterY() - picture.Height * scale / 2f);
        var shader = new BitmapShader(picture, Shader.TileMode.Clamp!, Shader.TileMode.Clamp!);
        shader.SetLocalMatrix(place);
        paint.SetShader(shader);
    }

    // ==================== Where things are ====================

    /// <summary>The main screen as in Stardew Valley, the second one in rows.</summary>
    private static Piece[] Arrange()
    {
        var pieces = new List<Piece>();
        void Add(HudPart part, (float X, float Y, float W, float H) main, (float X, float Y, float W, float H) second)
            => pieces.Add(new(part, Box(main), Box(second)));

        const int slots = 12;
        const float left = 0.06f, step = 0.88f / slots;
        for (int i = 0; i < slots; i++)
        {
            float x = 0.23f + i * 0.045f, below = left + i * step + 0.005f;
            Add(HudPart.ModToolbars, (x + 0.003f, 0.76f, 0.039f, 0.07f), (below, 0.58f, step - 0.01f, 0.112f));
            Add(HudPart.Toolbar, (x + 0.003f, 0.86f, 0.039f, 0.07f), (below, 0.75f, step - 0.01f, 0.112f));
        }

        Add(HudPart.Clock, (0.80f, 0.07f, 0.155f, 0.20f), (left + 0.005f, 0.12f, 0.155f, 0.20f));
        Add(HudPart.Clock, (0.80f, 0.30f, 0.155f, 0.08f), (left + 0.005f, 0.35f, 0.155f, 0.08f));

        for (int i = 0; i < 3; i++)
            Add(HudPart.Buffs, (0.63f + i * 0.055f, 0.07f, 0.043f, 0.076f), (0.28f + i * 0.055f, 0.12f, 0.043f, 0.076f));

        // Standing bars on the main screen, lying ones on the second. Health is left of energy.
        Add(HudPart.Bars, (0.885f, 0.62f, 0.025f, 0.31f), (0.64f, 0.12f, 0.295f, 0.05f));
        Add(HudPart.Bars, (0.930f, 0.55f, 0.025f, 0.38f), (0.64f, 0.22f, 0.295f, 0.05f));
        return pieces.ToArray();
    }

    private static RectF Box((float X, float Y, float W, float H) at) => new(at.X, at.Y, at.X + at.W, at.Y + at.H);
}
