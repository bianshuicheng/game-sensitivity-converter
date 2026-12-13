using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

public sealed partial class Converter
{
    readonly CanvasPanel shell=new CanvasPanel(), header=new CanvasPanel(), bottom=new CanvasPanel(),
        viewport=new CanvasPanel(), convert=new CanvasPanel(), library=new CanvasPanel();
    readonly HistoryPage history=new HistoryPage();
    readonly Surface from=new Surface(), to=new Surface(), equations=new Surface(), editor=new Surface();
    readonly ActivityCard activity=new ActivityCard();
    readonly ResultBand resultBand=new ResultBand();
    readonly ToolTip tips=new ToolTip{ShowAlways=true};
    readonly Timer notice=new Timer{Interval=7500};
    readonly UiButton[] nav=new UiButton[3];
    readonly Dictionary<int,Font> typefaces=new Dictionary<int,Font>();
    readonly Dictionary<Control,FieldBox> fields=new Dictionary<Control,FieldBox>();
    readonly List<Action> positions=new List<Action>();
    Panel[] pages;
    Label ratio, rule, values, note, path, heading;
    float zoom=1;
    int pageIndex=-1, bodyWidth, bodyHeight, appWidth, gutter, gap, leftWidth, rightWidth, blockHeight, bandHeight, formWidth, actionWidth;
    bool ready, layingOut;

    Font Face(int px, bool bold=false)
    {
        int key=(int)Math.Round(px*zoom*100)*(bold?-1:1);
        Font f;
        if(!typefaces.TryGetValue(key,out f))
            typefaces.Add(key,f=Design.FontPx(px*zoom,bold));
        return f;
    }
    int Px(int value){return (int)Math.Round(value*zoom);}
    void At(Control c,int x,int y,int width,int height,int size=14,bool bold=false)
    {
        var field=c as FieldBox;
        var card=c as Surface;
        var btn=c as UiButton;
        if(btn!=null)btn.Zoom=zoom;
        if(card!=null)card.Zoom=zoom;
        c.Font=Face(size,bold);
        c.SetBounds(Px(x),Px(y),Px(width),Px(height));
        if(field!=null)field.Fit(zoom);
    }
    T Add<T>(Control parent,T c) where T:Control
    {
        c.TabIndex=parent.Controls.Count;
        parent.Controls.Add(c);
        return c;
    }
    Label Words(Control parent,string text,Color color)
    {
        return Add(parent,new Label{Text=text,UseMnemonic=false,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,ForeColor=color});
    }
    UiButton ButtonFor(Control parent,string name,string glyph,Action action,bool primary=false)
    {
        return Add(parent,new UiButton(name,action,primary){Glyph=glyph});
    }
    void Input(Control parent, Control input, string label)
    {
        input.AccessibleName=label;
        fields.Add(input,Add(parent,new FieldBox(input)));
    }
    void CreateWorkspace()
    {
        Text="鼠标灵敏度转换 · 0.3";
        Font=Face(14); ForeColor=Design.Ink; BackColor=Design.Canvas;
        AutoScaleMode=AutoScaleMode.None;
        StartPosition=FormStartPosition.CenterScreen;
        DoubleBuffered=true;
        Add(this,shell).Dock=DockStyle.Fill;
        Add(shell,header).BackColor=Color.White;
        header.Paint+=delegate(object sender,PaintEventArgs e){
            using(var pen=new Pen(Design.Line))e.Graphics.DrawLine(pen,0,header.Height-1,header.Width,header.Height-1);
        };
        var brand=Add(header,new Badge("brand"));
        var name=Words(header,"鼠标灵敏度转换",Design.Ink);
        var version=Words(header,"v0.3",Design.Hint);
        positions.Add(delegate {
            At(brand,gutter,15,38,38);
            At(name,gutter+49,12,157,44,20,true);
            At(version,gutter+205,16,56,39,13);
        });
        pages=new Panel[]{convert,library,history};
        var titles=new[]{"灵敏度换算","游戏实测","游戏记录"};
        var glyphs=new[]{"swap","measure","history"};
        for(int i=0;i<3;i++)
        {
            int index=i;
            var item=nav[i]=ButtonFor(header,titles[i],glyphs[i],delegate{SelectPage(index);});
            item.Navigation=true;
            positions.Add(delegate {
                int step=appWidth<820?120:137;
                At(item,appWidth-gutter-(3-index)*step,14,step-5,40,14,item.Selected);
            });
        }
        Add(shell,viewport).AutoScroll=true;
        foreach(Panel panel in pages)Add(viewport,panel).Visible=false;
        MakeConversionPage();
        MakeLibraryPage();
        MakeFooter();
        ConnectEditor();
        history.UseRequested+=UseProfile;
        history.EditRequested+=delegate(GameProfile p){
            if(pending!=null)return;
            measureFor=-1;
            FillEditor(p);
            SelectPage(1);
            status.Text="已载入记录，复测成功后会更新原记录。";
        };
        shell.Resize+=delegate{Arrange();};
    }

