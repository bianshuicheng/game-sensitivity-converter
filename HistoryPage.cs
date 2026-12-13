using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

internal sealed class HistoryPage : Panel
{
    static readonly Color Ink = Design.Ink, Muted = Design.Hint, Teal = Design.Accent;
    static readonly Color Line = Design.Line, Tint = Design.Pale;
    const TextFormatFlags Fit = Design.Left;

    readonly Surface table = new Surface(), detail = new Surface();
    readonly Panel searchBox = new Panel(), header = new Panel(), laps = new Panel();
    readonly Label title = Caption("游戏记录", Ink), summary = Caption("", Muted);
    readonly Label name = Caption("", Ink), info = Caption("", Muted);
    readonly Label empty = Caption("", Ink), guidance = Caption("", Muted);
    readonly Label placeholder = Caption("搜索游戏或视角", Muted);
    readonly TextBox search = new TextBox { BorderStyle = BorderStyle.None, AccessibleName = "搜索游戏或视角" };
    readonly Button clear = new Button { Text = "×", AccessibleName = "清除搜索", FlatStyle = FlatStyle.Flat };
    readonly ListBox rows = new ListBox {
        BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false,
        DisplayMember = "Name", AccessibleName = "游戏记录，按上下键选择，按回车载入实测"
    };
    readonly UiButton from, to, edit;
    readonly ToolTip tip = new ToolTip();
    GameProfile[] profiles = new GameProfile[0];
    Font body, small, heading, emphasis;
    float zoom;
    bool filtering;
    GameProfile Current { get { return rows.SelectedItem as GameProfile; } }

    internal event Action<GameProfile> EditRequested;
    internal event Action<GameProfile, int> UseRequested;

