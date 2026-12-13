using System;
using System.Collections.Generic;
using System.Drawing;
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
    readonly Label name = Caption("", Ink), info = Caption("", Muted), measured = Caption("", Muted);
    readonly Label empty = Caption("", Ink), guidance = Caption("", Muted);
    readonly Label placeholder = Caption("搜索游戏或视角", Muted);
    readonly TextBox search = new TextBox { BorderStyle = BorderStyle.None, AccessibleName = "搜索游戏或视角" };
    readonly Button clear = new Button { Text = "×", AccessibleName = "清除搜索", FlatStyle = FlatStyle.Flat };
    readonly ListBox rows = new ListBox {
        BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false,
        DisplayMember = "Name", AccessibleName = "游戏记录，上下键浏览，空格勾选，Ctrl + A 全选，回车载入，Delete 删除"
    };
    readonly UiButton from, to, edit, delete, uncheck;
    readonly HeaderCheck all = new HeaderCheck();
    readonly HashSet<string> marked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly ToolTip tip = new ToolTip();
    GameProfile[] profiles = new GameProfile[0];
    Font body, small, heading, emphasis;
    float zoom;
    bool filtering;
    string lastSelection;
    GameProfile hovered;
    GameProfile Current { get { return rows.SelectedItem as GameProfile; } }
    internal string SelectedName { get { return Current == null ? null : Current.Name; } }
    internal int CheckedCount { get { return marked.Count; } }
    internal GameProfile[] DeleteTargets
    {
        get
        {
            if (marked.Count == 0) return Current == null ? new GameProfile[0] : new[] { Current };
            return rows.Items.Cast<GameProfile>().Where(p => marked.Contains(p.Name)).ToArray();
        }
    }

    internal event Action<GameProfile> EditRequested;
    internal event Action<GameProfile, int> UseRequested;
    internal event Action<GameProfile[]> DeleteRequested;
    internal event Action SelectionChanged;

    internal HistoryPage()
    {
        BackColor = Design.Canvas;
        DoubleBuffered = true;
        from = new UiButton("设为原游戏", delegate { Use(0); }, false);
        to = new UiButton("设为目标游戏", delegate { Use(1); }, false);
        edit = new UiButton("载入实测", Edit, true);
        delete = new UiButton("删除记录", RequestDelete, false) { Danger = true, Glyph = "trash" };
        uncheck = new UiButton("取消勾选", ClearChecks, false) { Link = true, Visible = false };
        Controls.AddRange(new Control[] { table, detail });
        table.Controls.AddRange(new Control[] { title, summary, searchBox, header, rows, empty, guidance });
        detail.Controls.AddRange(new Control[] { name, measured, info, laps, from, to, edit, delete, uncheck });
        measured.TextAlign = ContentAlignment.MiddleRight;
        header.BackColor = BackColor;
        header.Controls.Add(all);
        all.Click += delegate { ToggleAll(); };
        tip.SetToolTip(all, "全选当前搜索结果，再点一次取消全选");
        header.Paint += delegate(object sender, PaintEventArgs e) {
            DrawRow(e.Graphics, new Rectangle(0, 0, rows.ClientSize.Width, header.Height), null, false);
        };
        rows.DrawItem += DrawItem;
        rows.MouseDown += delegate(object sender, MouseEventArgs e) {
            if (e.Button != MouseButtons.Left || e.X >= S(44) || e.Clicks > 1) return;
            int index = rows.IndexFromPoint(e.Location);
            if (index >= 0) ToggleRecord(index);
        };
        rows.MouseMove += delegate(object sender, MouseEventArgs e) {
            int index = rows.IndexFromPoint(e.Location);
            rows.Cursor = index >= 0 && e.X < S(44) ? Cursors.Hand : Cursors.Default;
            GameProfile item = index < 0 ? null : rows.Items[index] as GameProfile;
            if (hovered == item) return;
            hovered = item;
            tip.SetToolTip(rows, item == null ? "" : item.Name + "    ·    " +
                item.Sensitivity.ToString(CultureInfo.InvariantCulture) + "    ·    " + item.Dpi + " DPI    ·    " + item.Counts + " 步 / 圈");
        };
        rows.ClientSizeChanged += delegate { header.Invalidate(); rows.Invalidate(); };
        rows.SelectedIndexChanged += delegate { if (!filtering) ShowDetails(); };
        rows.MouseDoubleClick += delegate(object sender, MouseEventArgs e) {
            if (e.Button == MouseButtons.Left && e.X >= S(44) && rows.IndexFromPoint(e.Location) >= 0) Edit();
        };
        rows.KeyDown += delegate(object sender, KeyEventArgs e) {
            if (e.KeyData == Keys.Space) { e.SuppressKeyPress = true; ToggleRecord(rows.SelectedIndex); }
            if (e.KeyData == (Keys.Control | Keys.A)) {
                e.SuppressKeyPress = true;
                if (marked.Count < rows.Items.Count) ToggleAll();
            }
            if (e.KeyData == Keys.Escape && marked.Count > 0) { e.SuppressKeyPress = true; ClearChecks(); }
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Edit(); }
            if (e.KeyData == Keys.Delete) { e.SuppressKeyPress = true; RequestDelete(); }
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
        search.TextChanged += delegate { if (!filtering) ApplyFilter(SelectedName); };
        search.Enter += delegate { RefreshSearch(); };
        search.Leave += delegate { RefreshSearch(); };
        search.KeyDown += delegate(object sender, KeyEventArgs e) {
            if (e.KeyCode == Keys.Enter && Current != null) { e.SuppressKeyPress = true; rows.Focus(); }
            if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; search.Clear(); }
        };
        tip.SetToolTip(search, "Ctrl + F 搜索，Esc 清空");
        tip.SetToolTip(delete, "优先删除已勾选的记录。未勾选时仅删除当前行。也可按 Delete。");
        ArrangePage(1);
        ApplyFilter(null);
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
        ApplyFilter(SelectedName);
    }

    internal void SelectRecord(string name)
    {
        if (String.IsNullOrEmpty(name)) return;
        var profile = profiles.FirstOrDefault(p => String.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (profile == null) return;
        int index = rows.Items.IndexOf(profile);
        if (index >= 0) { rows.SelectedIndex = index; return; }
        // Restore a hidden record without briefly selecting an unrelated first row.
        filtering = true;
        try { search.Clear(); }
        finally { filtering = false; }
        ApplyFilter(profile.Name);
    }

    void ApplyFilter(string preferredName)
    {
        // Never carry hidden deletion targets into another search or data set.
        marked.Clear();
        hovered = null;
        tip.SetToolTip(rows, "");
        string query = search.Text.Trim();
        GameProfile[] found = profiles.Where(p => p.Name.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
            (p.ViewMode == 0 ? "普通视角 腰射" : "开镜").Contains(query)).ToArray();
        filtering = true;
        rows.BeginUpdate();
        try
        {
            rows.Items.Clear();
            rows.Items.AddRange(found);
            if (found.Length > 0) rows.SelectedIndex = Math.Max(0, Array.FindIndex(found,
                p => String.Equals(p.Name, preferredName, StringComparison.OrdinalIgnoreCase)));
        }
        finally { rows.EndUpdate(); filtering = false; }
        UpdateChecks();
        empty.Text = profiles.Length == 0 ? "暂无游戏记录" : "未找到匹配的记录";
        guidance.Text = profiles.Length == 0 ? "完成首次测量后，游戏和视角会保存到这里。" : "试试其他关键词，或清空搜索查看全部记录。";
        ShowDetails();
        ArrangePage(zoom);
    }

    void ShowDetails()
    {
        GameProfile p = Current;
        rows.Visible = header.Visible = rows.Items.Count != 0;
        empty.Visible = guidance.Visible = rows.Items.Count == 0;
        detail.Visible = delete.Enabled = p != null;
        if (lastSelection != SelectedName)
        {
            lastSelection = SelectedName;
            if (SelectionChanged != null) SelectionChanged();
        }
        if (p == null) return;
        name.Text = p.Name;
        measured.Text = p.MeasuredUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        string view = p.ViewMode == 0 ? "普通视角" : (p.ViewMode == 1 ? "长按" : "单击") + ViewKeyBox.Describe((Keys)p.ViewKey) + "开镜";
        info.Text = view + "   ·   灵敏度 " + p.Sensitivity.ToString(CultureInfo.InvariantCulture) +
            "   ·   " + p.Dpi + " DPI   ·   " + (p.Counts * 2.54m / p.Dpi).ToString("0.##", CultureInfo.InvariantCulture) +
            " 厘米 / 圈   ·   " + (p.AutoScore == 0 ? "手动测量" : "评分 " + p.AutoScore + " 分");
        tip.SetToolTip(name, p.Name + "    " + measured.Text);
        tip.SetToolTip(info, info.Text);
        tip.SetToolTip(laps, (p.Samples ?? p.Counts.ToString()) + " 步    " + p.MatchText);
        laps.Invalidate();
    }

    void Edit() { if (Current != null && EditRequested != null) EditRequested(Current); }
    void Use(int side) { if (Current != null && UseRequested != null) UseRequested(Current, side); }
    void RequestDelete()
    {
        GameProfile[] targets = DeleteTargets;
        if (targets.Length > 0 && DeleteRequested != null) DeleteRequested(targets);
    }
    internal void ToggleRecord(int index)
    {
        if (index < 0 || index >= rows.Items.Count) return;
        string key = ((GameProfile)rows.Items[index]).Name;
        if (!marked.Add(key)) marked.Remove(key);
        UpdateChecks();
    }
    internal void ToggleAll()
    {
        if (marked.Count == rows.Items.Count) { ClearChecks(); return; }
        foreach (GameProfile item in rows.Items) marked.Add(item.Name);
        UpdateChecks();
    }
    void ClearChecks()
    {
        marked.Clear();
        UpdateChecks();
    }
    void UpdateChecks()
    {
        int n = marked.Count, total = rows.Items.Count;
        all.CheckState = n == 0 ? CheckState.Unchecked : n == total ? CheckState.Checked : CheckState.Indeterminate;
        summary.Text = (search.Text.Trim().Length == 0 ? "共 " : "找到 ") + total + " 条";
        if (total > 0) summary.Text += n == 0 ? "   ·   勾选可批量删除" : "   ·   已勾选 " + n + " 条";
        summary.ForeColor = n > 0 ? Teal : Muted;
        delete.Text = n > 0 ? "删除勾选 (" + n + ")" : "删除记录";
        uncheck.Visible = n > 0;
        rows.Invalidate();
        if (SelectionChanged != null) SelectionChanged();
    }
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
            table.Zoom = detail.Zoom = from.Zoom = to.Zoom = edit.Zoom = delete.Zoom = uncheck.Zoom = scale;
            rows.Font = search.Font = placeholder.Font = from.Font = to.Font = edit.Font = delete.Font = uncheck.Font = body;
            summary.Font = info.Font = measured.Font = guidance.Font = body;
            name.Font = clear.Font = emphasis;
            title.Font = empty.Font = heading;
        }
        int w = Math.Max(ClientSize.Width, S(650)), h = Math.Max(ClientSize.Height, S(410));
        int top = rows.Items.Count == 0 ? h : h - S(189);
        table.SetBounds(0, 0, w, top);
        detail.SetBounds(0, top + S(14), w, S(175));
        title.SetBounds(S(20), S(14), S(87), S(36));
        summary.SetBounds(S(114), S(14), w - S(397), S(36));
        searchBox.SetBounds(w - S(270), S(14), S(250), S(36));
        placeholder.SetBounds(S(32), S(4), S(146), S(28));
        clear.SetBounds(S(216), S(3), S(30), S(30));
        RefreshSearch();
        header.SetBounds(S(1), S(62), w - S(2), S(36));
        all.SetBounds(0, 0, S(44), header.Height);
        int space = top - S(109), count = Math.Max(1, space / S(43));
        int itemHeight = Math.Min(255, space / count);
        if (rows.ItemHeight != itemHeight) rows.ItemHeight = itemHeight;
        rows.SetBounds(S(1), S(98), w - S(2), itemHeight * count);
        empty.SetBounds(S(20), h / 2 - S(16), w - S(40), S(34));
        guidance.SetBounds(S(20), h / 2 + S(24), w - S(40), S(26));
        name.SetBounds(S(18), S(8), w - S(210), S(28));
        measured.SetBounds(w - S(178), S(8), S(160), S(28));
        info.SetBounds(S(18), S(36), w - S(36), S(24));
        laps.SetBounds(S(21), S(65), w - S(42), S(53));
        delete.SetBounds(S(18), S(125), S(147), S(38));
        uncheck.SetBounds(S(170), S(125), S(88), S(38));
        from.SetBounds(w - S(370), S(125), S(105), S(38));
        to.SetBounds(w - S(255), S(125), S(120), S(38));
        edit.SetBounds(w - S(125), S(125), S(105), S(38));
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

    sealed class HeaderCheck : CheckBox
    {
        internal HeaderCheck()
        {
            AutoCheck = false;
            AutoSize = false;
            ThreeState = true;
            AccessibleName = "全选当前搜索结果";
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent.BackColor);
            DrawCheck(e.Graphics, ClientRectangle, CheckState);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -3, -3));
        }
    }

    static void DrawCheck(Graphics g, Rectangle area, CheckState state)
    {
        float scale = area.Width / 44f, size = 17 * scale;
        float x = area.X + (area.Width - size) / 2, y = area.Y + (area.Height - size) / 2;
        bool on = state != CheckState.Unchecked;
        Design.Box(g, new RectangleF(x, y, size, size), 4 * scale, on ? Teal : Color.White,
            on ? Teal : Color.FromArgb(130, 152, 167), 1.2f * scale);
        if (!on) return;
        using (var pen = new Pen(Color.White, 2 * scale))
        {
            if (state == CheckState.Indeterminate)
                g.DrawLine(pen, x + 4 * scale, y + size / 2, x + 13 * scale, y + size / 2);
            else
                g.DrawLines(pen, new[] { new PointF(x + 3.5f * scale, y + 8 * scale),
                    new PointF(x + 7 * scale, y + 12 * scale), new PointF(x + 14 * scale, y + 5 * scale) });
        }
    }

    void DrawItem(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= rows.Items.Count) return;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        var p = (GameProfile)rows.Items[e.Index];
        bool on = marked.Contains(p.Name);
        using (var fill = new SolidBrush(selected ? Tint : on ? Color.FromArgb(241, 250, 248) : Color.White))
            e.Graphics.FillRectangle(fill, e.Bounds);
        if (selected)
            using (var pen = new Pen(Teal, S(3))) e.Graphics.DrawLine(pen, S(2), e.Bounds.Top + S(7), S(2), e.Bounds.Bottom - S(7));
        DrawCheck(e.Graphics, new Rectangle(0, e.Bounds.Top, S(44), e.Bounds.Height),
            on ? CheckState.Checked : CheckState.Unchecked);
        DrawRow(e.Graphics, e.Bounds, p, selected);
        if ((e.State & DrawItemState.Focus) != 0 && rows.Focused) e.DrawFocusRectangle();
    }

    void DrawRow(Graphics g, Rectangle box, GameProfile p, bool selected)
    {
        int x = S(44), available = box.Width - x - S(11);
        // Keep exact scores in the detail card at every width. Narrow tables
        // use that column for names and show the date and time on two lines.
        bool stackedTime = available < S(645);
        int extra = Math.Max(0, available - S(700)) / 12;
        int[] widths = { 0, S(76) + extra, S(50) + extra, S(62) + extra,
            available < S(726) ? 0 : S(56) + extra, S(124) + extra, S(stackedTime ? 90 : 140) + extra };
        widths[0] = available - widths.Sum();
        DateTime stamp = p == null ? DateTime.MinValue : p.MeasuredUtc.ToLocalTime();
        string[] text = p == null ?
            new[] { "游戏 / 视角", "灵敏度", "DPI", "步 / 圈", "评分", "三圈匹配度", "测量时间" } :
            new[] { p.GameName, p.Sensitivity.ToString(CultureInfo.InvariantCulture), p.Dpi.ToString(), p.Counts.ToString(),
                p.AutoScore == 0 ? "手动" : p.AutoScore + " 分", p.AutoScore == 0 && widths[4] == 0 ? "手动测量" : "—",
                stamp.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) };
        for (int i = 0; i < text.Length; ++i)
        {
            if (widths[i] == 0) continue;
            Rectangle r = new Rectangle(x, box.Y, widths[i], box.Height);
            x += widths[i];
            if (i == 0)
            {
                r.Width -= S(7);
                if (p != null && p.ViewMode != 0)
                {
                    var tag = new Rectangle(r.Right - S(38), box.Y + (box.Height - S(23)) / 2, S(38), S(23));
                    r.Width -= S(43);
                    Design.Box(g, tag, S(6), selected ? Color.White : Tint, Color.Transparent);
                    TextRenderer.DrawText(g, "开镜", small, tag, Teal, Design.Center);
                }
            }
            if (i == 5 && p != null && p.Matches != null)
            {
                for (int lap = 0; lap < 3; lap++)
                {
                    Rectangle cell = new Rectangle(r.Left + lap * r.Width / 3, r.Top, r.Width / 3, r.Height);
                    TextRenderer.DrawText(g, p.Matches[lap] + "%", body, cell, Ink, Design.Center);
                }
                continue;
            }
            if (i == 6 && p != null && stackedTime)
            {
                r.Height /= 2;
                TextRenderer.DrawText(g, stamp.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), small, r, Muted, Design.Center);
                r.Y += r.Height;
                TextRenderer.DrawText(g, stamp.ToString("HH:mm", CultureInfo.InvariantCulture), small, r, Muted, Design.Center);
                continue;
            }
            Color color = p == null || i == 6 ? Muted : selected && i == 0 ? Teal : Ink;
            TextRenderer.DrawText(g, text[i], body, r, color, i == 0 ? Fit : Design.Center);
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
            TextRenderer.DrawText(g, p.Counts + " 步 / 圈     ·     此记录没有分圈数据", body, area, Muted, Fit);
            return;
        }
        string[] samples = (p.Samples ?? "").Split('/');
        for (int i = 0; i < 3; i++)
        {
            int margin = S(12), x = area.Width * i / 3 + (i == 0 ? 0 : margin);
            int end = area.Width * (i + 1) / 3 - (i == 2 ? 0 : margin);
            Rectangle cell = new Rectangle(x, S(5), end - x, S(32));
            TextRenderer.DrawText(g, "第 " + (i + 1) + " 圈", body, cell, Muted, Fit);
            if (samples.Length == 3)
                TextRenderer.DrawText(g, samples[i].Trim() + " 步", body, Rectangle.Inflate(cell, -S(47), 0), Ink, Design.Center);
            TextRenderer.DrawText(g, p.Matches[i] + "%", body, cell, Teal, Fit | TextFormatFlags.Right);
            using (var pen = new Pen(Line, S(4)))
            {
                g.DrawLine(pen, x, S(43), end, S(43));
                pen.Color = Teal;
                g.DrawLine(pen, x, S(43), x + cell.Width * p.Matches[i] / 100, S(43));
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
