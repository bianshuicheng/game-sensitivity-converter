using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal interface IMeasurementInput
{
    bool Register(IntPtr owner, int key);
    void Unregister(IntPtr owner, int key);
    IntPtr Foreground();
    bool IsDown(int key);
    bool Move(int delta);
}

internal sealed class WindowsMeasurementInput : IMeasurementInput
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int dx, dy;
        public uint data, flags, time;
        public UIntPtr extra;
    }

    // MOUSEINPUT is the largest member of the native INPUT union on x86 and x64.
    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint type;
        public MouseInput mouse;
    }
    private static readonly int InputSize = Marshal.SizeOf(typeof(Input));

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint length, ref Input input, int size);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);
    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr owner, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr owner, int id);

    public bool Register(IntPtr owner, int key)
    {
        const uint NoRepeat = 0x4000;
        return RegisterHotKey(owner, key, NoRepeat, (uint)((int)Keys.F6 + key - 6));
    }

    public void Unregister(IntPtr owner, int key) { UnregisterHotKey(owner, key); }
    public IntPtr Foreground() { return GetForegroundWindow(); }
    public bool IsDown(int key) { return GetAsyncKeyState((int)Keys.F6 + key - 6) < 0; }

    public bool Move(int delta)
    {
        const uint MoveRelative = 0x0001, NoCoalesce = 0x2000;
        Input input = new Input();
        input.mouse.dx = delta;
        input.mouse.flags = MoveRelative | NoCoalesce;
        return SendInput(1, ref input, InputSize) == 1;
    }
}

internal sealed class Measurement : IDisposable
{
    private static readonly int[] Hotkeys = { 6, 7, 9, 10 };
    private const string FocusLost = "游戏失去焦点，本次测量已取消。请重新对准起点测量。";
    private const int NominalFrameMs = 16, TapDelayMs = 200, RampMs = 1000;
    private readonly IntPtr owner;
    private readonly IMeasurementInput input;
    private readonly System.Windows.Forms.Timer displayTimer = new System.Windows.Forms.Timer { Interval = 40 };
    private readonly Func<double> sampleClock;
    private Thread worker;
    private volatile bool stopRequested;
    private volatile string failure;
    private int registered, speedCap, heldKey;
    private int pressTick;
    private double pressTime, lastRepeatTime, fraction;
    private IntPtr game;
    private long counts, displayed;
    private bool disposed;

    public bool Active { get { return registered == Hotkeys.Length; } }
    public event Action<IntPtr> WindowSelected;
    public event Action<long> Progress;
    public event Action<long> Saved;
    public event Action<string> Cancelled;
    public event Action<string> Status;

    public Measurement(IntPtr owner) : this(owner, new WindowsMeasurementInput()) { }

    internal Measurement(IntPtr owner, IMeasurementInput input) : this(owner, input, null) { }

    internal Measurement(IntPtr owner, IMeasurementInput input, Func<double> clock)
    {
        if (owner == IntPtr.Zero) throw new ArgumentException("缺少测量工具窗口。", "owner");
        this.owner = owner;
        this.input = input;
        sampleClock = clock;
        displayTimer.Tick += delegate { Tick(); };
    }

    public bool Start(int speedCap, out string error)
    {
        if (disposed) throw new ObjectDisposedException("Measurement");
        error = null;
        if (Active) { error = "请先完成或取消当前测量。"; return false; }
        if (speedCap <= 0) { error = "速度上限必须大于零。"; return false; }
        foreach (int key in Hotkeys)
        {
            if (!input.Register(owner, key))
            {
                Release();
                error = "F" + key + " 快捷键注册失败。请关闭占用该键的程序后重试。";
                return false;
            }
            registered++;
        }
        this.speedCap = speedCap;
        failure = null;
        counts = displayed = 0;
        return true;
    }

    public bool HandleHotkey(int key)
    {
        if (!Active || Array.IndexOf(Hotkeys, key) < 0) return false;
        StopWorker();
        if (key == 10) { Cancel(); return true; }
        if (game == IntPtr.Zero)
        {
            if (key == 9) return true;
            IntPtr foreground = input.Foreground();
            if (foreground == owner || foreground == IntPtr.Zero)
            {
                if (Status != null) Status("请先切回游戏，对准参照物后再按 F6 或 F7。");
                return true;
            }
            game = foreground;
            if (WindowSelected != null) WindowSelected(game);
            displayTimer.Start();
        }
        if (!CheckSession()) return true;
        if (key == 9)
        {
            if (counts == 0) { Abort("净移动量为零，请重新测量一圈。"); return true; }
            long finalCounts = Math.Abs(counts);
            Release();
            if (Saved != null) Saved(finalCounts);
            return true;
        }

        if (input.IsDown(key == 6 ? 7 : 6)) return true;
        // Count the press even if the user released it before WM_HOTKEY arrived.
        pressTick = Environment.TickCount;
        if (sampleClock != null)
        {
            pressTime = sampleClock();
            lastRepeatTime = pressTime + TapDelayMs;
        }
        fraction = 0;
        if (!Move(key == 6 ? -1 : 1)) { Abort(failure); return true; }
        heldKey = key;
        stopRequested = false;
        if (sampleClock == null && input.IsDown(key))
        {
            worker = new Thread(RunHeldMotion) { IsBackground = true, Name = "Mouse rotation" };
            worker.Start();
        }
        return true;
    }

