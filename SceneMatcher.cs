using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

internal sealed class SceneMatch
{
    public double OffsetX, OffsetY, Confidence, Curvature;
    public double Coverage;
    public int Inliers;
    public bool Reliable;
}

// Match individual textured regions so moving characters and fixed HUD elements
// cannot determine the result by themselves. All displacements are frame pixels.
internal sealed class SceneMatcher : IDisposable
{
    private const int SmallRadius = 4, FineRadius = 7;
    private readonly int width, height, scale, smallWidth, smallHeight;
    private readonly bool centralView;
    private readonly byte[] color, gray, small;
    private readonly List<Feature> features = new List<Feature>();
    private readonly List<Feature> moving = new List<Feature>();
    private readonly List<Hit> hits = new List<Hit>();
    private readonly double[] scores;

    private sealed class Patch
    {
        private readonly int radius;
        private readonly byte[] pixels;
        private readonly double mean, energy;

        public Patch(byte[] image, int stride, int x, int y, int radius)
        {
            this.radius = radius;
            int length = 2 * radius + 1;
            pixels = new byte[length * length];
            int sum = 0, square = 0, index = 0;
            for (int row = y - radius; row <= y + radius; row++)
            {
                int start = row * stride + x - radius;
                for (int j = 0; j < length; j++)
                {
                    byte v = image[start + j];
                    pixels[index++] = v;
                    sum += v;
                    square += v * v;
                }
            }
            mean = (double)sum / pixels.Length;
            energy = square - mean * sum;
        }

        // Zero-mean normalized correlation tolerates exposure changes.
        public double Score(byte[] image, int stride, int x, int y)
        {
            int sum = 0, square = 0, product = 0, index = 0;
            for (int row = y - radius; row <= y + radius; row++)
            {
                int start = row * stride + x - radius;
                for (int j = 0; j <= 2 * radius; j++)
                {
                    int v = image[start + j];
                    sum += v;
                    square += v * v;
                    product += v * pixels[index++];
                }
            }
            double variance = square - (double)sum * sum / pixels.Length;
            if (variance < pixels.Length * 4 || energy < pixels.Length * 4) return 0;
            return (product - mean * sum) / Math.Sqrt(variance * energy);
        }
    }

    private sealed class Feature
    {
        public int X, Y, SmallX, SmallY;
        public Patch Coarse, Fine;
    }

    private struct Hit
    {
        public double X, Y, Dx, Dy, Score, Projection;
        public Feature Source;
    }

    public SceneMatcher(Bitmap reference) : this(reference, false) { }

    internal bool HasDetail { get { return features.Count >= 7; } }

    internal SceneMatcher(Bitmap reference, bool allowSparse, bool zoomed = false)
    {
        if (reference == null) throw new ArgumentNullException("reference");
        width = reference.Width;
        height = reference.Height;
        if (width < 160 || height < 64)
            throw new InvalidOperationException("画面太小，请放大游戏窗口后重新测量。");
        scale = width >= 480 && height >= 128 ? 4 : 2;
        smallWidth = width / scale;
        smallHeight = height / scale;
        color = new byte[(width * 4 + 4) * height];
        gray = new byte[width * height];
        small = new byte[smallWidth * smallHeight];
        scores = new double[small.Length];
        ReadFrame(reference);
        centralView = zoomed && FlatSides();
        for (int row = 0; row < 4; row++)
            for (int column = 0; column < 6; column++)
                AddFeature(column, row);
        if (!allowSparse && !HasDetail)
            throw new InvalidOperationException("起点缺少清晰、独特的细节。请对准有明显纹理的静止建筑或地形。");
    }

    // When both sides are masked in a narrow field of view, cover the visible
    // centre with the same number of cells instead of voting on the border.
    private bool FlatSides()
    {
        int samples = 0, edges = 0;
        for (int y = 1; y < smallHeight - 1; ++y)
            for (int x = 1; x < smallWidth - 1; ++x)
            {
                if (x >= smallWidth / 4 && x < 3 * smallWidth / 4) continue;
                int i = y * smallWidth + x;
                int gradient = Math.Abs(small[i + 1] - small[i - 1]) +
                               Math.Abs(small[i + smallWidth] - small[i - smallWidth]);
                if (gradient >= 12) edges++;
                samples++;
            }
        return edges * 20 < samples;
    }

