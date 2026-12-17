using System;
using System.Drawing;
using System.Windows.Forms;

public sealed partial class Converter
{
    void MakeConversionPage()
    {
        Add(convert,from);
        Add(convert,to);
        swap=ButtonFor(convert,"","swap",SwapGames);
        swap.AccessibleName="对调游戏";
        tips.SetToolTip(swap,"对调原游戏和目标游戏");
        ((UiButton)swap).Radius=22;
        Add(convert,resultBand);
        Add(convert,equations);
        positions.Add(delegate {
            int height=quickSide<0?blockHeight:QuickHeader;
            At(from,0,0,leftWidth,height);
            At(to,bodyWidth-rightWidth,0,rightWidth,height);
            int middle=bodyWidth-leftWidth-rightWidth;
            int button=middle<50?38:44;
            At(swap,leftWidth+(middle-button)/2,(blockHeight-button)/2,button,button);
            At(resultBand,0,blockHeight+gap,bodyWidth,bandHeight);
            int eqTop=blockHeight+gap*2+bandHeight;
            At(equations,0,eqTop,bodyWidth,bodyHeight-eqTop);
        });
        MakeSide(0,from,source,sourceInfo,sourceDpi);
        MakeSide(1,to,target,targetInfo,targetDpi);
        var copyValue=ButtonFor(resultBand,"复制数值","copy",delegate{CopyText(resultText);});
        copyValue.Inverted=true;
        copy=copyValue;
        var label=Words(equations,"换算公式",Design.Ink);
        var copyRule=ButtonFor(equations,"复制公式","copy",delegate{CopyText(formulaText);});
        copyRule.Link=true;
        copyFormula=copyRule;
        Add(equations,formulaView);
        note=Words(equations,"",Design.Hint);
        positions.Add(delegate{
            At(copy,bodyWidth-149,(bandHeight-42)/2,125,42,14,true);
            int eqHeight=bodyHeight-blockHeight-2*gap-bandHeight;
            int pad=bodyWidth<770?16:21;
            int top=compact?33:44,foot=compact?27:37;
            At(label,pad,compact?2:7,244,compact?30:32,17,true);
            At(copyRule,bodyWidth-pad-107,compact?2:6,112,compact?30:34,14);
            At(formulaView,pad,top,bodyWidth-2*pad,eqHeight-top-foot,bodyWidth<770?13:14);
            At(note,pad,eqHeight-foot,bodyWidth-2*pad,foot,bodyWidth<770?13:14);
        });
    }
    readonly Label[] sideMode=new Label[2];
    readonly UiButton[] sideMeasure=new UiButton[2];
    void UpdateSide(int side,GameProfile profile)
    {
        GameNameBox box=GameBox(side);
        bool active=side==quickSide;
        bool draft=profile==null;
        var mode=sideMode[side];
        mode.Visible=!draft || box.Text.Trim().Length>0 || active;
        mode.Text=active?(pending==null?"设置中":"实测中"):draft?"待实测":profile.ViewMode==0?"普通视角":"开镜";
        mode.BackColor=draft && !active?Design.Cool:Design.Pale;
        mode.ForeColor=draft && !active?Design.Hint:Design.Accent;
        var button=sideMeasure[side];
        button.Visible=!active;
        button.Text=draft?"实测":"复测";
        button.Selected=true;
        button.Enabled=!loadFailed && pending==null;
        button.Invalidate();
        tips.SetToolTip(box,draft?"直接输入游戏名称，按 Enter 在此设置实测":profile.Name);
        var info=side==0?sourceInfo:targetInfo;
        if(active)info.Text=box.Text.Trim().Length==0?"请在上方输入游戏名":"保存后自动填入"+(side==0?"原游戏":"目标游戏");
    }
    void MakeSide(int side,Surface card,GameNameBox name, Label info,ComboBox dots)
    {
        bool first=side==0;
        var title=Words(card,first?"原游戏":"目标游戏",Design.Ink);
        var mode=sideMode[side]=Words(card,"",Design.Accent);
        mode.BackColor=Design.Pale;
        mode.TextAlign=ContentAlignment.MiddleCenter;
        name.ToggleRequested+=delegate{TogglePicker(side);};
        mode.Visible=false;
        var measure=sideMeasure[side]=ButtonFor(card,"实测","measure",delegate{
            if(quickSide==side)CloseQuick();else ShowQuick(side);
        });
        measure.Link=true;
        tips.SetToolTip(measure,"在换算页直接实测，保存后自动填入这一侧");
        Input(card,name,title.Text);
        Add(card,info);
        info.TextAlign=ContentAlignment.MiddleLeft;info.AutoEllipsis=true;info.ForeColor=Design.Hint;
        var setting=Words(card,first?"当前灵敏度":"总换算系数",Design.Hint);
        var dpi=Words(card,"鼠标 DPI",Design.Hint);
        if(first){
            sourceCaption=setting;
            Input(card,sourceSetting,"原游戏当前灵敏度");
        }
        else {
            ratio=Words(card,"—",Design.Accent);
            ratio.BackColor=Design.Pale;
            ratio.TextAlign=ContentAlignment.MiddleCenter;
            tips.SetToolTip(ratio,"原游戏当前灵敏度乘以此系数，即为目标灵敏度。");
        }
        Input(card,dots,title.Text+"鼠标 DPI");
        tips.SetToolTip(dots,"可直接输入鼠标 DPI，两边相同时填相同数值即可。");
        positions.Add(delegate {
            int w=first?leftWidth:rightWidth,pad=w<355?16:21;
            int col=(w-2*pad-14)/2;
            int fieldTop=blockHeight-(compact?51:60),fieldHeight=compact?38:41;
            int offset=first?77:96,headTop=compact?5:12;
            setting.Visible=dpi.Visible=fields[dots].Visible=quickSide<0;
            if(first)fields[sourceSetting].Visible=quickSide<0;else ratio.Visible=quickSide<0;
            card.Edge=quickSide==side?Design.Accent:Design.Line;
            At(title,pad,headTop,offset,32,18,true);
            At(mode,pad+offset,headTop+4,73,24,13);
            At(measure,w-pad-81,headTop,81,32,14);
            At(fields[name],pad,compact?40:51,w-pad*2,fieldHeight,16);
            At(info,pad,compact?80:95,w-pad*2,27,14);
            At(setting,pad,fieldTop-29,col+7,25,14);
            At(dpi,pad+col+14,fieldTop-29,col,25,14);
            if(first)At(fields[sourceSetting],pad,fieldTop,col,fieldHeight,16);
            else At(ratio,pad,fieldTop+1,col,fieldHeight-2,16,true);
            At(fields[dots],pad+col+14,fieldTop,col,fieldHeight,16);
        });
    }
    void RefreshResult(GameProfile a,GameProfile b,decimal initial,int first,int second)
    {
        ratio.Text="—";
        resultBand.Number=resultText;
        resultBand.Distance="—";
        tips.SetToolTip(sourceInfo,sourceInfo.Text);
        tips.SetToolTip(targetInfo,targetInfo.Text);
        if(current!=null)
        {
            try {
                decimal factor=current.Sensitivity/initial;
                ratio.Text=factor>0?"× "+Brief(factor,6):"—";
            }
            catch(OverflowException){ratio.Text="—";}
            resultBand.Distance=Brief(current.CmPerTurn,6)+" cm";
            formulaView.Display(a,b,initial,first,second,resultText,formulaText);
            note.Text="游戏系数 = 每圈步数 × 实测灵敏度。"+(a.ViewMode!=0 || b.ViewMode!=0 ?
                "开镜换算请保持实测时的基础灵敏度和倍镜不变。" :
                "按相同转身距离换算，适用于转速与灵敏度成正比的游戏。");
        }
        else{
            formulaView.Display(null,null,0,0,0,"",formulaText);
            note.Text="两边 DPI 相同时，填相同数值即可。填写实际 DPI 可以估算鼠标移动距离。";
        }
        resultBand.AccessibleName=resultBand.Caption+" "+resultText+"，鼠标移动距离 "+resultBand.Distance;
        tips.SetToolTip(resultBand,resultBand.AccessibleName);
        tips.SetToolTip(formulaView,formulaText);
        resultBand.Invalidate();
    }

