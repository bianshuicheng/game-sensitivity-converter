using System;
using System.Collections.Generic;
using System.Drawing;

// Both the live session and the offline test scene use signed mouse counts.
internal interface ITurnSession
{
    int Position { get; }
    int TimeMs { get; }
    Bitmap Capture();
    void DriveTo(int position, int stepsPerSecond);
    void Stop();
    void Wait(int milliseconds);
}

internal sealed class TurnResult
{
    public int Counts;
    public int Score;
    public string Samples;
    public int[] Matches;
}

internal sealed class TurnScanner
{
    private readonly ITurnSession session;
    private readonly int speed;
    private readonly Action<string, int, int, int> report;
    private SceneMatcher matcher;
    private int width, height, round, origin;
    private double pixelsPerStep, direction, expectedTurn;
    private string phase;
    private int liveScore = -1;
    internal bool AutoPick { get; set; }
    internal bool Zoomed { get; set; }
    internal Action<int[]> MatchesChanged { get; set; }

    internal TurnScanner(ITurnSession session, int speed, Action<string, int, int, int> report)
    {
        this.session = session;
        this.speed = speed;
        this.report = report;
    }

    private static int Percent(double value)
    {
        return Math.Max(0, Math.Min(100, (int)Math.Round(value * 100)));
    }

    private void Show(string message, int? score = null)
    {
        phase = message;
        if (score.HasValue) liveScore = score.Value;
        report(message, round == 0 ? 0 : session.Position - origin, Math.Min(round, 3), liveScore);
    }

    private Bitmap NextFrame()
    {
        int start = session.TimeMs;
        do
        {
            Bitmap frame = session.Capture();
            if (frame != null) return frame;
            session.Wait(5);
        } while (unchecked(session.TimeMs - start) < 1800);
        throw new InvalidOperationException("无法获取画面，请尝试无边框窗口模式。");
    }

    private SceneMatch ReadFrame(SceneMatcher reference, bool moving)
    {
        using (Bitmap frame = NextFrame())
        {
            if (frame.Width != width || frame.Height != height)
                throw new InvalidOperationException("窗口尺寸已改变，请重新测量。");
            SceneMatch result = reference.Match(frame, moving);
            Show(phase, Percent(result.Confidence));
            return result;
        }
    }

    private SceneMatch ReadFrame() { return ReadFrame(matcher, false); }

    private SceneMatch Settled()
    {
        session.Stop();
        session.Wait(105);
        SceneMatch match = ReadFrame();
        // Discard a delayed frame if rendering has not caught up to the last input.
        for (int i = 0; i < 3; i++)
        {
            session.Wait(24);
            SceneMatch next = ReadFrame();
            if (next.Reliable && match.Reliable &&
                Math.Abs(next.OffsetX - match.OffsetX) < 0.65 &&
                Math.Abs(next.OffsetY - match.OffsetY) < 1.5) return next;
            match = next;
        }
        throw new InvalidOperationException("画面不稳定或起点特征不足。请站定并选择清晰、独特的景物。");
    }

    private void MoveExact(int position, int rate)
    {
        int start = session.TimeMs;
        int timeout = 2200 + (int)(1500.0 * Math.Abs(position - session.Position) / rate);
        session.DriveTo(position, rate);
        while (session.Position != position)
        {
            session.Wait(2);
            if (unchecked(session.TimeMs - start) > timeout)
                throw new InvalidOperationException("移动超时，请重新测量。");
        }
        session.Stop();
    }

    private sealed class Landmark
    {
        public int Position;
        public double Merit, Scale;
        public SceneMatcher View;
        public bool Repeated;
    }