    private void ReadFrame(Bitmap frame)
    {
        if (frame.Width != width || frame.Height != height)
            throw new InvalidOperationException("测量期间画面大小已改变，请重新测量。");
        PixelFormat format = frame.PixelFormat == PixelFormat.Format24bppRgb
            ? PixelFormat.Format24bppRgb : PixelFormat.Format32bppArgb;
        int channels = format == PixelFormat.Format24bppRgb ? 3 : 4;
        BitmapData data = frame.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, format);
        int stride = Math.Abs(data.Stride);
        try
        {
            if (data.Stride > 0) Marshal.Copy(data.Scan0, color, 0, stride * height);
            else
                for (int y = 0; y < height; ++y)
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), color, y * stride, stride);
        }
        finally { frame.UnlockBits(data); }
        int index = 0;
        for (int y = 0; y < height; y++)
        {
            int p = y * stride;
            for (int x = 0; x < width; x++, p += channels)
                gray[index++] = (byte)((29 * color[p] + 150 * color[p + 1] + 77 * color[p + 2]) >> 8);
        }
        index = 0;
        for (int y = 0; y < smallHeight; y++)
            for (int x = 0; x < smallWidth; x++)
            {
                int value = 0, start = (y * width + x) * scale;
                for (int row = 0; row < scale; row++, start += width)
                    for (int j = 0; j < scale; j++) value += gray[start + j];
                small[index++] = (byte)(value / (scale * scale));
            }
    }

    private void AddFeature(int column, int row)
    {
        const int margin = SmallRadius + 1;
        int left = centralView ? Math.Max(margin, (smallWidth - Math.Max(smallHeight, smallWidth * 3 / 10)) / 2) : margin;
        int x0 = left + column * (smallWidth - 2 * left) / 6;
        int x1 = left + (column + 1) * (smallWidth - 2 * left) / 6;
        int y0 = margin + row * (smallHeight - 2 * margin) / 4;
        int y1 = margin + (row + 1) * (smallHeight - 2 * margin) / 4;
        int bestX = 0, bestY = 0;
        double best = 0;
        for (int y = y0; y < y1; ++y)
            for (int x = x0; x < x1; ++x)
            {
                // Keep the whole patch off the screen-centred reticle.
                int maskRadius = (centralView ? Math.Max(10, width / 52) : Math.Max(22, width / 23)) + SmallRadius * scale;
                if (Math.Abs(x * scale - width / 2) <= maskRadius &&
                    Math.Abs(y * scale - height / 2) <= maskRadius) continue;
                int xx = 0, xy = 0, yy = 0;
                for (int i = y - 2; i <= y + 2; ++i)
                    for (int j = x - 2; j <= x + 2; ++j)
                    {
                        int p = i * smallWidth + j;
                        int gx = small[p + 1] - small[p - 1];
                        int gy = small[p + smallWidth] - small[p - smallWidth];
                        xx += gx * gx;
                        xy += gx * gy;
                        yy += gy * gy;
                    }
                // Strong gradients in two directions localize a corner better than a lone edge.
                double quality = ((double)xx * yy - (double)xy * xy) / (xx + yy + 1);
                if (quality > best) { best = quality; bestX = x; bestY = y; }
            }
        if (best < 200) return;
        var f = new Feature { SmallX = bestX, SmallY = bestY,
            X = bestX * scale + scale / 2, Y = bestY * scale + scale / 2 };
        f.Coarse = new Patch(small, smallWidth, bestX, bestY, SmallRadius);
        f.Fine = new Patch(gray, width, f.X, f.Y, FineRadius);
        int xFound, yFound;
        if (f.Fine.Score(gray, width, f.X, f.Y) > 0.99 && Locate(f, out xFound, out yFound))
            features.Add(f);
    }

    private bool Locate(Feature f, out int xFound, out int yFound)
    {
        int x0 = Math.Max(SmallRadius, f.SmallX - smallWidth * 27 / 100);
        int x1 = Math.Min(smallWidth - 1 - SmallRadius, f.SmallX + smallWidth * 27 / 100);
        int y0 = Math.Max(SmallRadius, f.SmallY - smallHeight / 9);
        int y1 = Math.Min(smallHeight - 1 - SmallRadius, f.SmallY + smallHeight / 9);
        double best = 0;
        xFound = yFound = 0;
        for (int y = y0; y <= y1; ++y)
            for (int x = x0; x <= x1; ++x)
            {
                double v = f.Coarse.Score(small, smallWidth, x, y);
                scores[y * smallWidth + x] = v;
                if (v > best) { best = v; xFound = x; yFound = y; }
            }
        if (best < 0.55) return false;
        // Ambiguous repetitions (windows, fences, patterned floors) get no vote.
        for (int y = y0; y <= y1; ++y)
            for (int x = x0; x <= x1; ++x)
                if ((Math.Abs(x - xFound) > 2 || Math.Abs(y - yFound) > 2) &&
                    scores[y * smallWidth + x] > best - 0.025) return false;
        return true;
    }

    private static double Subpixel(double left, double centre, double right)
    {
        double curvature = 2 * centre - left - right;
        if (curvature < 0.00001 || centre > 0.99999) return 0;
        return Math.Max(-0.5, Math.Min(0.5, (right - left) / (2 * curvature)));
    }

    private void FindMatch(Feature f)
    {
        int sx, sy;
        if (!Locate(f, out sx, out sy)) return;
        int cx = sx * scale + scale / 2, cy = sy * scale + scale / 2;
        int margin = FineRadius + 1;
        int x0 = Math.Max(margin, cx - scale), x1 = Math.Min(width - margin - 1, cx + scale);
        int y0 = Math.Max(margin, cy - scale), y1 = Math.Min(height - margin - 1, cy + scale);
        int bx = 0, by = 0;
        double best = 0;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                double score = f.Fine.Score(gray, width, x, y);
                if (score > best) { best = score; bx = x; by = y; }
            }
        if (best < 0.65) return;
        double dx = bx - f.X + Subpixel(f.Fine.Score(gray, width, bx - 1, by), best,
            f.Fine.Score(gray, width, bx + 1, by));
        double dy = by - f.Y + Subpixel(f.Fine.Score(gray, width, bx, by - 1), best,
            f.Fine.Score(gray, width, bx, by + 1));
        double relativeX = (double)f.X / width - 0.5;
        hits.Add(new Hit { Source = f, X = f.X, Y = f.Y, Dx = dx, Dy = dy, Score = best,
            Projection = relativeX * (relativeX + dx / width) });
    }

    public SceneMatch Match(Bitmap frame) { return Match(frame, false); }

    // During a known motion probe, fixed UI details must not vote for zero
    // displacement. Retain only features following the prevailing rotation.
    internal SceneMatch Match(Bitmap frame, bool motionProbe)
    {
        ReadFrame(frame);
        hits.Clear();
        moving.Clear();
        foreach (var f in features) FindMatch(f);
        if (motionProbe) hits.RemoveAll(p => Math.Abs(p.Dx) < 1.5);
        var result = new SceneMatch();
        if (hits.Count == 0) return result;
        // For a horizontal camera rotation, dx = centreShift * (1 + x * x' / focalLength²).
        // Vote over plausible fields of view, also allowing a simple translation.
        double best = 0, shift = 0, curvature = 0;
        for (int k = 0; k <= 32; k++)
        {
            double factor = k * 0.5;
            foreach (var seed in hits)
            {
                double denominator = 1 + factor * seed.Projection;
                if (denominator < 0.5) continue;
                double offset = seed.Dx / denominator;
                double tolerance = 0.55 + Math.Abs(offset) * 0.035;
                double votes = 0;
                foreach (var p in hits)
                {
                    double error = Math.Abs(p.Dx - offset * (1 + factor * p.Projection));
                    if (error < tolerance) votes += p.Score * (1 - 0.75 * error / tolerance);
                }
                if (votes > best) { best = votes; shift = offset; curvature = factor; }
            }
        }
        int count = 0;
        double total = 0, sx = 0, sy = 0;
        double left = width, right = 0, top = height, bottom = 0;
        foreach (var p in hits)
        {
            double projection = 1 + curvature * p.Projection;
            if (projection < 0.5 || Math.Abs(p.Dx - shift * projection) > 0.55 + Math.Abs(shift) * 0.035) continue;
            if (Math.Abs(p.Dy) > 3 + Math.Abs(shift) * 0.20) continue;
            count++;
            if (motionProbe) moving.Add(p.Source);
            total += p.Score;
            sx += p.Score * p.Dx / projection;
            sy += p.Score * p.Dy;
            left = Math.Min(left, p.X);
            right = Math.Max(right, p.X);
            top = Math.Min(top, p.Y);
            bottom = Math.Max(bottom, p.Y);
        }
        if (count == 0) return result;
        result.OffsetX = sx / total;
        result.OffsetY = sy / total;
        result.Curvature = curvature;
        result.Inliers = count;
        result.Coverage = (right - left) / width * ((bottom - top) / height);
        double support = (double)count / features.Count;
        result.Confidence = Math.Min(1, total / count * (0.5 + 0.5 * Math.Min(1, support / 0.75)));
        result.Reliable = count >= 5 && support >= 0.30 && result.Confidence >= 0.53 &&
            right - left >= width * (centralView ? 0.15 : 0.22) && bottom - top >= height * 0.17;
        // Incomplete consensus is still useful for a live reading. Report the
        // actual weighted share of supporting patches, not a stale high score.
        if (!result.Reliable) result.Confidence = total / features.Count;
        return result;
    }

    internal void KeepMovingFeatures()
    {
        if (moving.Count < 7) throw new InvalidOperationException("移动画面中可跟踪的细节不足。");
        features.Clear();
        features.AddRange(moving);
    }

    // Only managed buffers are retained. Input bitmaps are owned by the caller.
    public void Dispose() { features.Clear(); hits.Clear(); moving.Clear(); }
}
