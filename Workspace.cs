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
    Label ratio, note, path, heading, writeHint;
    readonly FormulaView formulaView=new FormulaView();
    float zoom=1;
    int pageIndex=-1, bodyWidth, bodyHeight, appWidth, gutter, gap, leftWidth, rightWidth, blockHeight, bandHeight, formWidth, actionWidth;
    bool ready, layingOut, compact;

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
        Text="鼠标灵敏度转换 · "+Release;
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
        updateButton=ButtonFor(header,"","refresh",ManualUpdateCheck);
        updateButton.Link=true;
        promptTimer.Tick+=delegate{TryPromptUpdate();};
        positions.Add(delegate {
            int shift=compact?5:0;
            At(brand,gutter,15-shift,38,38);
            At(name,gutter+49,12-shift,157,44,20,true);
            int free=appWidth-2*gutter-3*(appWidth<820?120:137)-210;
            At(updateButton,gutter+205,17-shift,Math.Max(1,Math.Min(145,free)),34,13);
            RefreshUpdateButton();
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
                At(item,appWidth-gutter-(3-index)*step,compact?9:14,step-5,40,appWidth<820?14:15,item.Selected);
            });
        }
        Add(shell,viewport).AutoScroll=true;
        foreach(Panel panel in pages)Add(viewport,panel).Visible=false;
        MakeConversionPage();
        MakeLibraryPage();
        MakeQuickPanel();
        MakeFooter();
        SetupPicker();
        ConnectEditor();
        history.UseRequested+=UseProfile;
        history.DeleteRequested+=RequestDelete;
        history.SelectionChanged+=CancelDelete;
        history.EditRequested+=delegate(GameProfile p){
            if(pending!=null)return;
            measureFor=-1;
            FillEditor(p);
            SelectPage(1);
            status.Text="已载入记录。请核对游戏设置，再选择测量方式。";
        };
        shell.Resize+=delegate{ClosePicker();Arrange();};
    }

    void SelectPage(int index)
    {
        if(pending!=null)return;
        ClosePicker();
        if(index!=0)CloseQuick();
        CancelDelete();
        if(pageIndex==1 && index!=1 && measureFor>=0)
        {
            measureFor=-1;
            status.Text="核对左侧设置，选择一种测量方式。";
        }
        viewport.SuspendLayout();
        try
        {
            pageIndex=index;
            UpdateFooter();
            viewport.AutoScrollPosition=Point.Empty;
            for(int i=0;i<pages.Length;i++)
            {
                nav[i].Selected=i==index;
                nav[i].Invalidate();
            }
            // Size the incoming page at the current DPI before making it visible.
            Arrange();
            pages[index].Visible=true;
            for(int i=0;i<pages.Length;i++)
                if(i!=index)pages[i].Visible=false;
        }
        finally{viewport.ResumeLayout(true);}
        pages[index].Invalidate(true);
    }
    protected override bool ProcessCmdKey(ref Message m,Keys keys)
    {
        if(HandlePickerKey(keys))return true;
        if(keys==Keys.Escape && deleting!=null)
        {
            CancelDelete();
            return true;
        }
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
        // CreateGraphics can create the handle and center the form at the
        // default size. Center once more using the final non-client bounds.
        StartPosition=FormStartPosition.Manual;
        Size=new Size(Math.Min(Width,area.Width),Math.Min(Height,area.Height));
        Location=new Point(area.X+(area.Width-Width)/2,area.Y+(area.Height-Height)/2);
        ready=true;
        Arrange();
    }
    void ChangeDpi(int dpi)
    {
        if(!ready||dpi<96||dpi>768)return;
        ClosePicker();
        zoom=dpi/96f;
        var area=Screen.FromControl(this).WorkingArea;
        MinimumSize=new Size(Math.Min(Px(710),area.Width),Math.Min(Px(500),area.Height));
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
            compact=h<Px(610);
            int headerHeight=Px(compact?58:68);
            header.SetBounds(0,0,w,headerHeight);
            bottom.SetBounds(0,h-Px(44),w,Px(44));
            viewport.SetBounds(0,headerHeight,w,Math.Max(20,h-headerHeight-Px(44)));
            int available=(int)(viewport.Height/zoom);
            int margin=compact?8:available<550?12:22;
            bool scrollY=available<410+margin;
            int usable=appWidth-(scrollY?20:0);
            int minimum=650;
            bodyWidth=Math.Max(minimum,usable-2*gutter);
            bodyHeight=Math.Max(410,Math.Min(700,available-margin-(usable<minimum+2*gutter?20:0)));
            viewport.AutoScrollMinSize=new Size(Px(bodyWidth+gutter*2),Px(bodyHeight+margin));
            var pos=viewport.AutoScrollPosition;
            foreach(Panel page in pages)page.SetBounds(Px(gutter)+pos.X,Px(margin)+pos.Y,Px(bodyWidth),Px(bodyHeight));
            gap=compact?9:bodyHeight<520?12:17;
            int middle=bodyWidth<820?46:56;
            leftWidth=(bodyWidth-middle)/2;rightWidth=bodyWidth-leftWidth-middle;
            blockHeight=compact?191+(bodyHeight-410)/4:215+(bodyHeight-485)/3;
            bandHeight=compact?77+(bodyHeight-410)/5:95+(bodyHeight-485)/5;
            actionWidth=Math.Max(251,bodyWidth*34/100);
            formWidth=bodyWidth-actionWidth-gap;
            resultBand.Zoom=zoom;
            formulaView.Zoom=zoom;
            foreach(Action position in positions)position();
            if(pageIndex==2)history.ArrangePage(zoom);
        }
        finally{shell.ResumeLayout();layingOut=false;}
    }
    void DisposeDesign()
    {
        ClosePicker();
        ready=false;notice.Dispose();tips.Dispose();
        foreach(var font in typefaces.Values)font.Dispose();
        typefaces.Clear();
    }
}
