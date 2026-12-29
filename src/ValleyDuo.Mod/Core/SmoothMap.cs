using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley.WorldMaps;

namespace ValleyDuo;

/// <summary>The world map as one large picture for zooming in. The game's map is only about 300 pixels wide, so enlarged as
/// it is, every pixel turns into a big square. Here edges are followed and rounded off while it is enlarged, and what's
/// left is smoothed by the graphics chip when drawn. Made once, and again when the map's art changes. The slow part runs
/// beside the game, so nothing waits for it.</summary>
public sealed class SmoothMap
{
    /// <summary>The widest or highest picture every device can hold.</summary>
    const int Largest = 4096;

    readonly List<object> madeOf = new(), wanted = new();
    Texture2D picture;
    Task<(Color[] px, int w, int h)> work;

    /// <summary>Being made right now.</summary>
    public bool Working => work != null;
    /// <summary>Changes when a picture is ready to be fetched.</summary>
    public bool Ready => work?.IsCompleted == true || picture != null;

    /// <summary>The picture of this region, or null while it is being made or when it can't be, and the pieces have to be drawn as they are.</summary>
    /// <param name="detail">How many times larger than the game's map it should be: 2 or 4.</param>
    public Texture2D Of(GraphicsDevice gd, MapRegion region, List<MapAreaTexture> parts, int detail)
    {
        wanted.Clear();
        wanted.Add(region.Id); wanted.Add(detail); wanted.Add(Theme.Built);
        foreach (var p in parts) { wanted.Add(p.Texture); wanted.Add(p.SourceRect); wanted.Add(p.MapPixelArea); }
        if (wanted.SequenceEqual(madeOf) && picture?.IsDisposed != true)
        {
            if (work?.IsCompleted != true) return picture;
            var done = work;
            work = null;
            var (made, mw, mh) = done.GetAwaiter().GetResult();
            picture = new Texture2D(gd, mw, mh) { Name = "ValleyDuo map" };
            picture.SetData(made);
            return picture;
        }

        Forget();
        // Remembered even if it fails, so a map that can't be made isn't tried again every frame.
        madeOf.AddRange(wanted);
        var size = region.GetMapPixelBounds().Size;
        if (size.X <= 0 || size.Y <= 0 || parts.Count == 0) return null;

        // Map mods can come with finer art than the game's own; that detail is kept.
        int fine = Math.Clamp(parts.Max(p => (int)MathF.Round(p.SourceRect.Width * 4f / Math.Max(1, p.MapPixelArea.Width))), 1, 4);
        while (fine > 1 && Math.Max(size.X, size.Y) * fine > Largest) fine--;
        int w = size.X * fine, h = size.Y * fine;
        var px = new Color[w * h];
        foreach (var p in parts) Lay(px, w, h, p, fine);
        work = Task.Run(() =>
        {
            for (; fine < detail && Math.Max(w, h) * 2 <= Largest; fine *= 2) { px = Double(px, w, h); w *= 2; h *= 2; }
            return (px, w, h);
        });
        return null;
    }

    public void Forget() { picture?.Dispose(); picture = null; work = null; madeOf.Clear(); }

    /// <summary>Lays one piece of the map over what's there.</summary>
    static void Lay(Color[] onto, int w, int h, MapAreaTexture part, int fine)
    {
        var tex = Theme.Map(part.Texture);
        var from = Rectangle.Intersect(part.SourceRect, tex.Bounds);
        // Pieces are placed at the game's own map size, four screen pixels to one of the map's.
        var a = part.MapPixelArea;
        int left = a.X * fine / 4, top = a.Y * fine / 4, wide = a.Width * fine / 4, high = a.Height * fine / 4;
        if (from.Width <= 0 || from.Height <= 0 || wide <= 0 || high <= 0) return;
        var px = new Color[from.Width * from.Height];
        tex.GetData(0, from, px, 0, px.Length);
        for (int y = Math.Max(0, -top); y < high && top + y < h; y++)
            for (int x = Math.Max(0, -left); x < wide && left + x < w; x++)
            {
                var c = px[y * from.Height / high * from.Width + x * from.Width / wide];
                if (c.A == 0) continue;
                int i = (top + y) * w + left + x;
                onto[i] = c.A == 255 ? c : Over(c, onto[i]);
            }
    }

