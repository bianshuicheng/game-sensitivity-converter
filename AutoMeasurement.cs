using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using Keys = System.Windows.Forms.Keys;

// Vision and mouse movement run separately. The scanner only grants a short
// distance ahead, so an unavailable frame cannot leave the camera spinning.
internal sealed class LiveTurnSession : ITurnSession, IDisposable
{
    readonly ScreenCapture capture;
    readonly IMeasurementInput input;
    readonly IntPtr window;
    readonly CancellationToken cancel;
    readonly Thread motion;
    readonly object movement = new object();
    volatile int position, goal, rate;
    volatile bool stopped;
    volatile string error;
    double fraction;

    public LiveTurnSession(IntPtr window, IMeasurementInput input, CancellationToken cancel)
    {
        this.window = window;
        this.input = input;
        this.cancel = cancel;
        capture = new ScreenCapture(window);
        motion = new Thread(Rotate) { IsBackground = true, Name = "Automatic rotation" };
        try { motion.Start(); }
        catch { capture.Dispose(); throw; }
    }

    public int Position { get { return position; } }
    public int TimeMs { get { return Environment.TickCount; } }

    void Check()
    {
        cancel.ThrowIfCancellationRequested();
        if (error != null) throw new InvalidOperationException(error);
        if (input.Foreground() != window) throw new InvalidOperationException("游戏失去焦点，已停止自动测量。");
    }

    public Bitmap Capture()
    {
        Check();
        return capture.Capture();
    }

    public void Wait(int milliseconds)
    {
        Check();
        if (cancel.WaitHandle.WaitOne(milliseconds)) cancel.ThrowIfCancellationRequested();
        Check();
    }

    public void DriveTo(int target, int stepsPerSecond)
    {
        Check();
        lock (movement)
        {
            rate = stepsPerSecond;
            goal = target;
        }
    }

    public void Stop()
    {
        lock (movement) { goal = position; }
    }

    void Rotate()
    {
        try
        {
            StepPacer.Run(delegate {
                Check();
                return !stopped;
            }, () => rate / 1000.0, Advance);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { error = ex.Message; }
    }

    bool Advance(double amount)
    {
        if (stopped || cancel.IsCancellationRequested) return false;
        if (goal == position) { fraction = 0; return true; }
        fraction += amount;
        if (fraction < 1) return true;
        fraction -= Math.Floor(fraction);
        lock (movement)
        {
            int step = Math.Sign(goal - position);
            if (step == 0) return true;
            Check();
            if (!input.Move(step)) throw new InvalidOperationException("Windows 未能发送鼠标移动，测量已停止。");
            position += step;
        }
        return true;
    }

    public void Dispose()
    {
        stopped = true;
        motion.Join();
        capture.Dispose();
    }
}

internal sealed class AutoMeasurement : IDisposable
{
    private sealed class ProgressInfo
    {
        public string Message;
        public int Position, Round, Confidence;
    }

    readonly IntPtr owner;
    readonly IMeasurementInput input;
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 55 };
    readonly Func<IntPtr, CancellationToken, ITurnSession> createSession;
    CancellationTokenSource cancellation;
    Thread worker;
    IntPtr game;
    IntPtr selectedWindow;
    uint targetProcess;
    int armedAt, focusedAt, secondsShown;
    bool focused, registeredF8;
    int rate;
    string error;
    TurnResult result;
    volatile ProgressInfo latest;
    ProgressInfo displayed;
    volatile int[] matches;
    int[] displayedMatches;
    int viewMode;
    Keys viewKey;
    bool autoPick;
    internal Func<Keys, bool, Func<bool>, ViewKeySession> CreateViewKey =
        (key, toggle, focused) => new ViewKeySession(key, toggle, focused);
    public bool Active { get; private set; }
    public event Action<IntPtr> WindowSelected;
    public event Action Scanning;
    public event Action<int[]> MatchesChanged;
    public event Action<string, int, int, int> Progress;
    public event Action<TurnResult> Saved;
    public event Action<string> Cancelled;

    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    uint ProcessOf(IntPtr window)
    {
        if (!(input is WindowsMeasurementInput)) return 1;
        uint process;
        return GetWindowThreadProcessId(window, out process) != 0 ? process : 0;
    }

    public AutoMeasurement(IntPtr owner) : this(owner, new WindowsMeasurementInput(), null) { }

    internal AutoMeasurement(IntPtr owner, IMeasurementInput input,
        Func<IntPtr, CancellationToken, ITurnSession> createSession)
    {
        this.owner = owner;
        this.input = input;
        this.createSession = createSession ?? ((h, token) => new LiveTurnSession(h, input, token));
        timer.Tick += delegate { Poll(); };
    }

