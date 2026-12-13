using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal static class Design
{
    public static readonly Color Canvas = Color.FromArgb(244,247,250), Ink = Color.FromArgb(22,42,56),
        Hint = Color.FromArgb(72,93,110), Accent = Color.FromArgb(6,118,106), Pale = Color.FromArgb(227,246,241),
        Danger = Color.FromArgb(173,48,53),
        Line = Color.FromArgb(222,230,236), Cool = Color.FromArgb(242,247,249);
    public const TextFormatFlags Left = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
        TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
    public const TextFormatFlags Center = Left | TextFormatFlags.HorizontalCenter;
    public static Font FontPx(float n, bool bold=false, bool digits=false)
    {
        return new Font(digits ? "Segoe UI" : "Microsoft YaHei UI", n, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
    }
    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        float d = Math.Min(Math.Min(r.Width, r.Height), 2 * radius);
        var path = new GraphicsPath();
        if (d < 1) { path.AddRectangle(r);return path; }
        path.AddArc(r.X,r.Y,d,d,180,90);
        path.AddArc(r.Right-d,r.Y,d,d,270,90);
        path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);
        path.AddArc(r.X,r.Bottom-d,d,d,90,90);
        path.CloseFigure();
        return path;
    }
    public static void Box(Graphics g, RectangleF r, float radius, Color fill, Color edge, float weight=1f)
    {
        if(r.Width<2 || r.Height<2) return;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var path=Rounded(r,radius))
        {
            using(var b=new SolidBrush(fill)) g.FillPath(b,path);
            if(edge.A>0) using(var p=new Pen(edge,weight)) g.DrawPath(p,path);
        }
    }

    // Line icons share a 24-unit grid so their strokes scale with the UI.
    public static void Glyph(Graphics g, string id, Color color, float x, float y, float size)
    {
        if(String.IsNullOrEmpty(id))return;
        var save=g.Save();
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TranslateTransform(x,y); g.ScaleTransform(size/24f,size/24f);
        using(var p=new Pen(color,1.85f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
        using(var b=new SolidBrush(color))
        {
            switch(id)
            {
                case "refresh":
                    g.DrawArc(p,4,4,16,16,15,286);
                    g.DrawLines(p,new[]{new Point(15,3),new Point(20,8),new Point(20,2)});break;
                case "swap":
                    g.DrawLines(p,new[]{new Point(3,7),new Point(20,7),new Point(16,3)});
                    g.DrawLines(p,new[]{new Point(21,17),new Point(4,17),new Point(8,21)});break;
                case "history":
                    g.DrawArc(p,3,3,18,18,210,301);g.DrawLines(p,new[]{new Point(2,3),new Point(2,9),new Point(8,9)});
                    g.DrawLines(p,new[]{new Point(12,7),new Point(12,12),new Point(16,14)}); break;
                case "tune":
                    g.DrawLine(p,3,7,6,7);g.DrawLine(p,12,7,21,7);g.DrawEllipse(p,6,4,6,6);
                    g.DrawLine(p,3,17,12,17);g.DrawLine(p,18,17,21,17);g.DrawEllipse(p,12,14,6,6);break;
                case "timer":
                    g.DrawEllipse(p,4,5,16,16);g.DrawLine(p,10,2,14,2);g.DrawLine(p,19,7,21,5);
                    g.DrawLine(p,12,13,15,9); break;
                case "copy":
                    using(var r=Rounded(new RectangleF(8,8,13,13),2))g.DrawPath(p,r);
                    g.DrawLines(p,new[]{new Point(5,16),new Point(3,16),new Point(3,3),new Point(16,3),new Point(16,5)}); break;
                case "trash":
                    g.DrawLine(p,3,6,21,6);
                    g.DrawLines(p,new[]{new Point(6,6),new Point(7,21),new Point(17,21),new Point(18,6)});
                    g.DrawLines(p,new[]{new Point(9,6),new Point(9,3),new Point(15,3),new Point(15,6)});
                    g.DrawLine(p,10,10,10,17);g.DrawLine(p,14,10,14,17);break;
                case "undo":
                    g.DrawLines(p,new[]{new Point(8,4),new Point(3,9),new Point(8,14)});
                    g.DrawLine(p,3,9,15,9);g.DrawArc(p,10,9,10,10,-90,180);g.DrawLine(p,15,19,10,19);break;
                case "plus":
                    g.DrawLine(p,4,12,20,12);g.DrawLine(p,12,4,12,20);break;
                case "play":g.FillPolygon(b,new[]{new Point(6,3),new Point(21,12),new Point(6,21)});break;
                case "stop":g.FillRectangle(b,5,5,14,14);break;
                case "folder":
                    g.DrawPolygon(p,new[]{new Point(2,5),new Point(10,5),new Point(12,7),new Point(22,7),new Point(22,20),new Point(2,20)});
                    g.DrawLine(p,2,10,22,10);break;
                case "chevron":g.DrawLines(p,new[]{new Point(6,10),new Point(12,16),new Point(18,10)});break;
                case "up":g.DrawLines(p,new[]{new Point(6,14),new Point(12,8),new Point(18,14)});break;
                case "go":g.DrawLines(p,new[]{new Point(9,6),new Point(15,12),new Point(9,18)});break;
                case "info":g.DrawEllipse(p,3,3,18,18);g.DrawLine(p,12,11,12,16);g.FillEllipse(b,10.8f,6.8f,2.4f,2.4f);break;
                case "mouse":
                    using(var r=Rounded(new RectangleF(5,1.5f,14,21),7))g.DrawPath(p,r);
                    g.DrawLine(p,12,6,12,10);break;
                case "measure":
                    g.DrawArc(p,2,3,20,20,140,260);g.DrawLine(p,12,13,17,8);g.FillEllipse(b,10,11,4,4);
                    g.DrawLine(p,12,3,12,5);g.DrawLine(p,3,12,5,12);g.DrawLine(p,19,12,21,12);break;
                case "file":
                    g.DrawPolygon(p,new[]{new Point(5,2),new Point(14,2),new Point(19,7),new Point(19,22),new Point(5,22)});
                    g.DrawLine(p,9,12,15,12);g.DrawLine(p,9,16,14,16);break;
                case "arrow":g.DrawLine(p,4,12,20,12);g.DrawLines(p,new[]{new Point(14,6),new Point(20,12),new Point(14,18)});break;
            }
        }
        g.Restore(save);
    }

    public static void Mark(Graphics g, RectangleF r)
    {
        Box(g,r,r.Width*.29f,Accent,Color.Transparent);
        Glyph(g,"mouse",Color.White,r.X+r.Width*.16f,r.Y+r.Width*.16f,r.Width*.68f);
    }
}

internal class Surface : Panel
{
    float zoom=1;
    public float Zoom {get{return zoom;}set{zoom=value;Invalidate();}}
    public Color Edge=Design.Line;
    public int Radius=12;
    public Surface()
    {
        DoubleBuffered=true;ResizeRedraw=true;BackColor=Color.White;
    }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        Graphics g=e.Graphics;
        g.Clear(Parent==null?Design.Canvas:Parent.BackColor);
        Design.Box(g,new RectangleF(.6f,.6f,Width-1.3f,Height-1.3f),Radius*Zoom,BackColor,Edge,Math.Max(1,Zoom*.8f));
    }
}

