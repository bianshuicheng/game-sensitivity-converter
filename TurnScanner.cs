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

    private SceneMatch ReadFrame(bool moving = false)
    {
        using (Bitmap frame = NextFrame())
        {
            if (frame.Width != width || frame.Height != height)
                throw new InvalidOperationException("窗口尺寸已改变，请重新测量。");
            SceneMatch result = matcher.Match(frame, moving);
            Show(phase, Percent(result.Confidence));
            return result;
        }
    }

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

    // The current view gets the first chance. Search only after it fails,
    // and stop at the first usable view without retracing the search path.
    private bool PrepareStart()
    {
        const int maxChanges = 3;
        int spacing = Math.Min(160, speed);
        Show("正在检查当前画面，请保持静止", -1);
        session.Wait(350);
        for (int change = 0; ; change++)
        {
            if (change > 0)
            {
                Show("画面细节不足，正在换点 " + change + "/" + maxChanges, -1);
                MoveExact(session.Position + spacing, speed);
                session.Wait(120);
                spacing = Math.Min(speed, spacing + spacing / 2);
            }
            origin = session.Position;
            using (Bitmap frame = NextFrame())
            {
                if (change > 0 && (frame.Width != width || frame.Height != height))
                    throw new InvalidOperationException("游戏画面尺寸已改变，请重新测量。");
                width = frame.Width;
                height = frame.Height;
                matcher = new SceneMatcher(frame, true, Zoomed);
            }
            if (matcher.HasDetail && Calibrate()) return change > 0;
            matcher.Dispose();
            matcher = null;
            if (!AutoPick)
                throw new InvalidOperationException("当前画面缺少可跟踪的细节。请对准静止的建筑、地形，或选择「按需换点」。");
            if (change == maxChanges)
                throw new InvalidOperationException("附近没有稳定的起点。请换个方向或改用手动测量。");
        }
    }

    private bool Calibrate()
    {
        session.Wait(70);
        SceneMatch initial = ReadFrame();
        if (!initial.Reliable || initial.Confidence < 0.70) return false;
        if (Math.Abs(initial.OffsetX) > 1.5 || Math.Abs(initial.OffsetY) > 2)
            throw new InvalidOperationException("请保持角色静止，松开鼠标后再开始。");

        // These forward probes are part of lap one. Ignore static HUD features,
        // but allow small displacements to accumulate at low sensitivity.
        Show("正在检查画面响应");
        for (int probe = 4; probe <= 1024; probe *= 2)
        {
            MoveExact(origin + probe, Math.Min(speed, 500));
            session.Wait(115);
            SceneMatch moved = ReadFrame(true);
            if (!moved.Reliable || Math.Abs(moved.OffsetX) < 3)
            {
                // A small change may register as zero. If we have already lost
                // the reference, larger probes cannot recover it.
                if (!moved.Reliable && probe >= 16)
                {
                    SceneMatch still = ReadFrame();
                    if (!still.Reliable || Math.Abs(still.OffsetX) > 2) return false;
                }
                continue;
            }
            if (moved.Inliers < 7 || Math.Abs(moved.OffsetX) >= width * 0.15 ||
                Math.Abs(moved.OffsetY) > height * 0.03) return false;
            session.Wait(40);
            SceneMatch first = ReadFrame(true);
            if (!first.Reliable || first.Inliers < 7 ||
                Math.Abs(first.OffsetX - moved.OffsetX) > 0.75 ||
                Math.Abs(first.OffsetY - moved.OffsetY) > 1.5) return false;
            matcher.KeepMovingFeatures();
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
            return true;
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

    private double ScanTurn(bool changedStart)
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
        string phase = round > 3 ? "圈数偏差较大，正在重测" :
            changedStart ? "已换起点，正在转圈复核" : "正在转圈，匹配起点";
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
        round = 0;
        expectedTurn = 0;
        try
        {
            bool changedStart = PrepareStart();
            var samples = new List<int>();
            var scores = new List<double>();
            for (round = 1; round <= 5; round++)
            {
                // The first origin precedes its calibration probes. Subsequent
                // laps start at the aligned end of the preceding lap.
                if (round > 1) origin = session.Position;
                double confidence = ScanTurn(round == 1 && changedStart);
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
        finally
        {
            session.Stop();
            if (matcher != null) matcher.Dispose();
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
