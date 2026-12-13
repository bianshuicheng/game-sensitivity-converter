using System;
using System.Drawing;
using System.Windows.Forms;

// Draw inside the main window and leave focus (including the IME) in the editor.
internal sealed class ProfileMenu : Control
{
    internal event Action<GameProfile> Chosen;
    internal event Action MeasureRequested;
    GameProfile[] items = new GameProfile[0];
    int selected, hot = -1, first, capacity, row, top, bottom, pressed = -1, drag = -1, wheel;
    float scale = 1;
    bool hasText, showValues;
    int LastStart { get { return Math.Max(0, items.Length - capacity); } }
    int S(int n) { return (int)Math.Round(n * scale); }

    internal ProfileMenu()
    {
        SetStyle(ControlStyles.Selectable, false);
        SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
        TabStop = false;
        AccessibleRole = AccessibleRole.List;
        AccessibleName = "游戏记录";
    }

    internal int Prepare(GameProfile[] records, string selected, string typed, float zoom, int width, int maxHeight)
    {
        items = records ?? new GameProfile[0];
        this.selected = Array.FindIndex(items, p => String.Equals(p.Name, selected, StringComparison.OrdinalIgnoreCase));
        scale = zoom;
        hasText = !String.IsNullOrWhiteSpace(typed);
        showValues = width >= S(353);
        int limit = Math.Max(0, Math.Min(maxHeight, S(428)));
        int footer = Math.Min(S(49), limit / 2);
        top = limit >= S(126) ? S(39) : S(5);
        row = Math.Max(1, Math.Min(S(42), limit - top - footer));
        capacity = Math.Max(1, Math.Min(items.Length, (limit - top - footer) / row));
        bottom = top + capacity * row;
        first = Math.Max(0, Math.Min(LastStart, this.selected - capacity / 2));
        hot = pressed = drag = -1;
        wheel = 0;
        Invalidate();
        return Math.Min(limit, bottom + footer);
    }

    internal bool HandleKey(Keys key)
    {
        int current = hot >= 0 && hot < items.Length ? hot : selected;
        if (key == Keys.Enter)
        {
            if (current < first || current >= first + capacity) return false;
            Choose(current);
            return true;
        }
        if (items.Length == 0) return false;
        int step;
        switch (key)
        {
            case Keys.Down: step = 1; break;
            case Keys.Up: step = -1; break;
            case Keys.PageDown: step = capacity; break;
            case Keys.PageUp: step = -capacity; break;
            default: return false;
        }
        if (current < first || current >= first + capacity)
            current = step > 0 ? first - 1 : first + capacity;
        hot = Math.Max(0, Math.Min(items.Length - 1, current + step));
        first = Math.Max(hot - capacity + 1, Math.Min(first, hot));
        Invalidate();
        return true;
    }

    internal void ScrollRows(int delta)
    {
        int next = (int)Math.Max(0, Math.Min(LastStart, (long)first + delta));
        if (next == first) return;
        first = next;
        hot = pressed = -1;
        Invalidate();
    }

    void Choose(int index)
    {
        if (index == items.Length) { if (MeasureRequested != null) MeasureRequested(); }
        else if (index >= 0 && Chosen != null) Chosen(items[index]);
    }

    Rectangle Thumb()
    {
        int height = bottom - top;
        int h = Math.Min(height, Math.Max(S(20), height * capacity / items.Length));
        return new Rectangle(Width - S(12), top + (int)((height - h) * (double)first / LastStart), S(5), h);
    }

    bool InTrack(Point p)
    {
        return LastStart > 0 && p.X >= Width - S(18) && p.Y >= top && p.Y < bottom;
    }