    internal HistoryPage()
    {
        BackColor = Design.Canvas;
        DoubleBuffered = true;
        from = new UiButton("设为原游戏", delegate { Use(0); }, false);
        to = new UiButton("设为目标游戏", delegate { Use(1); }, false);
        edit = new UiButton("载入实测", Edit, true);
        Controls.AddRange(new Control[] { table, detail });
        table.Controls.AddRange(new Control[] { title, summary, searchBox, header, rows, empty, guidance });
        detail.Controls.AddRange(new Control[] { name, info, laps, from, to, edit });
        header.BackColor = BackColor;
        header.Paint += delegate(object sender, PaintEventArgs e) {
            DrawRow(e.Graphics, new Rectangle(0, 0, rows.ClientSize.Width, header.Height), null, false);
        };
        rows.DrawItem += DrawItem;
        rows.ClientSizeChanged += delegate { header.Invalidate(); rows.Invalidate(); };
        rows.SelectedIndexChanged += delegate { if (!filtering) ShowDetails(); };
        rows.MouseDoubleClick += delegate(object sender, MouseEventArgs e) {
            if (e.Button == MouseButtons.Left && rows.IndexFromPoint(e.Location) >= 0) Edit();
        };
        rows.KeyDown += delegate(object sender, KeyEventArgs e) {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Edit(); }
        };
        laps.Paint += DrawLaps;
        empty.TextAlign = guidance.TextAlign = ContentAlignment.MiddleCenter;
        searchBox.BackColor = Color.White;
        searchBox.Controls.AddRange(new Control[] { placeholder, search, clear });
        searchBox.Paint += PaintSearch;
        searchBox.Click += delegate { search.Focus(); };
        placeholder.Click += delegate { search.Focus(); };
        clear.FlatAppearance.BorderSize = 0;
        clear.ForeColor = Muted;
        clear.Cursor = Cursors.Hand;
        clear.Click += delegate { search.Clear(); search.Focus(); };
        search.TextChanged += delegate { ApplyFilter(); };
        search.Enter += delegate { RefreshSearch(); };
        search.Leave += delegate { RefreshSearch(); };
        search.KeyDown += delegate(object sender, KeyEventArgs e) {
            if (e.KeyCode == Keys.Enter && Current != null) { e.SuppressKeyPress = true; rows.Focus(); }
            if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; search.Clear(); }
        };
        tip.SetToolTip(search, "Ctrl + F 搜索，Esc 清空");
        ArrangePage(1);
        ApplyFilter();
    }

    static Label Caption(string text, Color color)
    {
        return new Label { Text = text, ForeColor = color, AutoEllipsis = true,
            BackColor = Color.White, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
    }

    internal void FocusSearch()
    {
        search.Focus();
        search.SelectAll();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != (Keys.Control | Keys.F)) return base.ProcessCmdKey(ref msg, keyData);
        FocusSearch();
        return true;
    }

    internal void LoadProfiles(GameProfile[] values)
    {
        profiles = (values ?? new GameProfile[0]).OrderByDescending(p => p.MeasuredUtc).ToArray();
        ApplyFilter();
    }

    void ApplyFilter()
    {
        string query = search.Text.Trim();
        string before = Current == null ? null : Current.Name;
        GameProfile[] found = profiles.Where(p => p.Name.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
            (p.ViewMode == 0 ? "普通视角 腰射" : "开镜").Contains(query)).ToArray();
        filtering = true;
        rows.BeginUpdate();
        try
        {
            rows.Items.Clear();
            rows.Items.AddRange(found);
            if (found.Length > 0) rows.SelectedIndex = Math.Max(0, Array.FindIndex(found, p => p.Name == before));
        }
        finally { rows.EndUpdate(); filtering = false; }
        summary.Text = query.Length == 0 ? "共 " + found.Length + " 条" : "找到 " + found.Length + " 条";
        if (found.Length > 0) summary.Text += "    ·    双击载入实测";
        empty.Text = profiles.Length == 0 ? "暂无游戏记录" : "未找到匹配的记录";
        guidance.Text = profiles.Length == 0 ? "完成首次测量后，游戏和视角会保存到这里。" : "试试其他关键词，或清空搜索查看全部记录。";
        ShowDetails();
        ArrangePage(zoom);
    }

    void ShowDetails()
    {
        GameProfile p = Current;
        detail.Visible = rows.Visible = header.Visible = p != null;
        empty.Visible = guidance.Visible = p == null;
        if (p == null) return;
        name.Text = p.Name;
        string view = p.ViewMode == 0 ? "普通视角" : (p.ViewMode == 1 ? "长按" : "单击") + ViewKeyBox.Describe((Keys)p.ViewKey);
        info.Text = view + "    ·    " + p.Dpi + " DPI    ·    " + (p.Counts * 2.54m / p.Dpi).ToString("0.##", CultureInfo.InvariantCulture) + " 厘米 / 圈";
        tip.SetToolTip(name, p.Name + "    " + p.MeasuredUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
        tip.SetToolTip(laps, (p.Samples ?? p.Counts.ToString()) + " 步    " + p.MatchText);
        laps.Invalidate();
    }

    void Edit() { if (Current != null && EditRequested != null) EditRequested(Current); }
    void Use(int side) { if (Current != null && UseRequested != null) UseRequested(Current, side); }
    int S(float n) { return (int)Math.Round(n * zoom); }

    internal void ArrangePage(float scale)
    {
        SuspendLayout();
        if (zoom != scale)
        {
            zoom = scale;
            DisposeFonts();
            body = Design.FontPx(14 * scale);
            small = Design.FontPx(13 * scale);
            heading = Design.FontPx(18 * scale, true);
            emphasis = Design.FontPx(16 * scale, true);
            table.Zoom = detail.Zoom = from.Zoom = to.Zoom = edit.Zoom = scale;
            rows.Font = search.Font = placeholder.Font = from.Font = to.Font = edit.Font = body;
            summary.Font = info.Font = guidance.Font = small;
            name.Font = clear.Font = emphasis;
            title.Font = empty.Font = heading;
            rows.ItemHeight = S(43);
        }
        int w = Math.Max(ClientSize.Width, S(720)), h = Math.Max(ClientSize.Height, S(485));
        int top = Current == null ? h : h - S(162);
        table.SetBounds(0, 0, w, top);
        detail.SetBounds(0, top + S(14), w, S(148));
        title.SetBounds(S(20), S(14), S(87), S(36));
        summary.SetBounds(S(114), S(14), w - S(417), S(36));
        searchBox.SetBounds(w - S(270), S(14), S(250), S(36));
        placeholder.SetBounds(S(32), S(4), S(146), S(28));
        clear.SetBounds(S(216), S(3), S(30), S(30));
        RefreshSearch();
        header.SetBounds(S(1), S(63), w - S(2), S(36));
        rows.SetBounds(S(1), S(99), w - S(2), top - S(113));
        empty.SetBounds(S(20), h / 2 - S(16), w - S(40), S(34));
        guidance.SetBounds(S(20), h / 2 + S(24), w - S(40), S(26));
        name.SetBounds(S(20), S(12), w - S(415), S(28));
        info.SetBounds(S(20), S(40), w - S(415), S(24));
        from.SetBounds(w - S(370), S(20), S(105), S(36));
        to.SetBounds(w - S(255), S(20), S(120), S(36));
        edit.SetBounds(w - S(125), S(20), S(105), S(36));
        laps.SetBounds(S(21), S(74), w - S(42), S(62));
        ResumeLayout(false);
        Invalidate(true);
    }

    void RefreshSearch()
    {
        bool hint = !search.Focused && search.TextLength == 0;
        clear.Visible = search.TextLength > 0;
        placeholder.Visible = hint;
        int left = S(hint ? 178 : 34);
        search.SetBounds(left, (searchBox.Height - search.PreferredHeight) / 2, S(hint ? 184 : 214) - left, search.PreferredHeight);
        searchBox.Invalidate();
    }

    void PaintSearch(object sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        Design.Box(g, new RectangleF(zoom, zoom, searchBox.Width - 2 * zoom - 1, searchBox.Height - 2 * zoom - 1),
            S(8), Color.White, search.Focused ? Teal : Line, Math.Max(1, zoom));
        if (!search.Focused && search.TextLength == 0)
            TextRenderer.DrawText(g, "Ctrl + F", small, new Rectangle(S(185), 0, S(54), searchBox.Height), Muted, Design.Center);
        using (var pen = new Pen(Muted, 1.6f * zoom))
        {
            g.DrawEllipse(pen, S(11), S(11), S(11), S(11));
            g.DrawLine(pen, S(21), S(21), S(25), S(25));
        }
    }

    void DrawItem(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= rows.Items.Count) return;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using (var fill = new SolidBrush(selected ? Tint : Color.White)) e.Graphics.FillRectangle(fill, e.Bounds);
        if (selected)
            using (var pen = new Pen(Teal, S(3))) e.Graphics.DrawLine(pen, S(2), e.Bounds.Top + S(7), S(2), e.Bounds.Bottom - S(7));
        DrawRow(e.Graphics, e.Bounds, (GameProfile)rows.Items[e.Index], selected);
        if ((e.State & DrawItemState.Focus) != 0 && rows.Focused) e.DrawFocusRectangle();
    }

    void DrawRow(Graphics g, Rectangle box, GameProfile p, bool selected)
    {
        int x = S(15), available = box.Width - 2 * x;
        int extra = Math.Max(0, available - S(675)) / 11;
        int[] widths = { 0, S(65) + extra, S(53) + extra, S(64) + extra,
            S(58) + extra, S(137) + extra, S(136) + extra };
        widths[0] = available - widths.Sum();
        string[] text = p == null ?
            new[] { "游戏 / 视角", "灵敏度", "DPI", "步 / 圈", "评分", "三圈匹配度", "测量时间" } :
            new[] { p.GameName, p.Sensitivity.ToString(CultureInfo.InvariantCulture), p.Dpi.ToString(), p.Counts.ToString(),
                p.AutoScore == 0 ? "手动" : p.AutoScore + " 分", p.Matches == null ? "—" : p.MatchText.Replace(" / ", "  "),
                p.MeasuredUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm") };
        for (int i = 0; i < text.Length; ++i)
        {
            Rectangle r = new Rectangle(x, box.Y, widths[i], box.Height);
            if (i == 0)
            {
                r.Width -= S(7);
                if (p != null && p.ViewMode != 0)
                {
                    r.Width -= S(39);
                    int labelEnd = x + TextRenderer.MeasureText(g, p.GameName, body, new Size(8192,512), Fit).Width;
                    var tag = new Rectangle(Math.Min(labelEnd + S(8), r.Right + S(2)), box.Y + (box.Height - S(22)) / 2, S(37), S(22));
                    Design.Box(g, tag, S(6), selected ? Color.White : Tint, Color.Transparent);
                    TextRenderer.DrawText(g, "开镜", small, tag, Teal, Fit | TextFormatFlags.HorizontalCenter);
                }
            }
            Color color = p == null || i == 6 ? Muted : selected && i == 0 ? Teal : Ink;
            TextRenderer.DrawText(g, text[i], p == null || i >= 4 ? small : body, r, color,
                Fit | (i == 0 ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter));
            x += widths[i];
        }
        if (p != null && !selected)
            using (var pen = new Pen(BackColor)) g.DrawLine(pen, S(18), box.Bottom - 1, box.Right - S(18), box.Bottom - 1);
    }

    void DrawLaps(object sender, PaintEventArgs e)
    {
        GameProfile p = Current;
        if (p == null) return;
        Rectangle area = laps.ClientRectangle;
        Graphics g = e.Graphics;
        using (var pen = new Pen(Line)) g.DrawLine(pen, 0, 0, area.Width, 0);
        if (p.Matches == null)
        {
            string kind = p.AutoScore == 0 ? "手动测量" : "自动测量 · " + p.AutoScore + " 分";
            TextRenderer.DrawText(g, kind + "     " + p.Counts + " 步 / 圈     ·     此记录没有分圈数据", body, area, Muted, Fit);
            return;
        }
        string[] samples = (p.Samples ?? "").Split('/');
        for (int i = 0; i < 3; i++)
        {
            int margin = S(15), x = area.Width * i / 3 + (i == 0 ? 0 : margin);
            int end = area.Width * (i + 1) / 3 - (i == 2 ? 0 : margin);
            Rectangle cell = new Rectangle(x, S(7), end - x, S(33));
            TextRenderer.DrawText(g, "第 " + (i + 1) + " 圈", small, cell, Muted, Fit);
            if (samples.Length == 3)
                TextRenderer.DrawText(g, samples[i].Trim() + " 步", body, cell, Ink, Fit | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, p.Matches[i] + "%", body, cell, Teal, Fit | TextFormatFlags.Right);
            using (var pen = new Pen(Line, S(4)))
            {
                g.DrawLine(pen, x, S(48), end, S(48));
                pen.Color = Teal;
                g.DrawLine(pen, x, S(48), x + cell.Width * p.Matches[i] / 100, S(48));
            }
        }
    }

    void DisposeFonts()
    {
        if (body != null) { body.Dispose(); small.Dispose(); heading.Dispose(); emphasis.Dispose(); }
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) tip.Dispose();
        base.Dispose(disposing);
        if (disposing) DisposeFonts();
    }
}