    public bool Start(int speedCap, out string message)
    {
        return Arm(speedCap, IntPtr.Zero, true, out message);
    }

    public void Configure(bool pickStart, int mode, Keys key)
    {
        if (Active) throw new InvalidOperationException("测量期间无法更改视角。");
        autoPick = pickStart;
        viewMode = mode;
        viewKey = key;
    }

    public bool StartBound(int speedCap, IntPtr target, out string message)
    {
        if (target == IntPtr.Zero) { message = "请选择游戏窗口。"; return false; }
        return Arm(speedCap, target, true, out message);
    }

    public bool StartCountdown(int speedCap, IntPtr target, out string message)
    {
        if (target == IntPtr.Zero) { message = "请选择游戏窗口。"; return false; }
        return Arm(speedCap, target, false, out message);
    }

    bool Arm(int speedCap, IntPtr target, bool useHotkey, out string message)
    {
        if (Active) { message = "请先结束当前测量。"; return false; }
        if (speedCap <= 0) { message = "速度上限必须大于零。"; return false; }
        if (viewMode < 0 || viewMode > 2 || (viewMode != 0 && !ViewKeyBox.Allowed(viewKey)))
        { message = "请重新录入开镜按键。"; return false; }
        if (target == owner || target == GetDesktopWindow() || (target != IntPtr.Zero && target == GetShellWindow()) ||
            (viewMode != 0 && target == IntPtr.Zero))
        { message = "请选择要测量的游戏窗口。"; return false; }
        targetProcess = target == IntPtr.Zero ? 0 : ProcessOf(target);
        if (target != IntPtr.Zero && targetProcess == 0) { message = "所选窗口已关闭，请重新选择。"; return false; }
        if (useHotkey && !input.Register(owner, 8)) { message = "F8 被占用，请释放该快捷键或选择倒计时。"; return false; }
        if (!input.Register(owner, 10))
        {
            if (useHotkey) input.Unregister(owner, 8);
            message = "F10 被占用，请释放该快捷键后重试。";
            return false;
        }
        registeredF8 = useHotkey;
        selectedWindow = target;
        focused = false;
        secondsShown = 0;
        armedAt = Environment.TickCount;
        Active = true;
        rate = speedCap * 1000 / 16;
        message = null;
        result = null;
        error = null;
        latest = displayed = null;
        matches = displayedMatches = null;
        cancellation = new CancellationTokenSource();
        if (!useHotkey) timer.Start();
        return true;
    }

    public bool HandleHotkey(int key)
    {
        if (!Active || (key != 8 && key != 10)) return false;
        if (key == 10) { Cancel(); return true; }
        if (!registeredF8) return false;
        if (worker != null) return true;
        IntPtr current = input.Foreground();
        if (selectedWindow != IntPtr.Zero && ProcessOf(selectedWindow) != targetProcess)
        { StopWaiting("所选游戏已关闭，请重新选择窗口。"); return true; }
        if (selectedWindow != IntPtr.Zero && current != selectedWindow)
        {
            if (Progress != null) Progress("请切回所选游戏再按 F8。", 0, 0, -1);
            return true;
        }
        if (current == IntPtr.Zero || current == owner || current == GetDesktopWindow() || current == GetShellWindow())
        {
            if (Progress != null) Progress("请先切回游戏，再按 F8。", 0, 0, -1);
            return true;
        }
        BeginScan(current);
        return true;
    }

    void BeginScan(IntPtr window)
    {
        game = window;
        if (WindowSelected != null) WindowSelected(game);
        if (Scanning != null) Scanning();
        if (Progress != null) Progress(viewMode == 0 ? "正在准备画面，请松开鼠标。" : "正在开镜，请保持静止。", 0, 0, -1);
        worker = new Thread(Scan) { IsBackground = true, Name = "Scene measurement" };
        worker.Start();
        timer.Start();
    }

    void Countdown()
    {
        int now = Environment.TickCount;
        if (ProcessOf(selectedWindow) != targetProcess)
        { StopWaiting("所选游戏窗口已关闭，已取消。"); return; }
        if (!focused && unchecked(now - armedAt) >= 30000)
        { StopWaiting("等待游戏切换超时，请重新选择窗口。"); return; }
        if (input.Foreground() != selectedWindow)
        {
            if (focused) StopWaiting("游戏失去焦点，倒计时已取消。");
            return;
        }
        if (!focused)
        {
            focusedAt = now;
            focused = true;
            if (WindowSelected != null) WindowSelected(selectedWindow);
        }
        int elapsed = unchecked(now - focusedAt);
        if (elapsed >= 3000) { BeginScan(selectedWindow); return; }
        int remaining = 3 - elapsed / 1000;
        if (secondsShown == remaining) return;
        secondsShown = remaining;
        if (Progress != null) Progress(remaining + " 秒后自动测量，请松开鼠标。", 0, 0, -1);
    }

