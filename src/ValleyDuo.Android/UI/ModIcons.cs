using System;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Path = Android.Graphics.Path;

namespace ValleyDuo.UI;

public enum ModIconKind { Download, Link, Warning, Sort, Heart, Account }

/// <summary>Small line icons used only by the mods page.</summary>
public sealed class ModIcon : Drawable
{
    private readonly ModIconKind _kind;
    private readonly int _size;
    private readonly Paint _line;

    public ModIcon(Context ctx, ModIconKind kind, Color color, float sizeDp = 13f)
    {
        _kind = kind;
        _size = UiKit.Dp(ctx, sizeDp);
        _line = new Paint(PaintFlags.AntiAlias)
        {
            Color = color,
            StrokeWidth = Math.Max(2f, _size * 0.115f),
            StrokeCap = Paint.Cap.Round,
            StrokeJoin = Paint.Join.Round
        };
        _line.SetStyle(Paint.Style.Stroke);
        SetBounds(0, 0, _size, _size);
    }

    public override int IntrinsicWidth => _size;
    public override int IntrinsicHeight => _size;
    public override int Opacity => (int)Format.Translucent;
    public override void SetAlpha(int alpha) => _line.Alpha = alpha;
    public override void SetColorFilter(ColorFilter? colorFilter) => _line.SetColorFilter(colorFilter);

    public override void Draw(Canvas canvas)
    {
        var b = Bounds;
        float s = Math.Min(b.Width(), b.Height());
        canvas.Save();
        canvas.Translate(b.Left + (b.Width() - s) / 2f, b.Top + (b.Height() - s) / 2f);
        void Line(float x1, float y1, float x2, float y2) => canvas.DrawLine(x1 * s, y1 * s, x2 * s, y2 * s, _line);
        using var path = new Path();
        switch (_kind)
        {
            case ModIconKind.Download:
                Line(0.5f, 0.1f, 0.5f, 0.64f);
                Line(0.26f, 0.42f, 0.5f, 0.66f);
                Line(0.74f, 0.42f, 0.5f, 0.66f);
                Line(0.14f, 0.9f, 0.86f, 0.9f);
                break;
            case ModIconKind.Link:
                canvas.Rotate(-45, s / 2, s / 2);
                canvas.DrawRoundRect(0.02f * s, 0.33f * s, 0.56f * s, 0.67f * s, 0.17f * s, 0.17f * s, _line);
                canvas.DrawRoundRect(0.44f * s, 0.33f * s, 0.98f * s, 0.67f * s, 0.17f * s, 0.17f * s, _line);
                break;
            case ModIconKind.Warning:
                path.MoveTo(0.5f * s, 0.1f * s);
                path.LineTo(0.94f * s, 0.88f * s);
                path.LineTo(0.06f * s, 0.88f * s);
                path.Close();
                canvas.DrawPath(path, _line);
                Line(0.5f, 0.4f, 0.5f, 0.6f);
                Line(0.5f, 0.74f, 0.5f, 0.745f);
                break;
            case ModIconKind.Sort:
                Line(0.1f, 0.22f, 0.9f, 0.22f);
                Line(0.24f, 0.5f, 0.76f, 0.5f);
                Line(0.38f, 0.78f, 0.62f, 0.78f);
                break;
            case ModIconKind.Heart:
                path.MoveTo(0.5f * s, 0.88f * s);
                path.CubicTo(-0.25f * s, 0.38f * s, 0.24f * s, -0.12f * s, 0.5f * s, 0.27f * s);
                path.CubicTo(0.76f * s, -0.12f * s, 1.25f * s, 0.38f * s, 0.5f * s, 0.88f * s);
                canvas.DrawPath(path, _line);
                break;
            case ModIconKind.Account:
                canvas.DrawCircle(0.5f * s, 0.32f * s, 0.2f * s, _line);
                canvas.DrawArc(0.14f * s, 0.6f * s, 0.86f * s, 1.3f * s, 180, 180, false, _line);
                break;
        }
        canvas.Restore();
    }
}