    int Hit(Point p)
    {
        if (!ClientRectangle.Contains(p) || p.Y < top || p.Y >= Height - S(5) || InTrack(p)) return -1;
        if (p.Y >= bottom) return items.Length;
        return items.Length == 0 ? -1 : first + (p.Y - top) / row;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (drag >= 0)
        {
            int travel = bottom - top - Thumb().Height;
            if (travel > 0) ScrollRows((int)Math.Round((e.Y - top - drag) * (double)LastStart / travel) - first);
            return;
        }
        int next = Hit(e.Location);
        Cursor = next >= 0 ? Cursors.Hand : Cursors.Default;
        if (hot != next) { hot = next; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hot = -1;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        pressed = Hit(e.Location);
        if (!InTrack(e.Location)) return;
        var thumb = Thumb();
        if (e.Y < thumb.Top || e.Y >= thumb.Bottom) ScrollRows(e.Y < thumb.Top ? -capacity : capacity);
        else { drag = e.Y - thumb.Top; Capture = true; }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        int index = pressed;
        pressed = drag = -1;
        if (index >= 0 && index == Hit(e.Location)) Choose(index);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) drag = -1;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        wheel += e.Delta;
        ScrollRows(-2 * (wheel / 120));
        wheel %= 120;
        var handled = e as HandledMouseEventArgs;
        if (handled != null) handled.Handled = true;
        base.OnMouseWheel(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Parent == null ? Design.Canvas : Parent.BackColor);
        if (row == 0 || Width < S(80) || Height < S(20)) return;
        Design.Box(g, new Rectangle(0, S(2), Width, Height - S(2)), S(12),
            Color.FromArgb(22, 22, 55, 66), Color.Transparent);
        Design.Box(g, new Rectangle(S(2), S(1), Width - S(4), Height - S(6)), S(10),
            Color.White, Color.FromArgb(199, 218, 221), scale);
        int right = Width - S(LastStart > 0 ? 19 : 9);
        int valueRight = right - S(31);
        int valueWidth = Math.Max(S(75), Math.Min(S(106), Width - S(278)));
        using (var label = Design.FontPx(13 * scale))
        using (var body = Design.FontPx(15 * scale))
        using (var action = Design.FontPx(14 * scale, true))
        {
            if (top >= S(32))
            {
                Design.Glyph(g, "history", Design.Hint, S(17), S(12), S(17));
                TextRenderer.DrawText(g, "游戏记录  ·  " + items.Length + " 条", label,
                    new Rectangle(S(41), S(2), Width - S(showValues ? 165 : 62), top - S(2)), Design.Hint, Design.Left);
                if (showValues && items.Length > 0)
                    TextRenderer.DrawText(g, "实测灵敏度", label, new Rectangle(valueRight - S(80), S(2), S(80), top - S(2)),
                        Design.Hint, Design.Left | TextFormatFlags.Right);
            }
            if (items.Length == 0)
                TextRenderer.DrawText(g, hasText ? "没有匹配的游戏记录" : "尚未保存游戏记录", body,
                    new Rectangle(0, top, Width, row), Design.Hint, Design.Center);
            for (int i = first; i < first + capacity && i < items.Length; i++)
            {
                int y = top + (i - first) * row;
                bool chosen = i == selected;
                if (chosen || hot == i)
                    Design.Box(g, new Rectangle(S(9), y + S(1), right - S(9), row - S(2)), S(7),
                        chosen ? Design.Pale : Design.Cool, Color.Transparent);
                var p = items[i];
                var tag = new Rectangle(valueRight - S(46) - (showValues ? valueWidth + S(5) : 0),
                    y + (row - S(23)) / 2, S(46), S(23));
                TextRenderer.DrawText(g, p.GameName, body, new Rectangle(S(19), y, tag.Left - S(25), row),
                    chosen ? Design.Accent : Design.Ink, Design.Left);
                Design.Box(g, tag, S(6), chosen || hot == i ? Color.White : p.ViewMode == 0 ? Design.Cool : Design.Pale, Color.Transparent);
                TextRenderer.DrawText(g, p.ViewMode == 0 ? "普通" : "开镜", label, tag,
                    p.ViewMode == 0 ? Design.Hint : Design.Accent, Design.Center);
                if (showValues)
                    TextRenderer.DrawText(g, Conversion.Format(p.Sensitivity), body,
                        new Rectangle(valueRight - valueWidth, y, valueWidth, row), Design.Ink, Design.Left | TextFormatFlags.Right);
                if (chosen)
                    using (var pen = new Pen(Design.Accent, 2 * scale))
                        g.DrawLines(pen, new[] { new Point(right - S(22), y + row / 2), new Point(right - S(17), y + row / 2 + S(4)),
                            new Point(right - S(9), y + row / 2 - S(5)) });
            }
            if (LastStart > 0) Design.Box(g, Thumb(), S(3), Color.FromArgb(163, 186, 192), Color.Transparent);
            if (hot == items.Length)
                Design.Box(g, new Rectangle(S(9), bottom + S(2), Width - S(18), Height - bottom - S(10)), S(7), Design.Pale, Color.Transparent);
            using (var line = new Pen(Design.Line, scale)) g.DrawLine(line, S(16), bottom, Width - S(16), bottom);
            int center = (bottom + Height - S(5)) / 2;
            Design.Glyph(g, "measure", Design.Accent, S(18), center - S(9), S(18));
            TextRenderer.DrawText(g, hasText ? "实测当前游戏" : "测量新游戏", action,
                new Rectangle(S(44), bottom, Width - S(82), Height - bottom - S(5)), Design.Accent, Design.Left);
            Design.Glyph(g, "go", Design.Accent, Width - S(36), center - S(9), S(18));
        }
    }
}
