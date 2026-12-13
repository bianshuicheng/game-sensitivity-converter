using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

// Recording is local to this button. Leaving it abandons an unfinished edit.
internal sealed class ViewKeyBox : UiButton
{
    Keys value = Keys.RButton;
    bool listening;

    public ViewKeyBox() : base("",null,false)
    {
        AccessibleName = "开镜按键";
        AccessibleDescription = "点击后按一个键盘键或鼠标右键、中键、侧键。Esc 取消。";
        Text = Describe(value);
    }

    public Keys Value
    {
        get { return value; }
        set
        {
            if (!Allowed(value)) throw new ArgumentOutOfRangeException("value", "请选择可用的开镜单键。");
            this.value = value;
            listening = false;
            Text = Describe(value);
        }
    }

    // Exclude the primary click, measurement hotkeys, modifiers, system keys
    // and combinations, including settings read back from edited profile files.
    public static bool Allowed(Keys key)
    {
        return key == Keys.RButton || key == Keys.MButton || key == Keys.XButton1 || key == Keys.XButton2 ||
            key == Keys.Space || (key >= Keys.Left && key <= Keys.Down) ||
            (key >= Keys.D0 && key <= Keys.D9) || (key >= Keys.A && key <= Keys.Z) ||
            (key >= Keys.NumPad0 && key <= Keys.Add) || (key >= Keys.Subtract && key <= Keys.Divide) ||
            (key >= Keys.F1 && key <= Keys.F5) || key == Keys.F11 || key == Keys.F12 ||
            (key >= Keys.Oem1 && key <= Keys.Oemtilde) || (key >= Keys.Oem4 && key <= Keys.Oem7);
    }

    public static string Describe(Keys key)
    {
        switch (key)
        {
            case Keys.RButton: return "鼠标右键";
            case Keys.MButton: return "鼠标中键";
            case Keys.XButton1: return "鼠标侧键 1";
            case Keys.XButton2: return "鼠标侧键 2";
            case Keys.Space: return "空格";
            case Keys.Left: return "←";
            case Keys.Up: return "↑";
            case Keys.Right: return "→";
            case Keys.Down: return "↓";
        }
        if (key >= Keys.D0 && key <= Keys.D9) return ((int)key - (int)Keys.D0).ToString();
        if (key >= Keys.NumPad0 && key <= Keys.NumPad9) return "小键盘 " + ((int)key - (int)Keys.NumPad0);
        if (key >= Keys.Oem1 && key <= Keys.Oemtilde) return ";=,-./`"[(int)key - (int)Keys.Oem1].ToString();
        if (key >= Keys.Oem4 && key <= Keys.Oem7) return "[\\]'"[(int)key - (int)Keys.Oem4].ToString();
        return Allowed(key) ? key.ToString() : "未设置";
    }

    protected override void OnClick(EventArgs e)
    {
        listening = !listening;
        Text = listening ? "请按单键…" : Describe(value);
        base.OnClick(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        if (listening) Value = value;
        base.OnLostFocus(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!listening) return base.ProcessCmdKey(ref msg, keyData);
        if (keyData == Keys.Escape) Value = value;
        else if (Allowed(keyData)) Value = keyData;
        else Text = "请换一个键";
        return true;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (listening && e.Button != MouseButtons.Left)
        {
            Keys key = e.Button == MouseButtons.Right ? Keys.RButton :
                e.Button == MouseButtons.Middle ? Keys.MButton :
                e.Button == MouseButtons.XButton1 ? Keys.XButton1 :
                e.Button == MouseButtons.XButton2 ? Keys.XButton2 : Keys.None;
            if (ModifierKeys == Keys.None && Allowed(key)) Value = key;
            else Text = "请按单键";
        }
        base.OnMouseDown(e);
    }
}

// Owned by the measurement thread for exactly one automatic scan.
internal sealed class ViewKeySession : IDisposable
{
    readonly Keys key;
    readonly bool toggle;
    readonly Func<bool> focused;
    readonly Func<Keys, bool> held;
    readonly Func<Keys, bool, bool> send;
    bool started, down, restore, disposed;

    public ViewKeySession(Keys key, bool toggle, Func<bool> focused)
        : this(key, toggle, focused, k => GetAsyncKeyState((int)k) < 0, Send) { }

