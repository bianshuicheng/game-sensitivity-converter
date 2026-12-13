using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

internal sealed class GamePicker : Form
{
    const int ExStyle = -20, ToolWindow = 0x80, AppWindow = 0x40000, NoActivate = 0x08000000;
    const uint OwnerWindow = 4;
    delegate bool VisitWindow(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(VisitWindow visit, IntPtr data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint relation);
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr window, StringBuilder text, int capacity);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();

    sealed class Candidate
    {
        public IntPtr Window;
        public uint Process, Thread;
        public string Title;
        public override string ToString() { return Title; }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr window, int message, IntPtr parameter, string text);

    static readonly Color Ink = Color.FromArgb(22, 42, 56), Muted = Color.FromArgb(83, 104, 121);
    static readonly Color Teal = Color.FromArgb(8, 127, 115), Highlight = Color.FromArgb(225, 245, 240);
    static readonly Color Border = Color.FromArgb(213, 224, 231);
    readonly List<Candidate> choices = new List<Candidate>();
    readonly Panel surface = new Panel { Dock = DockStyle.Fill };
    readonly ListBox windows = new ListBox {
        IntegralHeight = false, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed,
        AccessibleName = "可选的窗口", TabIndex = 1
    };
    readonly TextBox search = new TextBox {
        BorderStyle = BorderStyle.None, AccessibleName = "搜索窗口标题", TabIndex = 0
    };
    readonly Button confirm = new Button { Text = "确认选择", Enabled = false, TabIndex = 2 };
    readonly Button cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, TabIndex = 3 };
    readonly Button refresh = new Button { Text = "刷新列表", TabIndex = 4 };
    readonly Label title = new Label { Text = "选择游戏窗口" };
    readonly Label mode = new Label { BackColor = Highlight, ForeColor = Teal };
    readonly Label instructions = new Label { ForeColor = Muted };
    readonly Label count = new Label();
    readonly Label hint = new Label { ForeColor = Muted };
    readonly Label empty = new Label { BackColor = Color.White, ForeColor = Muted };
    readonly ToolTip tips = new ToolTip();
    Font bodyFont, captionFont, titleFont;
    Rectangle searchBox, listBox;
    float scale = 1;
    int hotRow = -1;
    IntPtr selection;

    public static IntPtr Choose(IWin32Window owner, bool countdown = true)
    {
        using (var picker = new GamePicker(countdown))
            return picker.ShowDialog(owner) == DialogResult.OK ? picker.selection : IntPtr.Zero;
    }

    GamePicker(bool countdown)
    {
        Text = "选择要测量的游戏窗口";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MaximizeBox = MinimizeBox = false;
        ForeColor = Ink;
        BackColor = Color.FromArgb(244, 247, 250);
        mode.Text = countdown ? "3 秒倒计时" : "F8 启动";
        instructions.Text = countdown
            ? "切回游戏并松开鼠标，保持前台 3 秒后自动开始。按 F10 取消测量。"
            : "回到游戏后保持未开镜，按 F8 自动开镜并测量。按 F10 取消测量。";
        foreach (Label label in new[] { title, instructions, mode, hint, count, empty })
            label.TextAlign = ContentAlignment.MiddleLeft;
        hint.TextAlign = ContentAlignment.MiddleRight;
        mode.TextAlign = empty.TextAlign = ContentAlignment.MiddleCenter;
        foreach (Button button in new[] { refresh, confirm, cancel })
        {
            button.FlatStyle = FlatStyle.Flat;
            button.BackColor = Color.White;
            button.FlatAppearance.BorderColor = Border;
            button.FlatAppearance.MouseOverBackColor = Highlight;
        }
        confirm.FlatAppearance.BorderSize = 0;
        confirm.FlatAppearance.MouseOverBackColor = Color.FromArgb(6, 108, 98);
        confirm.FlatAppearance.MouseDownBackColor = Color.FromArgb(5, 91, 82);
        confirm.BackColor = Border;
        confirm.ForeColor = Color.White;
        confirm.EnabledChanged += delegate { confirm.BackColor = confirm.Enabled ? Teal : Border; };
        surface.Paint += DrawSurface;
        surface.Controls.AddRange(new Control[] { title, mode, instructions, search, refresh, count, hint,
            windows, empty, confirm, cancel });
        Controls.Add(surface);
        search.HandleCreated += delegate {
            const int SetCueBanner = 0x1501;
            SendMessage(search.Handle, SetCueBanner, (IntPtr)1, "搜索窗口标题");
        };
        AcceptButton = confirm;
        CancelButton = cancel;
        tips.SetToolTip(refresh, "重新获取窗口列表（F5）");
        search.TextChanged += delegate { ApplyFilter(); };
        search.GotFocus += delegate { surface.Invalidate(searchBox); };
        search.LostFocus += delegate { surface.Invalidate(searchBox); };
        surface.MouseDown += delegate(object sender, MouseEventArgs e) {
            if (searchBox.Contains(e.Location)) search.Focus();
        };
        windows.DrawItem += DrawRow;
        windows.SelectedIndexChanged += delegate { confirm.Enabled = windows.SelectedIndex >= 0; };
        windows.MouseMove += delegate(object sender, MouseEventArgs e) { SetHotRow(windows.IndexFromPoint(e.Location)); };
        windows.MouseLeave += delegate { SetHotRow(-1); };
        windows.MouseDoubleClick += delegate(object sender, MouseEventArgs e) {
            if (e.Button == MouseButtons.Left && windows.IndexFromPoint(e.Location) == windows.SelectedIndex)
                ConfirmSelection();
        };
        refresh.Click += delegate { Reload(); search.Focus(); };
        confirm.Click += delegate { ConfirmSelection(); };
        Arrange(96, new Size(640, 540));
        Load += delegate {
            Arrange(DeviceDpi, Screen.FromControl(this).WorkingArea.Size);
            CenterToParent();
            Reload();
            ActiveControl = search;
        };
        DpiChanged += delegate(object sender, DpiChangedEventArgs e) {
            Arrange(e.DeviceDpiNew, Screen.FromRectangle(e.SuggestedRectangle).WorkingArea.Size);
        };
    }

    int Px(int value) { return (int)Math.Round(value * scale); }

    void Arrange(int dpi, Size available)
    {
        scale = dpi / 96f;
        surface.SuspendLayout();
        Font oldBody = bodyFont, oldCaption = captionFont, oldTitle = titleFont;
        bodyFont = new Font("Microsoft YaHei UI", 14 * scale, GraphicsUnit.Pixel);
        captionFont = new Font("Microsoft YaHei UI", 13 * scale, GraphicsUnit.Pixel);
        titleFont = new Font("Microsoft YaHei UI", 21 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        Font = bodyFont;
        title.Font = titleFont;
        count.Font = instructions.Font = mode.Font = hint.Font = captionFont;
        if (oldBody != null) { oldBody.Dispose(); oldCaption.Dispose(); oldTitle.Dispose(); }
        int w = Math.Min(Px(560), Math.Max(Px(408), available.Width - Px(24)));
        int h = Math.Min(Px(462), Math.Max(Px(325), available.Height - Px(54)));
        int pad = Px(22), right = w - pad;
        ClientSize = new Size(w, h);
        title.SetBounds(pad, Px(14), w - Px(160), Px(34));
        mode.SetBounds(right - Px(96), Px(18), Px(96), Px(27));
        int top = w < Px(500) ? Px(98) : Px(84);
        instructions.SetBounds(pad, Px(46), w - pad * 2, top - Px(53));
        searchBox = new Rectangle(pad, top, w - pad * 2 - Px(108), Px(38));
        search.SetBounds(searchBox.Left + Px(35), top + (searchBox.Height - search.PreferredHeight) / 2,
            searchBox.Width - Px(44), search.PreferredHeight);
        refresh.SetBounds(right - Px(98), top, Px(98), Px(38));
        count.SetBounds(pad, top + Px(43), Px(128), Px(34));
        hint.SetBounds(pad + Px(128), top + Px(43), w - 2 * pad - Px(128), Px(34));
        listBox = Rectangle.FromLTRB(pad, top + Px(77), right, h - Px(74));
        windows.ItemHeight = Px(37);
        windows.Bounds = empty.Bounds = Rectangle.Inflate(listBox, -Px(2), -Px(2));
        cancel.SetBounds(right - Px(214), h - Px(56), Px(94), Px(37));
        confirm.SetBounds(right - Px(110), h - Px(56), Px(110), Px(37));
        surface.ResumeLayout();
        surface.Invalidate();
    }

    void DrawSurface(object sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.FillRectangle(Brushes.White, searchBox);
        g.FillRectangle(Brushes.White, listBox);
        using (var line = new Pen(Border))
        {
            g.DrawRectangle(line, listBox.Left, listBox.Top, listBox.Width - 1, listBox.Height - 1);
            if (search.Focused) line.Color = Teal;
            g.DrawRectangle(line, searchBox.Left, searchBox.Top, searchBox.Width - 1, searchBox.Height - 1);
        }
        int x = searchBox.X + Px(12), y = searchBox.Y + Px(12);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var pen = new Pen(Muted, 1.6f * scale))
        {
            g.DrawEllipse(pen, x, y, Px(11), Px(11));
            g.DrawLine(pen, x + Px(10), y + Px(10), x + Px(15), y + Px(15));
        }
    }

    void SetHotRow(int index)
    {
        if (hotRow == index) return;
        hotRow = index;
        tips.SetToolTip(windows, index < 0 ? null : windows.Items[index].ToString());
        windows.Invalidate();
    }

    void DrawRow(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= windows.Items.Count) return;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        Color fill = selected ? Highlight : e.Index == hotRow ? BackColor : Color.White;
        using (var brush = new SolidBrush(fill)) e.Graphics.FillRectangle(brush, e.Bounds);
        int x = e.Bounds.Left + Px(13), y = e.Bounds.Top + e.Bounds.Height / 2;
        using (var pen = new Pen(selected ? Teal : Muted, 1.4f * scale))
        {
            e.Graphics.DrawRectangle(pen, x, y - Px(6), Px(15), Px(12));
            e.Graphics.DrawLine(pen, x, y - Px(2), x + Px(15), y - Px(2));
            if (selected)
            {
                int right = e.Bounds.Right - Px(13);
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.DrawLines(pen, new[] { new Point(right - Px(13), y),
                    new Point(right - Px(8), y + Px(5)), new Point(right, y - Px(5)) });
            }
        }
        Rectangle text = Rectangle.Inflate(e.Bounds, -Px(39), 0);
        TextRenderer.DrawText(e.Graphics, windows.Items[e.Index].ToString(), bodyFont, text, selected ? Teal : Ink,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F5) { Reload(); search.Focus(); return true; }
        if (keyData == (Keys.Control | Keys.F)) { search.Focus(); search.SelectAll(); return true; }
        if (search.Focused && (keyData == Keys.Down || keyData == Keys.Up || keyData == Keys.Enter))
        {
            if (windows.Items.Count > 0)
            {
                windows.Focus();
                windows.SelectedIndex = keyData == Keys.Up ? windows.Items.Count - 1 : 0;
            }
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    static Candidate ReadCandidate(IntPtr window)
    {
        if (!IsWindowVisible(window) || window == GetShellWindow()) return null;
        uint pid;
        uint thread = GetWindowThreadProcessId(window, out pid);
        if (thread == 0 || pid == GetCurrentProcessId()) return null;
        int style = GetWindowLongW(window, ExStyle);
        if ((style & (ToolWindow | NoActivate)) != 0 ||
            ((style & AppWindow) == 0 && GetWindow(window, OwnerWindow) != IntPtr.Zero)) return null;
        var buffer = new StringBuilder(512);
        if (GetWindowText(window, buffer, buffer.Capacity) == 0) return null;
        string title = buffer.ToString().Trim();
        if (title.Length == 0 || title.StartsWith("鼠标灵敏度转换", StringComparison.Ordinal) || title == "选择要测量的游戏窗口" ||
            title == "Program Manager") return null;
        return new Candidate { Window = window, Process = pid, Thread = thread, Title = title };
    }

    void Reload()
    {
        choices.Clear();
        EnumWindows(delegate(IntPtr window, IntPtr data) {
            Candidate item = ReadCandidate(window);
            if (item != null) choices.Add(item);
            return true;
        }, IntPtr.Zero);
        choices.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Title, b.Title));
        ApplyFilter();
    }

    void ApplyFilter()
    {
        string filter = search.Text.Trim();
        SetHotRow(-1);
        windows.BeginUpdate();
        try
        {
            windows.Items.Clear();
            foreach (Candidate choice in choices)
                if (choice.Title.IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) >= 0)
                    windows.Items.Add(choice);
            windows.SelectedIndex = -1;
        }
        finally { windows.EndUpdate(); }
        confirm.Enabled = false;
        count.Text = "可选窗口  " + windows.Items.Count;
        empty.Visible = windows.Items.Count == 0;
        windows.Visible = windows.Items.Count > 0;
        empty.Text = choices.Count == 0 ? "未找到可选窗口，请打开游戏后刷新列表。" : "没有匹配的窗口，请换个关键词。";
        hint.ForeColor = Muted;
        hint.Text = windows.Items.Count > 0 ? "双击确认，也可用方向键和回车键" : "按 F5 刷新";
    }

    void ConfirmSelection()
    {
        Candidate chosen = windows.SelectedItem as Candidate;
        if (chosen == null) return;
        Candidate current = ReadCandidate(chosen.Window);
        if (current == null || current.Process != chosen.Process || current.Thread != chosen.Thread)
        {
            Reload();
            hint.ForeColor = Color.FromArgb(177, 73, 38);
            hint.Text = "原窗口已失效，请重新选择游戏窗口。";
            return;
        }
        selection = chosen.Window;
        DialogResult = DialogResult.OK;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) tips.Dispose();
        base.Dispose(disposing);
        if (disposing)
        {
            if (bodyFont != null) bodyFont.Dispose();
            if (captionFont != null) captionFont.Dispose();
            if (titleFont != null) titleFont.Dispose();
        }
    }
}
