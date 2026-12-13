using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal sealed class MeasurementOverlay : Form
{
    const int NoActivate = 0x08000000, ToolWindow = 0x80, Transparent = 0x20;
    const TextFormatFlags Line = TextFormatFlags.SingleLine;

    static readonly Color Muted = Color.FromArgb(184, 205, 216);
    static readonly Color Mint = Color.FromArgb(95, 237, 201);
    static readonly Color Amber = Color.FromArgb(255, 203, 119);
    static readonly Color Border = Color.FromArgb(56, 82, 94);
    static readonly Color LiveCell = Color.FromArgb(18, 66, 66);
    static readonly Color CompleteCell = Color.FromArgb(30, 54, 67);
    static readonly Color EmptyCell = Color.FromArgb(23, 44, 56);
    static readonly Color Track = Color.FromArgb(53, 82, 95);
    static readonly Color Cap = Color.FromArgb(41, 64, 78);

    string game, status;
    bool automatic, countdown, scanning;
    bool? result;
    int round, confidence = -1;
    readonly int[] matches = { -1, -1, -1 };
    long counts;
    float scale;
    Font textFont, headlineFont, valueFont, keyFont;

    public MeasurementOverlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.FromArgb(12, 29, 40);
        ForeColor = Color.White;
        DoubleBuffered = true;
        // WinForms uses a layered window for opacity. WS_EX_TRANSPARENT then
        // lets clicks pass through even when the game runs in another process.
        Opacity = 0.96;
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            p.ExStyle |= NoActivate | ToolWindow | Transparent;
            return p;
        }
    }

    public void Present(Rectangle screenBounds, string gameName, bool automatic)
    {
        Present(screenBounds, gameName, automatic, false);
    }

    public void Present(Rectangle screenBounds, string gameName, bool automatic, bool countdown)
    {
        this.automatic = automatic;
        this.countdown = countdown;
        scanning = false;
        SetMatches(null);
        game = gameName;
        result = null;
        UpdateStatus(countdown ? "请在 30 秒内切回所选游戏，3 秒后开始。" :
            automatic ? "请切回游戏，站定后松开鼠标。" :
            "请切回游戏，对准固定标记并松开鼠标。", 0, 0, -1);
        Reposition(screenBounds);
        if (!Visible) Show();
    }

    public void Reposition(Rectangle screenBounds)
    {
        if (screenBounds.Width <= 0 || screenBounds.Height <= 0)
            screenBounds = Screen.FromPoint(Cursor.Position).WorkingArea;

        // Capture starts below the top quarter of the client. Keep the entire
        // overlay, including the top margin, within the first fifth.
        int available = Math.Max(1, screenBounds.Height / 5);
        float factor = Math.Max(1f, Math.Min(2f, screenBounds.Height / 1080f));
        int nominalHeight = automatic ? 144 : 108;
        int width = Math.Max(1, Math.Min(screenBounds.Width - 8, (int)((automatic ? 642 : 598) * factor)));
        int height = Math.Min(available - (available >= 140 ? 8 : 0), (int)(nominalHeight * factor));
        int margin = Math.Min(available - height, (int)(14 * factor));
        float nextScale = Math.Min(factor, Math.Max(0.70f,
            Math.Min(height / (float)nominalHeight, width / 480f)));
        if (nextScale != scale)
        {
            ReleaseFonts();
            scale = nextScale;
            textFont = new Font("Microsoft YaHei UI", 14 * scale, GraphicsUnit.Pixel);
            headlineFont = new Font("Microsoft YaHei UI", 16 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
            valueFont = new Font("Segoe UI", 19 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
            keyFont = new Font("Segoe UI", 13 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        }
        Rectangle area = new Rectangle(screenBounds.Left + (screenBounds.Width - width) / 2,
            screenBounds.Top + margin, width, height);
        if (Bounds != area) Bounds = area;
    }

    public void UpdateStatus(string message, long counts, int round, int confidence)
    {
        status = message;
        this.counts = counts;
        this.round = round;
        this.confidence = Math.Min(100, confidence);
        Invalidate();
    }

    public void SetScanning(bool active)
    {
        if (scanning == active) return;
        scanning = active;
        Invalidate();
    }

    public void SetMatches(int[] values)
    {
        for (int i = 0; i < matches.Length; ++i)
            matches[i] = values != null && i < values.Length ? Math.Min(100, values[i]) : -1;
        Invalidate();
    }

    public void ShowResult(string message, bool success)
    {
        result = success;
        status = message;
        Invalidate();
    }

    int Px(float n) { return (int)Math.Round(n * scale); }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (textFont == null) return;
        Graphics g = e.Graphics;
        int w = ClientSize.Width, h = ClientSize.Height;
        int pad = Math.Min(Px(16), w / 12);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using (Pen line = new Pen(Border))
            g.DrawRectangle(line, 0, 0, w - 1, h - 1);

        if (h < Px(automatic ? 116 : 88))
        {
            DrawShortView(g, w, h, pad);
            return;
        }

        int head = automatic ? h * 26 / 100 : h / 3;
        DrawHeader(g, w, head, pad);
        int y = head;
        if (automatic)
        {
            int cellHeight = h * 30 / 100;
            DrawMatches(g, new Rectangle(pad, y, w - pad * 2, cellHeight));
            y += cellHeight + Px(3);
        }
        if (result.HasValue)
        {
            Rectangle area = new Rectangle(pad, y, w - 2 * pad, h - y - Px(3));
            DrawText(g, status, headlineFont, area, result.Value ? ForeColor : Amber, TextFormatFlags.WordBreak);
            return;
        }
        int split = y + (h - y) / 2;
        bool narrow = w < Px(515);
        DrawText(g, status, narrow ? textFont : headlineFont,
            new Rectangle(pad, y, w - pad * 2, split - y), ForeColor, Line);
        DrawCommands(g, new Rectangle(pad, split, w - 2 * pad, h - split - Px(7)), narrow);
    }

    bool WaitingForKey { get { return !scanning && round == 0 && !countdown && !result.HasValue; } }

    static string Percent(int value) { return value < 0 ? "—" : value + "%"; }

    // Grayscale antialiasing avoids coloured fringes on the translucent HUD.
    static void DrawText(Graphics g, string text, Font font, Rectangle box, Color color, TextFormatFlags flags)
    {
        if (string.IsNullOrEmpty(text) || box.Width <= 0 || box.Height <= 0) return;
        using (StringFormat format = StringFormat.GenericTypographic)
        using (var brush = new SolidBrush(color))
        {
            format.Alignment = (flags & TextFormatFlags.HorizontalCenter) != 0 ? StringAlignment.Center :
                (flags & TextFormatFlags.Right) != 0 ? StringAlignment.Far : StringAlignment.Near;
            format.LineAlignment = StringAlignment.Center;
            format.Trimming = StringTrimming.EllipsisCharacter;
            format.FormatFlags &= ~StringFormatFlags.NoClip;
            if ((flags & TextFormatFlags.SingleLine) != 0) format.FormatFlags |= StringFormatFlags.NoWrap;
            g.DrawString(text, font, brush, box, format);
        }
    }

    static int WidthOf(Graphics g, string text, Font font)
    {
        using (StringFormat format = StringFormat.GenericTypographic)
            return (int)Math.Ceiling(g.MeasureString(text, font, 4096, format).Width);
    }

    static void Fill(Graphics g, Rectangle area, Color color, int radius)
    {
        int d = Math.Min(Math.Min(area.Width, area.Height), radius * 2);
        using (Brush brush = new SolidBrush(color))
        {
            if (d < 2)
            {
                g.FillRectangle(brush, area);
                return;
            }
            using (var path = new GraphicsPath())
            {
                path.AddArc(area.Left, area.Top, d, d, 180, 90);
                path.AddArc(area.Right - d, area.Top, d, d, 270, 90);
                path.AddArc(area.Right - d, area.Bottom - d, d, d, 0, 90);
                path.AddArc(area.Left, area.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillPath(brush, path);
                g.SmoothingMode = SmoothingMode.None;
            }
        }
    }

    void DrawHeader(Graphics g, int w, int h, int pad)
    {
        Color accent = result == false ? Amber : Mint;
        int dot = Px(8);
        Fill(g, new Rectangle(pad, (h - dot) / 2, dot, dot), accent, dot);
        string mode = automatic ? "自动测量" : "手动测量";
        if (result.HasValue) mode = result.Value ? "测量完成" : "测量已停止";
        int start = pad + dot + Px(9);
        int labelWidth = WidthOf(g, mode, textFont) + Px(2);
        DrawText(g, mode, textFont, new Rectangle(start, 0, labelWidth, h), ForeColor, Line);
        string count = counts.ToString("N0") + " 步";
        int countWidth = WidthOf(g, count, headlineFont) + Px(2);
        int right = w - pad - countWidth;
        DrawText(g, count, headlineFont, new Rectangle(right, 0, countWidth, h),
            accent, Line | TextFormatFlags.Right);
        if (automatic && round > 0)
        {
            string lap = "第 " + round + " / 3 圈";
            int lapWidth = WidthOf(g, lap, textFont) + Px(2);
            right -= lapWidth + Px(18);
            DrawText(g, lap, textFont, new Rectangle(right, 0, lapWidth, h), Muted, Line);
        }
        int divider = start + labelWidth + Px(10);
        int x = divider + Px(13);
        int remaining = right - x - Px(10);
        if (remaining < Px(35)) return;
        using (var pen = new Pen(Border, Math.Max(1, Px(1))))
            g.DrawLine(pen, divider, h / 2 - Px(6), divider, h / 2 + Px(6));
        DrawText(g, game, textFont, new Rectangle(x, 0, remaining, h), Muted, Line);
    }

    void DrawMatches(Graphics g, Rectangle area)
    {
        bool average = result == true && matches[0] >= 0 && matches[1] >= 0 && matches[2] >= 0;
        int current = average ? (matches[0] + matches[1] + matches[2] + 1) / 3 : confidence;
        bool narrow = area.Width < Px(550);
        int gap = Px(narrow ? 4 : 8);
        int inset = Px(narrow ? 6 : 11);
        bool bars = area.Height >= Px(33);
        for (int i = 0; i < 4; i++)
        {
            int value = i == 0 ? current : matches[i - 1];
            string label = i == 0 ? (average ? "平均" : result.HasValue ? "末帧" : "实时") +
                (narrow ? "" : "匹配") : narrow ? i + " 圈" : "第 " + i + " 圈";
            Rectangle cell = Rectangle.FromLTRB(
                area.Left + (area.Width + gap) * i / 4, area.Top,
                area.Left + (area.Width + gap) * (i + 1) / 4 - gap, area.Bottom);
            Fill(g, cell, i == 0 ? LiveCell : value < 0 ? EmptyCell : CompleteCell, Px(5));
            Rectangle inner = Rectangle.Inflate(cell, -inset, 0);
            if (bars)
            {
                int line = Math.Max(1, Px(2));
                Rectangle meter = new Rectangle(inner.Left, cell.Bottom - Px(7), inner.Width, line);
                Fill(g, meter, i == 0 ? Border : Track, 0);
                if (value > 0)
                {
                    meter.Width = Math.Max(1, (inner.Width * value + 50) / 100);
                    Fill(g, meter, Mint, 0);
                }
                inner.Height -= Px(6);
            }
            DrawText(g, label, textFont, inner, i == 0 ? ForeColor : Muted, Line);
            DrawText(g, Percent(value), narrow || !bars ? textFont : valueFont, inner,
                value < 0 ? Muted : i == 0 ? Mint : ForeColor, Line | TextFormatFlags.Right);
        }
    }

    // Even on very short windowed games, keep the readings and cancel hint.
    void DrawShortView(Graphics g, int w, int h, int pad)
    {
        int split = h / 2;
        if (automatic)
            DrawMatches(g, new Rectangle(pad, 2, w - pad * 2, Math.Max(1, split - 2)));
        else
            DrawText(g, counts.ToString("N0") + " 步      " + (result.HasValue ? game : status), textFont,
                new Rectangle(pad, 0, w - pad * 2, split), ForeColor, Line);
        string hint = result.HasValue ? "" : !automatic ? "F6 左转    F7 右转    F9 保存    F10 取消" :
            WaitingForKey ? "F8 开始   F10 取消     " : "F10 取消     ";
        if (automatic || result.HasValue) hint += status;
        DrawText(g, hint, textFont, new Rectangle(pad, split, w - pad * 2, h - split),
            result == false ? Amber : ForeColor, Line);
    }

    void DrawCommands(Graphics g, Rectangle area, bool narrow)
    {
        int y = area.Top + (area.Height - Px(22)) / 2;
        int end = area.Right - Px(78);
        if (automatic)
        {
            if (WaitingForKey) DrawKey(g, area.Left, y, "F8", "开始自动测量");
            else DrawText(g, countdown && !scanning && round == 0 ?
                "保持游戏在前台，无需按 F8" : "保持角色静止，等待三圈测量结束", textFont,
                new Rectangle(area.Left, area.Top, end - area.Left - Px(8), area.Height), Muted, Line);
        }
        else
        {
            int stride = Px(narrow ? 78 : 89);
            DrawKey(g, area.Left, y, "F6", "左转");
            DrawKey(g, area.Left + stride, y, "F7", "右转");
            DrawKey(g, area.Left + stride * 2, y, "F9", "保存");
            if (!narrow)
                DrawText(g, "轻点微调，长按加速", textFont,
                    new Rectangle(area.Left + stride * 3, area.Top, end - area.Left - stride * 3, area.Height), Muted, Line);
        }
        DrawKey(g, end, y, "F10", "取消");
    }

    void DrawKey(Graphics g, int x, int y, string key, string label)
    {
        Rectangle cap = new Rectangle(x, y, Px(key.Length == 2 ? 32 : 39), Px(22));
        Fill(g, cap, Border, Px(4));
        Fill(g, Rectangle.Inflate(cap, -Px(1), -Px(1)), Cap, Px(3));
        DrawText(g, key, keyFont, cap, ForeColor, Line | TextFormatFlags.HorizontalCenter);
        DrawText(g, label, textFont,
            new Rectangle(cap.Right + Px(8), y, Px(130), cap.Height), Muted, Line);
    }

    void ReleaseFonts()
    {
        if (textFont != null) textFont.Dispose();
        if (headlineFont != null) headlineFont.Dispose();
        if (valueFont != null) valueFont.Dispose();
        if (keyFont != null) keyFont.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ReleaseFonts();
        base.Dispose(disposing);
    }
}