    internal ViewKeySession(Keys key, bool toggle, Func<bool> focused,
        Func<Keys, bool> held, Func<Keys, bool, bool> send)
    {
        if (!ViewKeyBox.Allowed(key)) throw new ArgumentOutOfRangeException("key", "不支持此开镜键。");
        if (focused == null || held == null || send == null) throw new ArgumentNullException();
        this.key = key;
        this.toggle = toggle;
        this.focused = focused;
        this.held = held;
        this.send = send;
    }

    public void Enter(CancellationToken token)
    {
        if (disposed || started) throw new InvalidOperationException("本次开镜测量已启动或已结束。");
        started = true;
        token.ThrowIfCancellationRequested();
        if (Busy()) throw new InvalidOperationException("请松开开镜键和组合键，再开始测量。");
        if (!focused()) throw new InvalidOperationException("游戏失去焦点，未发送开镜键。");
        token.ThrowIfCancellationRequested();
        if (!send(key, true)) throw new InvalidOperationException("开镜键发送失败，已停止测量。");
        down = true;
        try
        {
            if (toggle)
            {
                FinishTap();
                restore = true;
            }
            token.ThrowIfCancellationRequested();
            if (!focused())
            {
                restore = false;
                throw new InvalidOperationException("游戏失去焦点，请检查开镜状态。");
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    bool Busy()
    {
        return held(key) || held(Keys.ControlKey) || held(Keys.Menu) || held(Keys.ShiftKey) ||
            held(Keys.LWin) || held(Keys.RWin);
    }

    void FinishTap()
    {
        // Allow games that poll once per rendered frame to see both transitions.
        try { Thread.Sleep(65); }
        finally { Release(); }
    }

    void Release()
    {
        // A key pressed by this session must be released even after focus loss.
        for (int i = 0; i < 3; i++)
        {
            if (send(key, false)) { down = false; return; }
            if (i != 2) Thread.Sleep(10);
        }
        throw new InvalidOperationException("开镜键未能释放，请手动按下并松开" + ViewKeyBox.Describe(key) + "。");
    }

    public void Dispose()
    {
        if (down) Release();
        if (disposed) return;
        disposed = true;
        if (!restore || !focused()) return;
        // Do not send a second press to another window or take over a user's key.
        if (Busy()) throw new InvalidOperationException("按键正被占用，请手动恢复视角。");
        if (!focused()) return;
        if (!send(key, true)) throw new InvalidOperationException("未能退出开镜，请手动恢复视角。");
        down = true;
        FinishTap();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Mouse
    {
        public int x, y;
        public uint data, flags, time;
        public UIntPtr extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Keyboard
    {
        public ushort vk, scan;
        public uint flags, time;
        public UIntPtr extra;
    }

    [StructLayout(LayoutKind.Explicit)]
    struct Payload
    {
        [FieldOffset(0)] public Mouse mouse;
        [FieldOffset(0)] public Keyboard keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Input
    {
        public uint type;
        public Payload payload;
    }

    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint key, uint mode);
    [DllImport("user32.dll")] static extern uint SendInput(uint count, ref Input input, int size);

    static bool Send(Keys key, bool press)
    {
        Input input = new Input();
        switch (key)
        {
            case Keys.RButton: input.payload.mouse.flags = press ? 8u : 16u; break;
            case Keys.MButton: input.payload.mouse.flags = press ? 32u : 64u; break;
            case Keys.XButton1:
            case Keys.XButton2:
                input.payload.mouse.flags = press ? 128u : 256u;
                input.payload.mouse.data = key == Keys.XButton1 ? 1u : 2u;
                break;
            default:
                input.type = 1;
                uint code = MapVirtualKey((uint)key, 4); // MAPVK_VK_TO_VSC_EX
                input.payload.keyboard.vk = (ushort)key;
                input.payload.keyboard.scan = (ushort)(code & 255u);
                input.payload.keyboard.flags = ((code & 0xff00u) == 0xe000u ? 1u : 0u) | (press ? 0u : 2u);
                break;
        }
        return SendInput(1, ref input, Marshal.SizeOf(typeof(Input))) == 1;
    }
}