    void MakeFooter()
    {
        Add(shell,bottom);
        path=Words(bottom,"配置文件    "+store.FilePath,Design.Hint);
        tips.SetToolTip(path,store.FilePath);
        Add(bottom,footer);
        footer.AutoEllipsis=true;footer.TextAlign=ContentAlignment.MiddleLeft;
        footer.UseMnemonic=false;footer.ForeColor=Design.Accent;footer.Visible=false;
        footer.TextChanged+=delegate{
            notice.Stop();
            bool has=footer.Text.Length>0;
            footer.Visible=has;
            path.Visible=!has;
            if(has)notice.Start();
        };
        notice.Tick+=delegate{notice.Stop();footer.Text="";};
        var open=ButtonFor(bottom,"打开目录","folder",OpenFolder);
        open.Link=true;
        tips.SetToolTip(open,store.FilePath);
        positions.Add(delegate{
            At(path,gutter+1,0,appWidth-2*gutter-128,43,12);
            At(footer,gutter+1,0,appWidth-2*gutter-128,43,13);
            At(open,appWidth-gutter-110,4,110,34,13);
        });
    }
    void SelectPage(int index)
    {
        if(pending!=null && index!=1)return;
        for(int i=0;i<3;i++){
            nav[i].Selected=i==index;
            nav[i].Invalidate();
            if(i!=index)pages[i].Visible=false;
        }
        pageIndex=index;
        viewport.AutoScrollPosition=Point.Empty;
        pages[index].Visible=true;
        Arrange();
    }
    protected override bool ProcessCmdKey(ref Message m,Keys keys)
    {
        if(keys==(Keys.Control|Keys.F) && pending==null)
        {
            SelectPage(2);
            history.FocusSearch();
            return true;
        }
        if(keys==(Keys.Control|Keys.Tab)||keys==(Keys.Control|Keys.Shift|Keys.Tab))
        {
            SelectPage((pageIndex+((keys&Keys.Shift)!=0?2:1))%3);
            return true;
        }
        return base.ProcessCmdKey(ref m,keys);
    }
    void StartLayout()
    {
        using(var g=CreateGraphics())zoom=Math.Max(1f,g.DpiX/96f);
        var area=Screen.FromControl(this).WorkingArea;
        MinimumSize=new Size(Math.Min(Px(710),area.Width),Math.Min(Px(500),area.Height));
        ClientSize=new Size(Math.Min(Px(948),area.Width-Px(40)),Math.Min(Px(682),area.Height-Px(54)));
        ready=true;
        Arrange();
    }
    void ChangeDpi(int dpi)
    {
        if(!ready||dpi<96||dpi>768)return;
        zoom=dpi/96f;
        MinimumSize=new Size(Px(710),Px(500));
        Arrange();
    }
    void Arrange()
    {
        if(!ready || layingOut || shell.ClientSize.Width<=0 || WindowState==FormWindowState.Minimized)return;
        layingOut=true;
        shell.SuspendLayout();
        try
        {
            int w=shell.ClientSize.Width,h=shell.ClientSize.Height;
            appWidth=(int)(w/zoom);
            gutter=Math.Max(appWidth<815?16:26,(appWidth-1110)/2);
            header.SetBounds(0,0,w,Px(68));
            bottom.SetBounds(0,h-Px(44),w,Px(44));
            viewport.SetBounds(0,Px(68),w,Math.Max(20,h-Px(112)));
            int available=(int)(viewport.Height/zoom);
            int margin=available<550?12:22;
            bool scrollY=available<485+margin;
            int usable=appWidth-(scrollY?20:0);
            int minimum=pageIndex==2?720:650;
            bodyWidth=Math.Max(minimum,usable-2*gutter);
            bodyHeight=Math.Max(485,Math.Min(700,available-margin-(usable<minimum+2*gutter?20:0)));
            viewport.AutoScrollMinSize=new Size(Px(bodyWidth+gutter*2),Px(bodyHeight+margin));
            var pos=viewport.AutoScrollPosition;
            foreach(Panel page in pages)page.SetBounds(Px(gutter)+pos.X,Px(margin)+pos.Y,Px(bodyWidth),Px(bodyHeight));
            gap=bodyHeight<520?12:17;
            int middle=bodyWidth<820?46:56;
            leftWidth=(bodyWidth-middle)/2;rightWidth=bodyWidth-leftWidth-middle;
            blockHeight=215+(bodyHeight-485)/3;
            bandHeight=95+(bodyHeight-485)/5;
            actionWidth=Math.Max(251,bodyWidth*34/100);
            formWidth=bodyWidth-actionWidth-gap;
            resultBand.Zoom=zoom;
            foreach(Action position in positions)position();
            if(pageIndex==2)history.ArrangePage(zoom);
        }
        finally{shell.ResumeLayout();layingOut=false;}
    }
    void DisposeDesign()
    {
        ready=false;notice.Dispose();tips.Dispose();
        foreach(var font in typefaces.Values)font.Dispose();
        typefaces.Clear();
    }
}