    // Compare a settled pair, then make a small known horizontal movement.
    // A strong static HUD or an unmoving picture is not a valid landmark.
    private Landmark Examine(double scale, List<Landmark> earlier)
    {
        int here = session.Position;
        session.Stop();
        session.Wait(120);
        SceneMatcher view;
        using (Bitmap frame = NextFrame())
        {
            if (width != 0 && (frame.Width != width || frame.Height != height))
                throw new InvalidOperationException("游戏画面尺寸已改变，请重新测量。");
            width = frame.Width;
            height = frame.Height;
            view = new SceneMatcher(frame, true, Zoomed);
        }
        bool keep = false;
        try
        {
            if (!view.HasDetail) { Show(phase, 0); return null; }
            session.Wait(70);
            SceneMatch still = ReadFrame(view, false);
            if (!still.Reliable || still.Confidence < 0.70 || Math.Abs(still.OffsetX) > 1.5 ||
                Math.Abs(still.OffsetY) > 2.0) return null;

            int probe = scale > 0 ? Math.Max(1, Math.Min(192, (int)Math.Round(10 / scale))) : 8;
            for (int i = 0; i < 4; i++)
            {
                MoveExact(here + probe, Math.Min(speed, 500));
                session.Wait(115);
                SceneMatch moved = ReadFrame(view, true);
                if (moved.Reliable && moved.Inliers >= 7 && Math.Abs(moved.OffsetX) >= 3 &&
                    Math.Abs(moved.OffsetX) < width * 0.15 && Math.Abs(moved.OffsetY) <= height * 0.03)
                {
                    session.Wait(40);
                    SceneMatch check = ReadFrame(view, true);
                    if (!check.Reliable || check.Inliers < 7 ||
                        Math.Abs(check.OffsetX - moved.OffsetX) > 0.75 ||
                        Math.Abs(check.OffsetY - moved.OffsetY) > 1.5) return null;
                    view.KeepMovingFeatures();
                    var candidate = new Landmark {
                        Position = here, View = view, Scale = Math.Abs(check.OffsetX) / probe,
                        Merit = 0.20 * still.Confidence + 0.40 * Math.Min(moved.Confidence, check.Confidence)
                            + 0.20 * Math.Min(1, check.Coverage / 0.58) + 0.20 * check.Inliers / 24.0
                    };
                    // Reject distant but visually interchangeable views. Compare
                    // with the current (slightly displaced) picture as well, so
                    // fixed overlays are excluded from the similarity check.
                    if (earlier != null && earlier.Count > 0)
                    {
                        using (Bitmap frame = NextFrame())
                            foreach (var other in earlier)
                            {
                                if ((here - other.Position) * other.Scale < width * 0.40) continue;
                                SceneMatch duplicate = other.View.Match(frame);
                                if (duplicate.Reliable && duplicate.Confidence > 0.76 &&
                                    Math.Abs(duplicate.OffsetX - check.OffsetX) < width * 0.05)
                                    other.Repeated = candidate.Repeated = true;
                            }
                    }
                    keep = true;
                    return candidate;
                }
                if (moved.Reliable && Math.Abs(moved.OffsetX) > width * 0.15) break;
                probe *= 2;
            }
            return null;
        }
        finally { if (!keep) view.Dispose(); }
    }