internal class UiButton : Button
{
    float zoom=1;
    public float Zoom {get{return zoom;}set{zoom=value;Invalidate();}}
    public string Glyph;
    public bool Primary, Link, Navigation, Selected, Inverted, Danger;
    public int Radius=8;
    bool hovered,down;
    public UiButton(string label, Action action, bool primary)
    {
        Text=label;Primary=primary;
        if(action!=null) Click+=delegate{action();};
        FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0;
        SetStyle(ControlStyles.UserPaint|ControlStyles.Opaque|ControlStyles.AllPaintingInWmPaint|
            ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        Cursor=Cursors.Hand;
    }
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hovered=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hovered=false;down=false;Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);down=true;Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);down=false;Invalidate();}
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        // ButtonBase paints as an opaque control. A transparent brush cannot
        // erase glyphs left by another button in the shared WinForms buffer.
        g.Clear(Parent==null?Design.Canvas:Parent.BackColor);
        if(Width<2 || Height<2)return;
        if(Parent is ResultBand)
        {
            // The corners of the copy button sit over a gradient, not a solid fill.
            var state=g.Save();
            try
            {
                g.TranslateTransform(-Left,-Top);
                using(var background=new PaintEventArgs(g,Bounds))
                    InvokePaintBackground(Parent,background);
            }
            finally{g.Restore(state);}
        }
        bool hot=Enabled&&hovered;
        Color fill=Color.White, edge=Color.FromArgb(206,219,225), ink=Design.Ink;
        if(Navigation || Link)
        {
            edge=Color.Transparent;fill=Selected?Design.Pale:hot?Design.Cool:Color.Transparent;
            ink=Selected || Link || hot ? Design.Accent:Design.Hint;
        }
        else if(Primary)
        {
            edge=Color.Transparent;ink=Color.White;
            fill=Danger?Design.Danger:down?Color.FromArgb(0,85,75):hot?Color.FromArgb(8,108,96):Design.Accent;
        }
        else if(Danger)
        {
            ink=Design.Danger;edge=hot?ink:Color.FromArgb(239,200,201);
            fill=hot?Color.FromArgb(255,232,233):Color.FromArgb(255,248,248);
        }
        else if(Inverted)
        {
            ink=Color.FromArgb(9,83,78);edge=Color.Transparent;fill=hot?Design.Pale:Color.White;
        }
        else if(hot)
        {
            fill=down?Design.Pale:Color.FromArgb(244,251,250);edge=Design.Accent;ink=Design.Accent;
        }
        if(!Enabled)
        {
            ink=Color.FromArgb(141,156,167);
            fill=Navigation || Link?Color.Transparent:Color.FromArgb(240,244,247);edge=Color.Transparent;
        }
        if(Focused&&ShowFocusCues) edge=Primary?Color.FromArgb(102,228,202):Design.Accent;
        float w=Math.Max(1,Zoom*.85f);
        Design.Box(g,new RectangleF(w,w,Width-2*w-0.4f,Height-2*w-0.4f),Radius*Zoom,fill,edge,Focused&&ShowFocusCues?2*w:w);
        int icon=String.IsNullOrEmpty(Glyph)?0:(int)Math.Round(18*Zoom);
        int space=icon>0 && Text.Length>0 ? (int)(7*Zoom):0;
        int textWidth=Text.Length==0?0:TextRenderer.MeasureText(g,Text,Font,new Size(4096,256),Design.Left).Width;
        int start=Math.Max(0,(Width-icon-space-textWidth)/2);
        if(icon>0)Design.Glyph(g,Glyph,ink,start,(Height-icon)*.5f,icon);
        int left=icon==0?0:start+icon+space;
        if(Text.Length>0)TextRenderer.DrawText(g,Text,Font,new Rectangle(left,0,Math.Max(0,Width-left),Height),ink,icon==0?Design.Center:Design.Left);
    }
}

