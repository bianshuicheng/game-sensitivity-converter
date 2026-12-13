using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal class CanvasPanel : Panel
{
    public CanvasPanel(){DoubleBuffered=true;ResizeRedraw=true;BackColor=Design.Canvas;}
}
internal sealed class ResultBand : CanvasPanel
{
    public float Zoom=1;
    public string Caption, Number="—", Distance="—";
    public ResultBand(){BackColor=Color.FromArgb(15,63,70);}
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if(Width<4 || Height<4)return;
        var g=e.Graphics;
        var state=g.Save();
        float z=Zoom, w=Width/z,h=Height/z;
        g.Clear(Design.Canvas);
        g.ScaleTransform(z,z);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var r=Design.Rounded(new RectangleF(0,0,w-1,h-1),13))
        using(var bg=new LinearGradientBrush(new RectangleF(0,0,w,h),Color.FromArgb(16,44,59),Color.FromArgb(8,94,91),8f))
        {
            g.FillPath(bg,r);
            g.SetClip(r);
            float cx=w-82,cy=h+31;
            using(var fine=new Pen(Color.FromArgb(30,165,249,224),1))
            using(var bold=new Pen(Color.FromArgb(52,165,249,224),1.2f))
            {
                for(int i=0;i<4;i++){
                    int radius=79+i*27;
                    g.DrawEllipse(fine,cx-radius,cy-radius,radius*2,radius*2);
                }
                for(int i=0;i<60;i++){
                    double a=(194+i*2)*Math.PI/180;
                    float cos=(float)Math.Cos(a),sin=(float)Math.Sin(a);
                    float start=i%5==0?135:141;
                    g.DrawLine(i%5==0?bold:fine,cx+start*cos,cy+start*sin,cx+151*cos,cy+151*sin);
                }
                g.DrawLine(bold,w*.433f,h*.26f,w*.433f,h*.74f);
            }
        }
        g.Restore(state);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g=e.Graphics;
        int left=(int)(25*Zoom),mid=(int)(Width*.433f);
        var mint=Color.FromArgb(133,249,215);
        var sub=Color.FromArgb(210,234,235);
        int y=(int)((Height-68*Zoom)*.5f);
        using(var label=Design.FontPx(14*Zoom))
        using(var large=Design.FontPx(32*Zoom,true,true))
        using(var medium=Design.FontPx(24*Zoom,true,true))
        using(var compact=Design.FontPx(18*Zoom,true,true))
        {
            TextRenderer.DrawText(g,Caption,label,new Rectangle(left,y,mid-left,(int)(22*Zoom)),sub,Design.Left);
            TextRenderer.DrawText(g,"鼠标移动距离 / 360°",label,new Rectangle(mid+left,y,Width/3,(int)(22*Zoom)),sub,Design.Left);
            var valueRect=new Rectangle(left,y+(int)(22*Zoom),mid-2*left,(int)(45*Zoom));
            Size bounds=new Size(8192,512);
            var font=TextRenderer.MeasureText(g,Number,large,bounds,Design.Left).Width>valueRect.Width?medium:large;
            if(TextRenderer.MeasureText(g,Number,font,bounds,Design.Left).Width>valueRect.Width)font=compact;
            TextRenderer.DrawText(g,Number,font,valueRect,mint,Design.Left);
            int dWidth=Width-mid-(int)(184*Zoom);
            var distFont=TextRenderer.MeasureText(g,Distance,medium,bounds,Design.Left).Width>dWidth?compact:medium;
            TextRenderer.DrawText(g,Distance,distFont,new Rectangle(mid+left,valueRect.Y,dWidth,valueRect.Height),Color.White,Design.Left);
        }
    }
}
internal sealed class ActivityCard : Surface
{
    public bool Active;
    public int Split;
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g=e.Graphics;
        float z=Zoom;
        int left=(int)(23*z),right=Width-left, h=Height-Split, gap=Math.Max(24,(int)((h-54*z)/4));
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var p=new Pen(Design.Line))g.DrawLine(p,left,Split,right,Split);
        using(var head=Design.FontPx(14*z,true))
        using(var small=Design.FontPx(13*z))
        using(var key=Design.FontPx(13*z,true,true))
        {
            TextRenderer.DrawText(g,"快捷键",head,new Rectangle(left,Split+(int)(7*z),Width-left,(int)(32*z)),Design.Ink,Design.Left);
            string[] keys={"F8","F6 / F7","F9","F10"};
            string[] descriptions={"开始自动测量","手动左转 / 右转","保存手动测量","取消测量"};
            for(int i=0;i<4;i++)
            {
                int y=Split+(int)(40*z)+gap*i, height=(int)(23*z), width=(int)((i==1?66:43)*z);
                var rect=new Rectangle(right-width,y+(gap-height)/2,width,height);
                Design.Box(g,rect,5*z,i==3 && Active?Color.FromArgb(255,238,232):Design.Cool,Design.Line);
                TextRenderer.DrawText(g,keys[i],key,rect,Design.Ink,Design.Center);
                TextRenderer.DrawText(g,descriptions[i],small,new Rectangle(left,y,rect.Left-left-5,gap),Design.Hint,Design.Left);
            }
        }
    }
}
internal sealed class Badge : Control
{
    readonly string glyph;
    public Badge(string glyph){this.glyph=glyph;SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);}
    protected override void OnPaint(PaintEventArgs e)
    {
        var box=new RectangleF(0,0,Width-1,Height-1);
        if(glyph=="brand")Design.Mark(e.Graphics,box);
        else
        {
            Design.Box(e.Graphics,box,Width*.25f,Design.Pale,Color.Transparent);
            Design.Glyph(e.Graphics,glyph,Design.Accent,Width*.18f,Height*.18f,Width*.64f);
        }
    }
}