    private SceneMatcher PickLandmark()
    {
        const int limit = 8;
        int start = session.TimeMs;
        int spacing = Math.Min(160, speed);
        double scale = 0;
        var choices = new List<Landmark>();
        try
        {
            for (int i = 0; i < limit && unchecked(session.TimeMs - start) < 18000; i++)
            {
                Show("正在筛选起点 · 第 " + (i + 1) + " 处", -1);
                int here = session.Position;
                Landmark item = Examine(scale, choices);
                if (item != null)
                {
                    choices.Add(item);
                    scale = item.Scale;
                    if (choices.Count >= 4 && choices.Exists(c => !c.Repeated)) break;
                }
                if (i + 1 == limit) break;
                // Spread samples by a fraction of the visible scene when
                // possible; on a blank wall use a bounded expanding sweep.
                int cap = Math.Min(1050, speed);
                if (scale > 0)
                    spacing = Math.Min(cap, Math.Max(4, (int)(width * (0.29 + 0.057 * (i % 3)) / scale)));
                else if (i > 0) spacing = Math.Min(cap, spacing + spacing / 2);
                MoveExact(here + spacing, speed);
            }
            choices.Sort((a, b) => b.Merit.CompareTo(a.Merit));
            foreach (var choice in choices)
            {
                if (choice.Repeated) continue;
                Show("正在返回并复核选中的起点", -1);
                MoveExact(choice.Position, speed);
                session.Wait(130);
                SceneMatch back = ReadFrame(choice.View, false);
                if (!back.Reliable || Math.Abs(back.OffsetX) > width * 0.05 || Math.Abs(back.OffsetY) > 3)
                    continue;
                Landmark fresh = Examine(choice.Scale, null);
                if (fresh == null) continue;
                try
                {
                    MoveExact(fresh.Position, Math.Min(speed, 500));
                    session.Wait(125);
                    SceneMatch ready = ReadFrame(fresh.View, false);
                    if (ready.Reliable && Math.Abs(ready.OffsetX) < 1.5 && Math.Abs(ready.OffsetY) < 2)
                    {
                        SceneMatcher selected = fresh.View;
                        fresh.View = null;
                        return selected;
                    }
                }
                finally { if (fresh.View != null) fresh.View.Dispose(); }
            }
            throw new InvalidOperationException("未找到稳定、独特的起点。请换到有纹理的静止场景或手动测量。");
        }
        finally
        {
            session.Stop();
            foreach (var item in choices) item.View.Dispose();
        }
    }

    private void Calibrate()
    {
        Show("正在检查画面响应");
        SceneMatch initial = Settled();
        if (Math.Abs(initial.OffsetX) > 1.5 || Math.Abs(initial.OffsetY) > 2)
            throw new InvalidOperationException("请保持角色静止，松开鼠标后再开始。");

        // Estimate local screen displacement per count from two independent offsets.
        for (int probe = 4; probe <= 1024; probe *= 2)
        {
            MoveExact(origin + probe, Math.Min(speed, 500));
            SceneMatch first = Settled();
            if (Math.Abs(first.OffsetX) < 4) continue;
            double estimate = Math.Abs(first.OffsetX) / probe;
            int extra = Math.Max(2, (int)Math.Round(12 / estimate));
            MoveExact(origin + probe + extra, Math.Min(speed, 500));
            SceneMatch second = Settled();
            double observed = (second.OffsetX - first.OffsetX) / extra;
            if (Math.Sign(first.OffsetX) != Math.Sign(observed) ||
                Math.Abs(Math.Abs(observed) / estimate - 1.0) > 0.38 ||
                Math.Abs(second.OffsetY) > Math.Max(3, height * 0.04))
                throw new InvalidOperationException("水平移动响应不稳定。请关闭鼠标加速，保持视角静止后重试。");
            direction = -Math.Sign(observed);
            pixelsPerStep = Math.Abs(second.OffsetX) / (probe + extra);
            // For a perspective camera, curvature = (image width / focal length)^2.
            // Only use consistent geometry as a veto, never as the measured count.
            if (second.Curvature >= 1 && first.Curvature >= 0.5 &&
                Math.Abs(second.Curvature - first.Curvature) <= Math.Max(0.5, second.Curvature * 0.35))
            {
                double focal = width / Math.Sqrt(second.Curvature);
                double probeAngle = Math.Atan(Math.Abs(second.OffsetX) / focal);
                expectedTurn = (probe + extra) * (2.0 * Math.PI / probeAngle);
            }
            return;
        }
        throw new InvalidOperationException("未检测到有效的水平转动，请检查游戏是否接收模拟移动。");
    }