// Keep native keyboard selection, drop-down and IME support. The shared
// rounded surround provides padding and the same focus treatment for edits.
internal sealed class UiCombo : ComboBox
{
    public string EmptyText="选择游戏记录";
    public UiCombo()
    {
        DropDownStyle=ComboBoxStyle.DropDownList;
        DrawMode=DrawMode.OwnerDrawFixed;
        ItemHeight=Font.Height+2;
        FlatStyle=FlatStyle.Flat;
        SetStyle(ControlStyles.UserPaint|ControlStyles.ResizeRedraw|ControlStyles.OptimizedDoubleBuffer,true);
    }
    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        ItemHeight=Font.Height+2;
    }
    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        e.DrawBackground();
        if(e.Index>=0 && e.Index<Items.Count)
            TextRenderer.DrawText(e.Graphics,GetItemText(Items[e.Index]),Font,
                Rectangle.Inflate(e.Bounds,-4,0),e.ForeColor,Design.Left);
        e.DrawFocusRectangle();
    }
    protected override void OnSelectedIndexChanged(EventArgs e){base.OnSelectedIndexChanged(e);Invalidate();}
    protected override void OnDropDown(EventArgs e)
    {
        int limit=Screen.FromControl(this).WorkingArea.Width-32;
        int width=Width;
        foreach(object item in Items)
        {
            int needed=TextRenderer.MeasureText(GetItemText(item),Font,new Size(8192,512),Design.Left).Width;
            width=Math.Max(width,needed+SystemInformation.VerticalScrollBarWidth+Font.Height);
            if(width>=limit)break;
        }
        DropDownWidth=Math.Min(limit,Math.Max(Width+2*Font.Height,width));
        base.OnDropDown(e);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        TextRenderer.DrawText(e.Graphics,SelectedIndex<0?EmptyText:Text,Font,ClientRectangle,
           SelectedIndex<0||!Enabled?Design.Hint:Design.Ink,Design.Left);
    }
}
internal sealed class FieldBox : Panel
{
    readonly Control input;
    readonly Panel clip;
    readonly ComboBox combo;
    readonly UiButton arrow;
    float z=1;
    bool fitting;
    bool invalid;
    public bool Invalid
    {
        get{return invalid;}
        set{if(invalid!=value){invalid=value;Invalidate();}}
    }
    public FieldBox(Control input)
    {
        this.input=input;
        DoubleBuffered=true; ResizeRedraw=true;BackColor=Color.White;
        clip=new Panel {BackColor=Color.White};
        Controls.Add(clip);clip.Controls.Add(input);
        combo=input as ComboBox;
        var edit=input as TextBox;
        if(edit!=null){edit.BorderStyle=BorderStyle.None;edit.AutoSize=false;}
        var name=input as GameNameBox;
        if(name!=null)
        {
            arrow=new UiButton("",name.Toggle,false){Link=true,Glyph="chevron",
                AccessibleName="展开"+name.AccessibleName+"记录",Cursor=Cursors.Hand};
            Controls.Add(arrow);
            arrow.GotFocus+=delegate{Invalidate();};
            arrow.LostFocus+=delegate{Invalidate();};
        }
        if(combo!=null)
        {
            combo.FlatStyle=FlatStyle.Flat;
            combo.MaxDropDownItems=10;
            combo.DropDown+=delegate{Invalidate();};
            combo.DropDownClosed+=delegate{Invalidate();};
            combo.HandleCreated+=delegate{Fit(z);};
            combo.FontChanged+=delegate{Fit(z);};
            combo.VisibleChanged+=delegate{if(combo.Visible)Fit(z);};
        }
        input.ForeColor=Design.Ink;
        input.GotFocus+=delegate{Invalidate();};
        input.LostFocus+=delegate{Invalidate();};
        input.EnabledChanged+=delegate{Invalidate();};
        Cursor=combo!=null?Cursors.Hand:Cursors.IBeam;
        clip.Cursor=Cursor;
        clip.MouseDown+=Open;
        MouseDown+=Open;
    }
    public void ExpandArrow(bool expanded)
    {
        arrow.Selected=expanded;
        arrow.Glyph=expanded?"up":"chevron";
        arrow.AccessibleName=(expanded?"收起":"展开")+input.AccessibleName+"记录";
        arrow.Invalidate();
        Invalidate();
    }
    void Open(object sender, MouseEventArgs e)
    {
        if(input.Enabled && e.Button==MouseButtons.Left)
        {
            input.Focus();
            if(combo!=null)combo.DroppedDown=!combo.DroppedDown;
        }
    }
    public void Fit(float zoom)
    {
        z=zoom;
        if(fitting)return;
        fitting=true;
        try{FitInput();}
        finally{fitting=false;}
    }
    void FitInput()
    {
        int left=(int)(12*z),right=arrow!=null?(int)(51*z):combo==null?left:(int)(34*z);
        if(arrow!=null)
        {
            int inset=(int)Math.Round(4*z);
            arrow.Zoom=z;
            arrow.SetBounds(Width-(int)Math.Round(39*z),inset,(int)Math.Round(35*z),Math.Max(1,Height-2*inset));
        }
        int inner=Math.Max(5,Width-left-right);
        // Before handle creation ComboBox.Height can still refer to the
        // system font. Measure at the current DPI before clipping the frame.
        int h=combo==null?Math.Max(input.Font.Height+2,((TextBox)input).PreferredHeight):
            Math.Max(combo.Font.Height,combo.PreferredHeight);
        if(combo!=null && !(combo is UiCombo))
        {
            int trim=Math.Min(Math.Max(2,(int)(2*z)),Math.Max(0,(h-combo.Font.Height)/2));
            combo.SetBounds(-trim,-trim,inner+(int)(46*z),h);
            clip.SetBounds(left,(Height-combo.Height)/2+trim,inner,Math.Max(combo.Font.Height,combo.Height-2*trim));
            if(combo.IsHandleCreated && !combo.ContainsFocus && combo.SelectionLength>0)
                combo.SelectionLength=0;
        }
        else
        {
            input.SetBounds(0,0,inner,h);
            clip.SetBounds(left,(Height-input.Height)/2,inner,input.Height);
        }
        if(combo!=null)combo.DropDownWidth=Math.Max(Width,(int)(combo is UiCombo?252*z:120*z));
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        g.Clear(Parent==null?Color.White:Parent.BackColor);
        bool active=input.Focused||(combo!=null&&combo.DroppedDown)||(arrow!=null&&(arrow.Selected||arrow.Focused));
        Design.Box(g,new RectangleF(1,1,Width-2.4f,Height-2.4f),8*z,Color.White,
            invalid?Design.Danger:active?Design.Accent:Color.FromArgb(205,218,226),
            active||invalid?1.6f*z:Math.Max(1,z*.85f));
        if(combo!=null)Design.Glyph(g,"chevron",Design.Hint,Width-28*z,Height/2f-8*z,16*z);
        if(arrow!=null)
            using(var line=new Pen(Design.Line,Math.Max(1,z)))
                g.DrawLine(line,Width-43*z,10*z,Width-43*z,Height-10*z);
    }
}