    private void RunHeldMotion()
    {
        // Start calibrating during the tap grace period. Environment.TickCount can
        // advance by ~16 ms at a time, so never emit a batch when it changes.
        while (!stopRequested && unchecked(Environment.TickCount - pressTick) < TapDelayMs / 2)
        {
            if (!StillHeld()) return;
            Thread.Sleep(1);
        }

        StepPacer.Run(() => !stopRequested && StillHeld(), delegate {
            int heldMs = unchecked(Environment.TickCount - pressTick) - TapDelayMs;
            return heldMs < 0 ? 0 : Speed(heldMs);
        }, Advance);
    }

    private double Speed(double elapsedMs)
    {
        double ramp = Math.Min(1.0, elapsedMs / RampMs);
        return (1.0 + (speedCap - 1.0) * ramp) / NominalFrameMs;
    }

    private bool Advance(double movement)
    {
        fraction += movement;
        if (fraction < 1.0) return true;
        // Never bundle units or replay a backlog if the thread was preempted.
        fraction -= Math.Floor(fraction);
        if (stopRequested || !StillHeld()) return false;
        return Move(heldKey == 6 ? -1 : 1);
    }

    private bool StillHeld()
    {
        if (input.Foreground() != game)
        {
            failure = FocusLost;
            return false;
        }
        return input.IsDown(heldKey) && !input.IsDown(heldKey == 6 ? 7 : 6);
    }

    private bool Move(int delta)
    {
        if (!input.Move(delta))
        {
            failure = "Windows 未能发送鼠标输入。请检查窗口权限后重新测量。";
            return false;
        }
        Interlocked.Add(ref counts, delta);
        return true;
    }

    // Always runs on the UI thread. Neither a repaint nor a slow progress handler
    // participates in the movement scheduler.
    internal void Tick()
    {
        if (!Active || game == IntPtr.Zero) return;
        if (sampleClock != null && heldKey != 0)
        {
            double now = sampleClock();
            if (!StillHeld()) heldKey = 0;
            else if (now > lastRepeatTime)
            {
                double elapsed = now - lastRepeatTime;
                double speed = Speed(now - pressTime - TapDelayMs - elapsed / 2.0);
                if (!Advance(speed * elapsed)) heldKey = 0;
                lastRepeatTime = now;
            }
        }
        if (!CheckSession()) return;
        long value = Interlocked.Read(ref counts);
        if (value == displayed) return;
        displayed = value;
        if (Progress != null) Progress(value);
    }

    private bool CheckSession()
    {
        string error = failure;
        if (error == null && input.Foreground() != game)
            error = FocusLost;
        if (error == null) return true;
        Abort(error);
        return false;
    }

    private void StopWorker()
    {
        stopRequested = true;
        if (worker != null)
        {
            worker.Join();
            worker = null;
        }
        heldKey = 0;
    }

    private void Release()
    {
        StopWorker();
        displayTimer.Stop();
        game = IntPtr.Zero;
        for (int i = 0; i < registered; i++) input.Unregister(owner, Hotkeys[i]);
        registered = 0;
    }

    public void Cancel() { if (Active) Abort("已取消本次测量。"); }

    private void Abort(string reason)
    {
        Release();
        if (Cancelled != null) Cancelled(reason);
    }

    public void Dispose()
    {
        if (disposed) return;
        Release();
        displayTimer.Dispose();
        disposed = true;
    }
}

// Manual and automatic rotation share the same fixed one-unit pacing. Rate is steps/ms.
internal static class StepPacer
{
    private const int CalibrationMs = 45, MaxTickGapMs = 30;

    internal static void Run(Func<bool> active, Func<double> rate, Func<double, bool> advance)
    {
        int mark = Environment.TickCount;
        while (Environment.TickCount == mark) Thread.SpinWait(128);
        mark = Environment.TickCount;
        int blocks = 0;
        double blocksPerMs = 0;
        double stepPerBlock = 0;
        int previousTick = mark;

        while (true)
        {
            // Distribute individual movements between ordinary Windows clock
            // ticks. Estimate local throughput over several ticks, including input cost.
            Thread.SpinWait(128);
            blocks++;
            int tick = Environment.TickCount;
            if (tick != previousTick)
            {
                if (!active()) return;
                // A missed clock tick means we measured a scheduling pause.
                // Using that sample would make the next steps much too fast.
                if (unchecked(tick - previousTick) > MaxTickGapMs)
                {
                    mark = previousTick = tick;
                    blocks = 0;
                    continue;
                }
                previousTick = tick;
                int elapsed = unchecked(tick - mark);
                if (elapsed >= CalibrationMs)
                {
                    double observed = (double)blocks / elapsed;
                    if (blocksPerMs == 0) blocksPerMs = observed;
                    else
                    {
                        // React gradually to sustained changes in processor speed.
                        double bounded = Math.Max(observed, blocksPerMs * 0.70);
                        blocksPerMs += (bounded - blocksPerMs) * 0.30;
                    }
                    blocks = 0;
                    mark = tick;
                }
                if (blocksPerMs > 0) stepPerBlock = rate() / blocksPerMs;
            }
            if (!advance(stepPerBlock)) return;
        }
    }
}