    private double Align()
    {
        Show("正在减速并对齐起点");
        int fineRate = Math.Min(speed, Math.Max(40, (int)(55 / pixelsPerStep)));
        double tolerance = Math.Max(0.5, pixelsPerStep * 0.65);
        for (int attempt = 0; attempt < 9; attempt++)
        {
            SceneMatch m = Settled();
            Show("正在微调并复核画面", (int)Math.Round(m.Confidence * 100));
            if (Math.Abs(m.OffsetY) > Math.Max(2.5, height * 0.025))
                throw new InvalidOperationException("画面发生垂直偏移，请保持角色静止。");
            if (Math.Abs(m.OffsetX) <= tolerance)
            {
                session.Wait(60);
                SceneMatch check = ReadFrame();
                if (check.Reliable && Math.Abs(check.OffsetX) <= tolerance &&
                    Math.Abs(check.OffsetY) <= Math.Max(2.5, height * 0.025))
                    return Math.Min(check.Confidence, m.Confidence);
                continue;
            }
            // Sign reverses automatically when the rendered view overshoots.
            double correction = direction * m.OffsetX / pixelsPerStep;
            int steps = Math.Max(1, (int)Math.Round(Math.Abs(correction) * 0.88));
            MoveExact(session.Position + Math.Sign(correction) * steps, fineRate);
        }
        throw new InvalidOperationException("起点对齐未收敛，请选择更清晰的场景或改用手动测量。");
    }

    private double ScanTurn()
    {
        int startTime = session.TimeMs;
        int awayFrames = 0;
        bool departed = false;
        int previousReading = session.Position;
        int lastProgressAt = session.TimeMs;
        double screenSteps = width / pixelsPerStep;
        int lookAhead = Math.Max(2, (int)(screenSteps * 0.045));
        int rate = Math.Min(speed, Math.Max(40, (int)(screenSteps * 0.82)));
        // A narrow view covers a smaller fraction of a full rotation. Keep
        // both the absolute step limit and wall-clock timeout in every mode.
        int maxCounts = Math.Min(250000, (int)Math.Ceiling(screenSteps * (Zoomed ? 80 : 32)));
        if (expectedTurn > 0) maxCounts = Math.Min(maxCounts, (int)Math.Ceiling(expectedTurn * 1.5));
        string phase = round > 3 ? "圈数偏差较大，正在重测" : "正在旋转，寻找起点";
        int sameFrames = 0;
        long lastFingerprint = 0;
        int lastChangedAt = session.Position;

        while (session.Position - origin < maxCounts && unchecked(session.TimeMs - startTime) < 300000)
        {
            int before = session.Position;
            session.DriveTo(Math.Min(origin + maxCounts, before + lookAhead), rate);
            session.Wait(12);
            SceneMatch m;
            using (Bitmap frame = NextFrame())
            {
                if (frame.Width != width || frame.Height != height)
                    throw new InvalidOperationException("游戏画面尺寸已改变，请重新测量。");
                bool flat;
                long fingerprint = Fingerprint(frame, out flat);
                if (fingerprint == lastFingerprint) sameFrames++;
                else { sameFrames = 0; lastChangedAt = session.Position; }
                lastFingerprint = fingerprint;
                // Crossing an untextured wall can legitimately produce identical
                // pixels. Give it only a bounded grace distance, never accept it
                // as the returning landmark.
                double stillLimit = flat
                    ? Math.Min(width * 1.25, speed * pixelsPerStep * 2.5) : 12;
                if (sameFrames >= 5 && (session.Position - lastChangedAt) * pixelsPerStep > stillLimit)
                    throw new InvalidOperationException("画面停止更新，已取消测量。");
                m = matcher.Match(frame);
            }
            int position = session.Position;
            if (position != previousReading) lastProgressAt = session.TimeMs;
            else if (unchecked(session.TimeMs - lastProgressAt) > 2000)
                throw new InvalidOperationException("鼠标移动已停止，请重新测量。");
            previousReading = position;
            if (!departed)
            {
                awayFrames = m.Reliable ? 0 : awayFrames + 1;
                departed = awayFrames >= 3 && position - origin > screenSteps * 0.18;
            }
            Show(phase, Percent(m.Confidence));
            if (!departed || !m.Reliable || position - origin < screenSteps * 0.72) continue;
            // A returning landmark enters from the opposite side to its departure.
            double offset = direction * m.OffsetX;
            if (offset < -width * 0.055 || Math.Abs(m.OffsetY) > height * 0.06) continue;
            if (offset > width * 0.06)
            {
                rate = Math.Max(25, Math.Min(rate, (int)(screenSteps * 0.24)));
                phase = "已找到起点，正在减速";
                continue;
            }
            session.Stop();
            double confidence = Align();
            int net = session.Position - origin;
            if (expectedTurn > 0 && (net < 0.68 * expectedTurn || net > 1.45 * expectedTurn))
                throw new InvalidOperationException("疑似重复地标或错过起点。请换用独特的静止景物后重试。");
            return confidence;
        }
        throw new InvalidOperationException("寻找起点超时。请换用有明显地标的场景或手动测量。");
    }

