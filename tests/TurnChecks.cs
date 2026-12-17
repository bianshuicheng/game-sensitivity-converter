using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// A circular strip viewed through a narrow window. Real matching and turn
// counting run against generated pixels, with no desktop capture or input.
internal sealed class Panorama : ITurnSession, IDisposable
{
    internal const int Period = 720;
    const int Width = 240, Height = 96;
    readonly Bitmap strip = new Bitmap(Period + Width, Height, PixelFormat.Format24bppRgb);
    readonly bool frozen, scope;
    int target, rate;
    double position;
    internal int FirstOrigin = -1, ReverseBeforeTurn, Furthest, StartTime, Measurements;
    internal int StepsPerPixel = 1;
    internal bool Stopped { get { return Position == target; } }
    internal int StopAt = int.MaxValue;
    public int Position { get { return (int)Math.Round(position); } }
    public int TimeMs { get; private set; }

    internal Panorama(int blankWidth, bool frozen = false, bool scope = false, int seed = 7)
    {
        this.frozen = frozen;
        this.scope = scope;
        var random = new Random(seed);
        var data = strip.LockBits(new Rectangle(0, 0, strip.Width, Height),
            ImageLockMode.WriteOnly, strip.PixelFormat);
        var pixels = new byte[data.Stride * Height];
        for (int y = 0; y < Height; y += 2)
        {
            for (int x = 0; x < Period; x += 2)
            {
                byte value = (byte)(x < blankWidth ? 118 : random.Next(30, 220));
                for (int dy = 0; dy < 2; dy++)
                for (int n = 0; n < 6; n++) pixels[(y + dy) * data.Stride + x * 3 + n] = value;
            }
            for (int dy = 0; dy < 2; dy++)
                Array.Copy(pixels, (y + dy) * data.Stride, pixels, (y + dy) * data.Stride + Period * 3, Width * 3);
        }
        Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        strip.UnlockBits(data);
    }

    public Bitmap Capture()
    {
        // Simulate render time while moving. Never advance through the target.
        if (Position != target) Wait(24);
        int x = frozen ? 0 : ((Position / StepsPerPixel % Period) + Period) % Period;
        var frame = strip.Clone(new Rectangle(x, 0, Width, Height), strip.PixelFormat);
        if (scope)
        {
            using (Graphics g = Graphics.FromImage(frame))
            {
                g.FillRectangle(Brushes.Black, 0, 0, Width / 4, Height);
                g.FillRectangle(Brushes.Black, 3 * Width / 4, 0, Width / 4, Height);
                g.DrawLine(Pens.White, Width / 2 - 6, Height / 2, Width / 2 + 6, Height / 2);
            }
        }
        return frame;
    }

    public void DriveTo(int destination, int stepsPerSecond)
    {
        target = destination;
        rate = stepsPerSecond;
    }
    public void Wait(int milliseconds)
    {
        TimeMs += milliseconds;
        int before = Position;
        double diff = target - position;
        position += Math.Sign(diff) * Math.Min(Math.Abs(diff), rate * milliseconds / 1000.0);
        if (FirstOrigin < 0 && Position < before) ReverseBeforeTurn += before - Position;
        Furthest = Math.Max(Furthest, Position);
        if (Position >= StopAt) throw new OperationCanceledException();
        if (TimeMs > 60000) throw new Exception("Virtual time limit exceeded");
    }
    public void Stop() { position = target = Position; }
    public void Dispose() { strip.Dispose(); }

    internal TurnResult Measure(bool autoPick)
    {
        var scanner = new TurnScanner(this, 1500, (message, steps, round, confidence) => {
            if (FirstOrigin < 0 && round == 1)
            {
                FirstOrigin = Position - steps;
                StartTime = TimeMs;
            }
        }) { AutoPick = autoPick, Zoomed = scope };
        scanner.MatchesChanged = values => Measurements = values.Length;
        return scanner.Run();
    }
}

public sealed partial class Converter
{
    static void VerifyTurns(Panorama scene, bool auto, int expectedStart)
    {
        var result = scene.Measure(auto);
        Check(scene.FirstOrigin == expectedStart && scene.ReverseBeforeTurn == 0, "unnecessary search or reversal");
        Check(result.Counts == Panorama.Period && result.Samples == "720 / 720 / 720" &&
            result.Matches.Length == 3 && scene.Measurements == 3 && scene.Stopped, "wrong lap counts or missing matches");
        Console.WriteLine("Turn origin {0}, preparation {1} ms virtual, reverse {2}, samples {3}",
            scene.FirstOrigin, scene.StartTime, scene.ReverseBeforeTurn, result.Samples);
    }

    static void CheckTurns()
    {
        using (var clear = new Panorama(0)) VerifyTurns(clear, true, 0);
        using (var scoped = new Panorama(0, scope: true)) VerifyTurns(scoped, true, 0);
        using (var fixedStart = new Panorama(0, seed: 25)) VerifyTurns(fixedStart, false, 0);
        using (var wall = new Panorama(240)) VerifyTurns(wall, true, 160);
        using (var wall = new Panorama(240))
        {
            try { wall.Measure(false); throw new Exception("blank fixed start was accepted"); }
            catch (InvalidOperationException) { Check(wall.Furthest == 0 && wall.Stopped, "fixed start searched"); }
        }
        using (var empty = new Panorama(Panorama.Period))
        {
            try { empty.Measure(true); throw new Exception("blank panorama produced a result"); }
            catch (InvalidOperationException)
            {
                Check(empty.FirstOrigin < 0 && empty.Furthest <= 760 && empty.ReverseBeforeTurn == 0 &&
                    empty.Measurements == 0 && empty.Stopped, "unbounded search on blank wall");
            }
        }
        using (var still = new Panorama(0, frozen: true))
        {
            try { still.Measure(true); throw new Exception("frozen scene accepted"); }
            catch (InvalidOperationException) { Check(still.FirstOrigin < 0 && still.Stopped, "fixed overlay counted"); }
        }
        using (var cancelled = new Panorama(240) { StopAt = 20 })
        {
            try { cancelled.Measure(true); throw new Exception("ignored cancellation during search"); }
            catch (OperationCanceledException)
            {
                Check(cancelled.FirstOrigin < 0 && cancelled.Stopped && cancelled.Position < 160, "search did not stop");
            }
        }
        using (var slow = new Panorama(0) { StepsPerPixel = 32, StopAt = 600 })
        {
            try { slow.Measure(true); throw new Exception("ignored cancellation during lap"); }
            catch (OperationCanceledException)
            {
                Check(slow.FirstOrigin == 0 && slow.ReverseBeforeTurn == 0 && slow.Stopped, "low sensitivity skipped start");
            }
        }
    }
}
