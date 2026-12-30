using System;
using System.Collections.Generic;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using AndroidX.Core.Graphics;
using Path = Android.Graphics.Path;

namespace ValleyDuo.UI;

public enum UiIconKind
{
    Play,
    Mods,
    DualScreen,
    Saves,
    Log,
    Settings,
    Account,
    Sprout,
    Artwork,
    Back,
    Plus,
    Search,
    Check,
    Refresh,
    Close,
    Gamepad,
    Star,
    Folder,
    Download,
    Warning,
    Cloud,
    Trash,
    Power,
    Brush,
    Link,
    Sort,
    Heart
}

/// <summary>
/// The launcher's icons: one set of smooth line drawings in one colour, on a 24 by 24 grid with 2 units clear all round.
/// Each drawing is SVG path data. Lines are 1.75 wide with round ends; Play, Star and Heart are solid.
/// </summary>
public static class UiIcons
{
    public static Drawable Create(Context ctx, UiIconKind kind, Color color, float sizeDp = 20)
        => Create(ctx, kind, ColorStateList.ValueOf(color)!, sizeDp);

    /// <summary>An icon that changes colour with the button it is on.</summary>
    public static Drawable Create(Context ctx, UiIconKind kind, ColorStateList colors, float sizeDp = 20)
        => new LineIcon(Shape(kind), IsSolid(kind), colors, UiKit.Dp(ctx, sizeDp));

    private const float Grid = 24f;
    private const float LineWidth = 1.75f;

    // Shared by every icon of a kind, so a path is never changed once it is in here.
    private static readonly Dictionary<UiIconKind, Path> Shapes = new();

    private static Path Shape(UiIconKind kind)
    {
        if (Shapes.TryGetValue(kind, out var known)) return known;
        return Shapes[kind] = PathParser.CreatePathFromPathData(Drawing(kind)) ?? new Path();
    }

    private static bool IsSolid(UiIconKind kind) => kind is UiIconKind.Play or UiIconKind.Star or UiIconKind.Heart;

    private sealed class LineIcon : Drawable
    {
        private readonly Path _path;
        private readonly ColorStateList _colors;
        private Color _color;
        private readonly int _size;
        private readonly Paint _paint = new() { AntiAlias = true };
        private int _alpha = 255;
        private readonly bool _solid;
        private Bitmap? _shape;

        public LineIcon(Path path, bool solid, ColorStateList colors, int size)
        {
            _path = path;
            _colors = colors;
            _color = new Color(colors.DefaultColor);
            _size = size;
            _solid = solid;
            SetBounds(0, 0, size, size);
        }

        public override bool IsStateful => _colors.IsStateful;

        protected override bool OnStateChange(int[] state)
        {
            var color = new Color(_colors.GetColorForState(state, new Color(_colors.DefaultColor)));
            if (color == _color) return false;
            _color = color;
            InvalidateSelf();
            return true;
        }

        public override int IntrinsicWidth => _size;
        public override int IntrinsicHeight => _size;
        public override int Opacity => (int)Format.Translucent;

        public override void SetAlpha(int alpha)
        {
            _alpha = alpha;
            InvalidateSelf();
        }

        public override void SetColorFilter(ColorFilter? colorFilter)
        {
            _paint.SetColorFilter(colorFilter);
            InvalidateSelf();
        }

        public override void Draw(Canvas canvas)
        {
            var b = Bounds;
            int size = Math.Min(b.Width(), b.Height());
            if (size <= 0) return;
            if (_shape == null || _shape.Width != size) _shape = Render(size);
            _paint.Color = Color.Argb(_color.A * _alpha / 255, _color.R, _color.G, _color.B);
            canvas.DrawBitmap(_shape, b.Left + (b.Width() - size) / 2, b.Top + (b.Height() - size) / 2, _paint);
        }

        /// <summary>The shape without a colour, at its real size. Some GPUs draw the edges of larger lines jagged, so
        /// this is drawn once in memory, where they are always smooth.</summary>
        private Bitmap Render(int size)
        {
            var bitmap = Bitmap.CreateBitmap(size, size, Bitmap.Config.Alpha8!)!;
            using var canvas = new Canvas(bitmap);
            using var pen = new Paint { AntiAlias = true };
            // Solid icons keep the line too: its round joins soften their corners.
            pen.SetStyle(_solid ? Paint.Style.FillAndStroke : Paint.Style.Stroke);
            pen.StrokeWidth = LineWidth;
            pen.StrokeCap = Paint.Cap.Round;
            pen.StrokeJoin = Paint.Join.Round;
            canvas.Scale(size / (float)Grid, size / (float)Grid);
            canvas.DrawPath(_path, pen);
            return bitmap;
        }
    }