    private static long Fingerprint(Bitmap frame, out bool flat)
    {
        long hash = 17;
        int low = 255, high = 0;
        for (int i = 1; i <= 8; i++)
            for (int j = 1; j <= 4; j++)
            {
                Color pixel = frame.GetPixel(frame.Width * i / 9, frame.Height * j / 5);
                hash = unchecked(hash * 31 + pixel.ToArgb());
                int brightness = (pixel.R + 2 * pixel.G + pixel.B) / 4;
                low = Math.Min(low, brightness);
                high = Math.Max(high, brightness);
            }
        flat = high - low < 10;
        return hash;
    }

    internal TurnResult Run()
    {
        round = AutoPick ? 0 : 1;
        origin = session.Position;
        expectedTurn = 0;
        Show(AutoPick ? "准备自动寻找起点，请保持静止" : "正在记录起点，请保持静止", -1);
        session.Wait(350);
        if (AutoPick) matcher = PickLandmark();
        else using (Bitmap reference = NextFrame())
        {
            width = reference.Width;
            height = reference.Height;
            matcher = new SceneMatcher(reference, false, Zoomed);
        }
        using (matcher)
        {
            var samples = new List<int>();
            var scores = new List<double>();
            try
            {
                for (round = 1; round <= 5; round++)
                {
                    origin = session.Position;
                    if (round == 1) Calibrate();
                    double confidence = ScanTurn();
                    samples.Add(session.Position - origin);
                    scores.Add(confidence);
                    TurnResult result = ConsistentResult(samples, scores);
                    if (MatchesChanged != null)
                    {
                        int[] scoresSoFar = result != null ? (int[])result.Matches.Clone() :
                            scores.GetRange(Math.Max(0, scores.Count - 3), Math.Min(3, scores.Count))
                                  .ConvertAll(Percent).ToArray();
                        MatchesChanged(scoresSoFar);
                    }
                    Show("本圈已完成", Percent(confidence));
                    if (result != null) return result;
                }
                throw new InvalidOperationException("复测结果差异较大，请换用静止、特征明显的场景。");
            }
            finally { session.Stop(); }
        }
    }

    private static TurnResult ConsistentResult(List<int> samples, List<double> scores)
    {
        // At most five attempts, so there are only ten possible triples.
        // Preserve chronological order for display and pair each score with
        // the sample that actually produced it, including after a retry.
        TurnResult best = null;
        double bestScore = 0;
        for (int i = 0; i + 2 < samples.Count; i++)
        for (int j = i + 1; j + 1 < samples.Count; j++)
        for (int k = j + 1; k < samples.Count; k++)
        {
            int[] sorted = { samples[i], samples[j], samples[k] };
            Array.Sort(sorted);
            int median = sorted[1];
            int spread = sorted[2] - sorted[0];
            if (median <= 0 || spread > Math.Max(3, median * 0.006)) continue;
            double average = (scores[i] + scores[j] + scores[k]) / 3;
            double score = Math.Min(1, average) * 85 + 15 * (1 - spread / Math.Max(3, median * 0.006));
            if (score < 65 || score <= bestScore) continue;
            bestScore = score;
            best = new TurnResult {
                Counts = median, Score = (int)Math.Round(score),
                Samples = string.Join(" / ", new[] { samples[i], samples[j], samples[k] }),
                Matches = new[] { Percent(scores[i]), Percent(scores[j]), Percent(scores[k]) }
            };
        }
        return best;
    }
}