    static string Brief(decimal n,int places)
    {
        decimal rounded=decimal.Round(n,places);
        return rounded>0?Conversion.Format(rounded):n.ToString("0.#####E+0",Numbers);
    }

    void UpdateHint()
    {
        if(viewHint==null)return;
        viewHint.Text=viewMode.SelectedIndex>0 ?
            "自动测量前先退出开镜。点击按键框录入按键，不同倍镜请分别命名。" :
            startMode.SelectedIndex==1 ? "站定并对准有明显细节的静止景物，松开鼠标后再开始。" :
            "优先用当前画面，细节不足时才向右换点。测量时请站定并松开鼠标。";
    }
    void MakeLibraryPage()
    {
        Add(library,editor);Add(library,activity);
        var badge=Add(editor,new Badge("tune"));
        var title=Words(editor,"测量设置",Design.Ink);
        var create=ButtonFor(editor,"新建","plus",delegate{
            if(pending!=null || loadFailed)return;
            FillEditor(null);
            gameName.Focus();
            status.Text="输入新名称并核对灵敏度和 DPI。";
        });
        create.Link=true;
        tips.SetToolTip(create,"清空测量设置，新建一条记录。已有记录会保留。");
        var load=ButtonFor(editor,"载入记录","history",delegate{SelectPage(2);});
        load.Link=true;
        string[] labels={"游戏或模式名称","测量视角","开镜按键","游戏灵敏度","鼠标 DPI","自动测量起点","转速上限"};
        Control[] inputs={gameName,viewMode,viewKey,measuredSetting,measuredDpi,startMode,speed};
        var captions=new Label[inputs.Length];
        for(int i=0;i<inputs.Length;i++)
        {
            captions[i]=Words(editor,labels[i],Design.Hint);
            if(i!=2)Input(editor,inputs[i],labels[i]);
            else Add(editor,viewKey);
        }
        settingCaption=captions[3];
        quickLabels=new[]{captions[3],captions[4],captions[1],captions[5],captions[6],captions[2]};
        quickFields=new Control[]{fields[measuredSetting],fields[measuredDpi],fields[viewMode],
            fields[startMode],fields[speed],viewKey};
        writeHint=Words(editor,"",Design.Accent);
        writeHint.TextAlign=ContentAlignment.MiddleRight;
        var hint=measurementTip=Add(editor,new Surface{Radius=8,BackColor=Design.Cool,Edge=Color.Transparent});
        viewHint=Words(hint,"",Design.Hint);
        var info=measurementTipIcon=Add(hint,new Badge("info"));
        var meter=Add(activity,new Badge("measure"));
        heading=Words(activity,"开始测量",Design.Ink);
        Add(activity,status);
        status.ForeColor=Design.Hint;
        status.AutoEllipsis=true;
        status.TextAlign=ContentAlignment.MiddleLeft;
        status.Text="填写左侧设置，选择一种测量方式。";
        autoBegin=ButtonFor(activity,"自动测量","play",delegate{ArmMeasurement(true);},true);
        countdownBegin=ButtonFor(activity,"倒计时测量","timer",delegate{ArmMeasurement(true,true);});
        begin=ButtonFor(activity,"手动测量","mouse",StartMeasurement);
        var stop=ButtonFor(activity,"取消测量","stop",CancelMeasurement,true);
        cancel=stop;stop.Danger=true;stop.Visible=stop.Enabled=false;
        cancel.EnabledChanged+=delegate{heading.Text=cancel.Enabled?"测量状态":"开始测量";};
        nav[2].EnabledChanged+=delegate{load.Enabled=create.Enabled=nav[2].Enabled;};
        tips.SetToolTip(autoBegin,"切回游戏并按 F8，自动测量三圈。");
        tips.SetToolTip(startMode,"按需换点会先检查当前画面，无法跟踪时最多向右换 3 次。仅用当前画面时不换点。");
        tips.SetToolTip(countdownBegin,"选择游戏窗口，切回游戏 3 秒后自动开始。");
        tips.SetToolTip(begin,"自行切换视角。轻点 F6 / F7 微调，长按加速。转满一圈后按 F9 保存。");
        tips.SetToolTip(viewKey,"点击后按下一个键盘键、鼠标右键、中键或侧键。按 Esc 取消录入。");
        positions.Add(delegate{
            if(quickSide>=0)return;
            int pad=formWidth<475?17:23;
            int width=formWidth-2*pad;
            At(editor,0,0,formWidth,bodyHeight);
            At(activity,bodyWidth-actionWidth,0,actionWidth,bodyHeight);
            int headerTop=compact?9:16,firstRow=compact?49:61;
            At(badge,pad,headerTop+2,31,31);
            At(title,pad+40,headerTop,98,35,18,true);
            At(create,formWidth-pad-193,headerTop,78,34,14);
            At(load,formWidth-pad-110,headerTop,116,34,14);
            At(writeHint,pad+133,firstRow,width-133,23,13);
            int row=(bodyHeight-(compact?125:145))/4;
            int col=(width-16)/2;
            for(int i=0;i<inputs.Length;i++)
            {
                int r=(i+1)/2, x=pad+(i!=0 && i%2==0?col+16:0), y=firstRow+r*row;
                int w=i==0?width:col;
                At(captions[i],x,y,i==0?130:w,23,14);
                At(i==2?(Control)viewKey:fields[inputs[i]],x,y+(compact?24:27),w,compact?38:40,width<420?14:15);
            }
            At(hint,pad,bodyHeight-(compact?70:79),width,58);
            At(info,10,17,24,24);
            At(viewHint,42,3,width-52,52,width<420?13:14);
            int w2=actionWidth-44, delta=(bodyHeight-485)/10;
            At(meter,22,18,31,31);
            At(heading,63,16,w2-32,35,18,true);
            At(status,22,56,w2,55+delta,14);
            At(autoBegin,22,120+delta,w2,44+delta,15,true);
            At(countdownBegin,22,174+delta*2,w2,43+delta);
            At(begin,22,227+delta*3,w2,43+delta);
            At(cancel,22,120+delta,w2,44+delta,15,true);
            activity.Split=Px(291+4*delta);
            activity.Invalidate();
        });
    }
}