    private static string Drawing(UiIconKind kind) => kind switch
    {
        UiIconKind.Play => "M7 6.6C7 5 8.6 4.3 10 5.1L18.3 10.4C19.6 11.2 19.6 12.8 18.3 13.6L10 18.9C8.6 19.7 7 19 7 17.4Z",
        UiIconKind.Mods => "M3 11V9a4 4 0 0 1 4 -4h10a4 4 0 0 1 4 4v2 M3 11h18v6.5a2 2 0 0 1 -2 2H5a2 2 0 0 1 -2 -2Z M10 11v2a2 2 0 0 0 4 0v-2",
        UiIconKind.DualScreen => "M6.25 3h11.5a2.25 2.25 0 0 1 2.25 2.25v4.5a2.25 2.25 0 0 1 -2.25 2.25h-11.5a2.25 2.25 0 0 1 -2.25 -2.25v-4.5a2.25 2.25 0 0 1 2.25 -2.25Z M6.25 12h11.5a2.25 2.25 0 0 1 2.25 2.25v4.5a2.25 2.25 0 0 1 -2.25 2.25h-11.5a2.25 2.25 0 0 1 -2.25 -2.25v-4.5a2.25 2.25 0 0 1 2.25 -2.25Z M7.5 16.5h.01 M16.5 16.5h.01",
        UiIconKind.Saves => "M5 3h10.2a2 2 0 0 1 1.4 .6l3.8 3.8a2 2 0 0 1 .6 1.4V19a2 2 0 0 1 -2 2H5a2 2 0 0 1 -2 -2V5a2 2 0 0 1 2 -2Z M8 3v3.5a1 1 0 0 0 1 1h4.5a1 1 0 0 0 1 -1V3 M8 13h8 M8 17h5",
        UiIconKind.Log => "M7.5 3h9a2.5 2.5 0 0 1 2.5 2.5v13a2.5 2.5 0 0 1 -2.5 2.5h-9a2.5 2.5 0 0 1 -2.5 -2.5v-13a2.5 2.5 0 0 1 2.5 -2.5Z M9 8h6 M9 12h6 M9 16h3",
        UiIconKind.Settings => "M9.71 5.70L10.28 3.17A9 9 0 0 1 13.72 3.17L14.29 5.70A6.7 6.7 0 0 1 16.31 6.87L18.79 6.10A9 9 0 0 1 20.51 9.07L18.60 10.84A6.7 6.7 0 0 1 18.60 13.16L20.51 14.93A9 9 0 0 1 18.79 17.90L16.31 17.13A6.7 6.7 0 0 1 14.29 18.30L13.72 20.83A9 9 0 0 1 10.28 20.83L9.71 18.30A6.7 6.7 0 0 1 7.69 17.13L5.21 17.90A9 9 0 0 1 3.49 14.93L5.40 13.16A6.7 6.7 0 0 1 5.40 10.84L3.49 9.07A9 9 0 0 1 5.21 6.10L7.69 6.87A6.7 6.7 0 0 1 9.71 5.70Z M9 12a3 3 0 1 0 6 0a3 3 0 1 0 -6 0Z",
        UiIconKind.Account => "M8 7.5a4 4 0 1 0 8 0a4 4 0 1 0 -8 0Z M4 20.5c0 -4 3.5 -6 8 -6s8 2 8 6",
        UiIconKind.Sprout => "M12 20.5V10 M12 13.5C12 9.5 9 7 3.5 7C3.5 11.5 6.5 13.5 12 13.5Z M12 10C12 6 15 3.5 20.5 3.5C20.5 8 17.5 10 12 10Z M7 20.5h10",
        UiIconKind.Artwork => "M5.5 4.5h13a2.5 2.5 0 0 1 2.5 2.5v10a2.5 2.5 0 0 1 -2.5 2.5h-13a2.5 2.5 0 0 1 -2.5 -2.5v-10a2.5 2.5 0 0 1 2.5 -2.5Z M7 9.8a1.6 1.6 0 1 0 3.2 0a1.6 1.6 0 1 0 -3.2 0Z M3.5 17.9l4.3 -3.4a1.5 1.5 0 0 1 2 .1l1.8 1.7l3.5 -3.5a1.5 1.5 0 0 1 2.1 0L21 16",
        UiIconKind.Back => "M20 12H4 M10.5 5.5L4 12l6.5 6.5",
        UiIconKind.Plus => "M12 4v16 M4 12h16",
        UiIconKind.Search => "M3.75 10.5a6.75 6.75 0 1 0 13.5 0a6.75 6.75 0 1 0 -13.5 0Z M15.4 15.4l5.1 5.1",
        UiIconKind.Check => "M4 12.5l5.5 5.5L20 6.5",
        UiIconKind.Refresh => "M19.6 14.5a8 8 0 1 1 -1.9 -8.1L20 8.7 M20 3.7v5h-5",
        UiIconKind.Close => "M5.5 5.5l13 13 M18.5 5.5l-13 13",
        UiIconKind.Gamepad => "M8 6.5h8c2.6 0 4 1.6 4.5 4.2l.7 4.3c.3 2 -.8 3.5 -2.5 3.5c-1.3 0 -2.1 -.7 -2.9 -1.8l-1 -1.4c-.3 -.5 -.7 -.7 -1.3 -.7h-3c-.6 0 -1 .2 -1.3 .7l-1 1.4c-.8 1.1 -1.6 1.8 -2.9 1.8c-1.7 0 -2.8 -1.5 -2.5 -3.5l.7 -4.3C4 8.1 5.4 6.5 8 6.5Z M8.5 9v3.5 M6.75 10.75h3.5 M14.6 11.8h.01 M16.9 9.7h.01",
        UiIconKind.Star => "M12.00 3.90L14.65 9.06L20.37 9.98L16.28 14.09L17.17 19.82L12.00 17.20L6.83 19.82L7.72 14.09L3.63 9.98L9.35 9.06Z",
        UiIconKind.Folder => "M3 7a2 2 0 0 1 2 -2h4.2a2 2 0 0 1 1.4 .6l1.9 1.9H19a2 2 0 0 1 2 2v8a2 2 0 0 1 -2 2H5a2 2 0 0 1 -2 -2Z",
        UiIconKind.Download => "M12 3.5v12 M7 10.5l5 5l5 -5 M4 20.5h16",
        UiIconKind.Warning => "M10.3 4.5a2 2 0 0 1 3.4 0l7.1 12.5a2 2 0 0 1 -1.7 3H4.9a2 2 0 0 1 -1.7 -3Z M12 9.5v4 M12 16.7h.01",
        UiIconKind.Cloud => "M7 18.5a4.25 4.25 0 0 1 -.5 -8.5a5.8 5.8 0 0 1 11.2 -.6a4.6 4.6 0 0 1 -.7 9.1Z",
        UiIconKind.Trash => "M4 6.5h16 M9 6.5V5a1.5 1.5 0 0 1 1.5 -1.5h3a1.5 1.5 0 0 1 1.5 1.5v1.5 M6 6.5l.8 12.1a2 2 0 0 0 2 1.9h6.4a2 2 0 0 0 2 -1.9L18 6.5 M10 11v5 M14 11v5",
        UiIconKind.Power => "M12 3v8.5 M6.8 6.9a8 8 0 1 0 10.4 0",
        UiIconKind.Brush => "M9.4 12.9l7.8 -8.8a2 2 0 0 1 2.8 2.8L11.8 15.1 M8.3 13c2 0 3.7 1.6 3.7 3.7c0 2.6 -2.1 3.8 -4.6 3.8H3.2c1.3 -.9 1.5 -2 1.5 -3.7c0 -2.1 1.5 -3.8 3.6 -3.8Z",
        UiIconKind.Link => "M9.5 7.5h-2a4.5 4.5 0 0 0 0 9h2 M14.5 7.5h2a4.5 4.5 0 0 1 0 9h-2 M8.5 12h7",
        UiIconKind.Sort => "M4 7h16 M7 12h10 M10 17h4",
        UiIconKind.Heart => "M12 19.5C7 16 3.9 12.8 3.9 9.2C3.9 6.6 5.8 4.9 8 4.9C9.7 4.9 11.1 5.8 12 7.3C12.9 5.8 14.3 4.9 16 4.9C18.2 4.9 20.1 6.6 20.1 9.2C20.1 12.8 17 16 12 19.5Z",
        _ => ""
    };
}
