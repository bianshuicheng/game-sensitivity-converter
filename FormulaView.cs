using System;
using System.Drawing;
using System.Windows.Forms;

// Keep the two ratios visually separate. The same values are available as
// linear text through accessibility, the tooltip and the copy button.
internal sealed class FormulaView : Control
{
    internal float Zoom=1;
    string initial, targetProduct, sourceProduct, fromDpi, toDpi, answer;
    string message;

    internal FormulaView()
    {
        DoubleBuffered=true;
        ResizeRedraw=true;
        BackColor=Color.White;
        AccessibleRole=AccessibleRole.StaticText;
    }

    internal void Display(GameProfile a,GameProfile b,decimal value,int first,int second,string result,string explanation)
    {
        AccessibleName=explanation;
        message=a==null || b==null?explanation:null;
        if(message==null)
        {
            initial=Conversion.Format(value);
            targetProduct=b.Counts+" × "+Conversion.Format(b.Sensitivity);
            sourceProduct=a.Counts+" × "+Conversion.Format(a.Sensitivity);
            fromDpi=first.ToString();
            toDpi=second.ToString();
            answer=result;
        }
        Invalidate();
    }

    int S(float value){return (int)Math.Round(value*Zoom);}
    void Number(Graphics g,string text,Rectangle box,Font face,Color color)
    {
        int width=TextRenderer.MeasureText(g,text,face,new Size(8192,512),Design.Left).Width;
        if(width<=box.Width)TextRenderer.DrawText(g,text,face,box,color,Design.Center);
        else using(var small=Design.FontPx(Math.Max(11*Zoom,face.Size*box.Width/width),true,true))
            TextRenderer.DrawText(g,text,small,box,color,Design.Center);
    }

    void Fraction(Graphics g,Rectangle box,string top,string bottom,Font face)
    {
        int y=box.Y+box.Height/2;
        int width=Math.Max(TextRenderer.MeasureText(g,top,face,new Size(8192,512),Design.Left).Width,
                           TextRenderer.MeasureText(g,bottom,face,new Size(8192,512),Design.Left).Width);
        int span=Math.Min(box.Width-S(8),width+S(18)),x=box.X+(box.Width-span)/2;
        using(var line=new Pen(Design.Hint,Zoom))g.DrawLine(line,x,y,x+span,y);
        Number(g,top,new Rectangle(box.Left,box.Top,box.Width,y-box.Top),face,Design.Ink);
        Number(g,bottom,new Rectangle(box.Left,y+1,box.Width,box.Bottom-y-1),face,Design.Ink);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        Design.Box(g,new RectangleF(0,0,Width-1,Height-1),S(8),Design.Cool,Color.Transparent);
        if(!String.IsNullOrEmpty(message))
        {
            TextRenderer.DrawText(g,message,Font,Rectangle.Inflate(ClientRectangle,-S(12),0),Design.Ink,
                TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            return;
        }
        if(answer==null)return;
        int op=S(26),w=Width-3*op,head=S(22),bottom=Math.Min(S(54),Height-head-S(4));
        int y=(Height-bottom-head)/2;
        int[] edges={0,w*20/100,w*52/100,w*74/100,w};
        string[] headings={"当前灵敏度","游戏系数（目标÷原）","DPI（原÷目标）","目标灵敏度"};
        using(var large=Design.FontPx(S(19),true,true))
        using(var num=Design.FontPx(S(16),true,true))
        using(var sign=Design.FontPx(S(21),true,true))
        for(int i=0;i<4;i++)
        {
            int x=edges[i]+i*op, width=edges[i+1]-edges[i];
            Rectangle box=new Rectangle(x,y+head,width,bottom);
            TextRenderer.DrawText(g,headings[i],Font,new Rectangle(x,y,width,head),Design.Hint,Design.Center);
            if(i>0)TextRenderer.DrawText(g,i==3?"≈":"×",sign,new Rectangle(x-op,box.Y,op,bottom),Design.Hint,Design.Center);
            if(i==0)Number(g,initial,box,large,Design.Ink);
            if(i==1)Fraction(g,box,targetProduct,sourceProduct,num);
            if(i==2)Fraction(g,box,fromDpi,toDpi,num);
            if(i==3)Number(g,answer,box,large,Design.Accent);
        }
    }
}