    void StopWaiting(string reason)
    {
        Release();
        if (Cancelled != null) Cancelled(reason);
    }

    static Bitmap ViewFrame(ITurnSession session)
    {
        for (int i = 0; i < 160; i++)
        {
            Bitmap image = session.Capture();
            if (image != null) return image;
            session.Wait(10);
        }
        throw new InvalidOperationException("无法获取开镜画面，请检查游戏窗口。");
    }

    // Detect an ignored key before accidentally saving the normal view as a zoom.
    // This is a visual change check, not a game-specific zoom-state detector.
    static bool VisiblyChanged(Bitmap before, Bitmap after)
    {
        if (before.Size != after.Size) throw new InvalidOperationException("游戏窗口尺寸已改变。");
        int changed = 0;
        for (int j = 1; j <= 24; j++)
            for (int i = 1; i <= 48; i++)
            {
                int x = i * before.Width / 49, y = j * before.Height / 25;
                Color a = before.GetPixel(x, y), b = after.GetPixel(x, y);
                if (Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) > 42) changed++;
            }
        return changed >= 56;
    }

    void Scan()
    {
        try
        {
            Func<bool> focusedNow = () => input.Foreground() == game &&
                (selectedWindow == IntPtr.Zero || ProcessOf(selectedWindow) == targetProcess);
            cancellation.Token.ThrowIfCancellationRequested();
            ITurnSession session = createSession(game, cancellation.Token);
            using (session as IDisposable)
            using (var view = viewMode == 0 ? null : CreateViewKey(viewKey, viewMode == 2, focusedNow))
            {
                if (view != null)
                {
                    using (Bitmap before = ViewFrame(session))
                    {
                        view.Enter(cancellation.Token);
                        session.Wait(750);
                        bool changed = false;
                        for (int i = 0; i < 3 && !changed; ++i)
                        {
                            if (!focusedNow()) throw new InvalidOperationException("游戏失去焦点，已停止开镜测量。");
                            if (i > 0) session.Wait(200);
                            using (Bitmap after = ViewFrame(session)) changed = VisiblyChanged(before, after);
                        }
                        if (!changed) throw new InvalidOperationException("未检测到明显的开镜变化。请检查按键或改用手动测量。");
                    }
                }
                cancellation.Token.ThrowIfCancellationRequested();
                int lastMatch = -1;
                var scanner = new TurnScanner(session, rate, delegate(string msg, int pos, int round, int confidence) {
                    if (confidence >= 0 || round == 0) lastMatch = confidence;
                    latest = new ProgressInfo { Message = msg, Position = pos, Round = round, Confidence = lastMatch };
                });
                scanner.AutoPick = autoPick;
                scanner.Zoomed = viewMode != 0;
                scanner.MatchesChanged = values => matches = values;
                result = scanner.Run();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { error = ex.Message; }
    }

    private void Poll()
    {
        if (!Active) return;
        if (worker == null)
        {
            if (!registeredF8 && selectedWindow != IntPtr.Zero) Countdown();
            return;
        }
        int[] updateMatches = matches;
        if (updateMatches != null && displayedMatches != updateMatches)
        {
            displayedMatches = updateMatches;
            if (MatchesChanged != null) MatchesChanged(updateMatches);
        }
        bool focusLost = input.Foreground() != game;
        if (focusLost) cancellation.Cancel();
        if (worker.IsAlive)
        {
            ProgressInfo update = latest;
            if (update != null && update != displayed && Progress != null)
            {
                Progress(update.Message, update.Position, update.Round, update.Confidence);
                displayed = update;
            }
            if (focusLost) error = "游戏失去焦点，测量已取消。";
            return;
        }
        worker.Join();
        bool failed = cancellation.IsCancellationRequested || result == null || error != null;
        string reason = focusLost ? "游戏失去焦点，测量已取消。" : error ?? "已取消自动测量。";
        Release();
        if (failed) { if (Cancelled != null) Cancelled(reason); }
        else if (Saved != null) Saved(result);
    }

    public void Cancel()
    {
        if (!Active) return;
        cancellation.Cancel();
        if (worker != null) return;
        Release();
        if (Cancelled != null) Cancelled("已取消自动测量。");
    }

    void Release()
    {
        if (!Active) return;
        timer.Stop();
        if (registeredF8) input.Unregister(owner, 8);
        input.Unregister(owner, 10);
        registeredF8 = false;
        selectedWindow = IntPtr.Zero;
        worker = null;
        cancellation.Dispose();
        Active = false;
    }

    public void Dispose()
    {
        if (Active)
        {
            cancellation.Cancel();
            if (worker != null) worker.Join();
            Release();
        }
        timer.Dispose();
    }
}
