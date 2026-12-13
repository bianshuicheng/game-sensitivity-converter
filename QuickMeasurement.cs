using System;
using System.Drawing;
using System.Windows.Forms;

public sealed partial class Converter
{
    readonly Surface quick=new Surface{Visible=false};
    int quickSide=-1;
    int QuickHeader {get{return compact?116:134;}}
    Label[] quickLabels;
    Control[] quickFields;
    Label quickTitle;
    UiButton quickMore,quickClose;
    Surface measurementTip;
    Badge measurementTipIcon;

    void MakeQuickPanel()
    {
        Add(convert,quick);
        var mark=Add(quick,new Badge("measure"));
        quickTitle=Words(quick,"",Design.Ink);
        quickMore=ButtonFor(quick,"完整设置","tune",delegate{EditFor(quickSide);});
        quickMore.Link=true;
        quickClose=ButtonFor(quick,"返回换算","up",CloseQuick);
        quickClose.Link=true;
        positions.Add(delegate{
            if(quickSide<0)return;
            int top=QuickHeader+gap,h=bodyHeight-top;
            int pad=bodyWidth<745?16:22, content=bodyWidth-2*pad;
            int col=(content-32)/3;
            int head=h<310?10:16;
            At(quick,0,top,bodyWidth,h);
            At(mark,pad,head+2,30,30);
            At(quickTitle,pad+39,head,134,34,18,true);
            At(writeHint,pad+175,head,157,34,13);
            At(quickMore,bodyWidth-pad-223,head,109,34);
            At(quickClose,bodyWidth-pad-105,head,105,34);
            int first=head+42, actionTop=h-(h<310?56:65);
            bool withHint=h>=340;
            int row=(actionTop-first-(withHint?54:0))/2;
            for(int i=0;i<quickFields.Length;i++)
            {
                int x=pad+(i%3)*(col+16),y=first+(i/3)*row;
                int w=i%3==2?bodyWidth-pad-x:col;
                At(quickLabels[i],x,y,w,24,14);
                At(quickFields[i],x,y+26,w,Math.Min(44,row-32),w<212?14:15);
            }
            measurementTip.Visible=withHint;
            if(withHint)
            {
                At(measurementTip,pad,actionTop-58,content,42);
                At(measurementTipIcon,11,9,24,24);
                At(viewHint,43,1,content-53,40,bodyWidth<740?13:14);
            }
            int right=bodyWidth-pad;
            int btn=bodyWidth<740?110:126;
            At(status,pad,actionTop-6,content-3*btn-34,54,14);
            At(begin,right-btn,actionTop,btn,42);
            At(countdownBegin,right-2*btn-10,actionTop,btn,42);
            At(autoBegin,right-3*btn-20,actionTop,btn,42,14,true);
            At(cancel,right-btn,actionTop,btn,42,14,true);
            if(pending!=null)At(status,pad,actionTop-6,content-btn-18,54,14);
        });
    }

    // Both layouts use the same editor and measurement controls, so the
    // selected mode, key, speed and validation cannot drift between pages.
    void PlaceMeasurementControls(bool inline)
    {
        Control inputs=inline?quick:editor,actions=inline?quick:activity;
        for(int i=0;i<quickFields.Length;i++)
        {
            inputs.Controls.Add(quickLabels[i]);
            inputs.Controls.Add(quickFields[i]);
        }
        inputs.Controls.Add(writeHint);
        inputs.Controls.Add(measurementTip);
        measurementTip.Visible=true;
        actions.Controls.AddRange(new Control[]{status,autoBegin,countdownBegin,begin,cancel});
        writeHint.TextAlign=inline?ContentAlignment.MiddleLeft:ContentAlignment.MiddleRight;
        quick.Visible=inline;
        resultBand.Visible=equations.Visible=swap.Visible=!inline;
        Arrange();
    }

    void LoadSideSettings(int side)
    {
        GameNameBox box=GameBox(side);
        GameProfile p=Selected(box);
        FillEditor(p);
        if(p!=null && quickSide!=side)return;
        if(p==null)
        {
            gameName.Text=box.Text.Trim();
            measuredSetting.Clear();
        }
        if(side==0 && sourceSetting.Text.Trim().Length>0)measuredSetting.Text=sourceSetting.Text.Trim();
        string dpi=(side==0?sourceDpi:targetDpi).Text.Trim();
        if(dpi.Length>0)measuredDpi.Text=dpi;
    }

    void QuickPrompt()
    {
        status.Text=gameName.Text.Trim().Length==0?"先在上方填写游戏名，再核对实测设置。":
            "核对游戏内的灵敏度和 DPI，再选择测量方式。";
    }

    void ShowQuick(int side)
    {
        if(pageIndex!=0 || pending!=null || loadFailed)return;
        ClosePicker();
        if(quickSide!=side)
        {
            bool opening=quickSide<0;
            quickSide=measureFor=side;
            LoadSideSettings(side);
            quickTitle.Text=side==0?"原游戏实测":"目标游戏实测";
            if(opening)PlaceMeasurementControls(true);
            else Arrange();
            Recalculate();
        }
        var name=GameBox(side);
        QuickPrompt();
        if(name.Text.Trim().Length==0)
        {
            name.Focus();
        }
        else
        {
            measuredSetting.Focus();
            measuredSetting.SelectAll();
        }
    }

    void CloseQuick()
    {
        if(quickSide<0 || pending!=null)return;
        ClosePicker();
        quickSide=measureFor=-1;
        PlaceMeasurementControls(false);
        status.Text="核对左侧设置，选择一种测量方式。";
        Recalculate();
    }
}