    static Color Over(Color c, Color under)
    {
        int rest = 255 - c.A;
        return new Color(c.R + under.R * rest / 255, c.G + under.G * rest / 255, c.B + under.B * rest / 255, c.A + under.A * rest / 255);
    }

    /// <summary>Twice the size. Where an edge crosses the corner of a pixel, that corner takes on the colour from across the
    /// edge, so stairs of pixels become slopes. This is Hyllian's xBR method.</summary>
    public static Color[] Double(Color[] px, int w, int h)
    {
        var big = new Color[w * h * 4];
        var near = new Color[25];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                bool plain = true;
                var mid = px[y * w + x];
                for (int j = 0; j < 5; j++)
                {
                    int row = Math.Clamp(y + j - 2, 0, h - 1) * w;
                    for (int i = 0; i < 5; i++)
                    {
                        var c = px[row + Math.Clamp(x + i - 2, 0, w - 1)];
                        near[j * 5 + i] = c;
                        if (i is > 0 and < 4 && j is > 0 and < 4 && c != mid) plain = false;
                    }
                }
                Color a = mid, b = mid, c2 = mid, d = mid;
                if (!plain)
                {
                    Corner(near, 1, 1, ref d, ref b, ref c2);
                    Corner(near, -1, 1, ref c2, ref a, ref d);
                    Corner(near, 1, -1, ref b, ref d, ref a);
                    Corner(near, -1, -1, ref a, ref c2, ref b);
                }
                int o = y * 2 * w * 2 + x * 2;
                big[o] = a; big[o + 1] = b; big[o + w * 2] = c2; big[o + w * 2 + 1] = d;
            }
        return big;
    }

    /// <summary>One corner of a pixel, the one towards (sx, sy): <paramref name="at"/> is that quarter, the others are the
    /// quarters beside it, up or down from it and across from it.</summary>
    static void Corner(Color[] n, int sx, int sy, ref Color at, ref Color upDown, ref Color across)
    {
        Color P(int x, int y) => n[(2 + y * sy) * 5 + 2 + x * sx];
        Color e = P(0, 0), f = P(1, 0), h = P(0, 1), i = P(1, 1);
        if (e == f || e == h) return;
        Color b = P(0, -1), c = P(1, -1), d = P(-1, 0), g = P(-1, 1), f4 = P(2, 0), i4 = P(2, 1), h5 = P(0, 2), i5 = P(1, 2);
        // An edge from f to h beats one from e to i when colours change less along it.
        int along = Far(e, c) + Far(e, g) + Far(i, f4) + Far(i, h5) + 4 * Far(h, f);
        int through = Far(h, d) + Far(h, i5) + Far(f, i4) + Far(f, b) + 4 * Far(e, i);
        if (along >= through) return;
        var other = Far(e, f) <= Far(e, h) ? f : h;
        int low = Far(f, g), steep = Far(h, c);
        bool flat = low * 2 <= steep && e != g && d != g, upright = low >= steep * 2 && e != c && b != c;
        at = Color.Lerp(at, other, flat && upright ? 0.875f : flat || upright ? 0.75f : 0.5f);
        if (flat) across = Color.Lerp(across, other, 0.25f);
        if (upright) upDown = Color.Lerp(upDown, other, 0.25f);
    }

    /// <summary>How different two colours look; lightness counts most.</summary>
    static int Far(Color a, Color b)
    {
        int r = a.R - b.R, g = a.G - b.G, l = a.B - b.B;
        return Math.Abs(r * 299 + g * 587 + l * 114) * 48 / 1000 + Math.Abs(-r * 169 - g * 331 + l * 500) * 7 / 1000 + Math.Abs(r * 500 - g * 419 - l * 81) * 6 / 1000;
    }
}
