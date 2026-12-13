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
            At(from,0,0,leftWidth,blockHeight);
            At(to,bodyWidth-rightWidth,0,rightWidth,blockHeight);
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
        rule=Words(equations,"",Design.Hint);
        values=Words(equations,"",Design.Ink);
        note=Words(equations,"",Design.Hint);
        positions.Add(delegate{
            At(copy,bodyWidth-149,(bandHeight-42)/2,125,42,14,true);
            int eqHeight=bodyHeight-blockHeight-2*gap-bandHeight;
            int pad=22;
            At(label,pad,12,244,30,16,true);
            At(copyRule,bodyWidth-132,9,116,34,13);
            int n=(eqHeight-49)/3;
            At(rule,pad,43,bodyWidth-2*pad,n,bodyWidth<770?12:13);
            At(values,pad,43+n,bodyWidth-2*pad,n,15,true);
            At(note,pad,43+2*n,bodyWidth-2*pad,n,13);
        });
    }
    void MakeSide(int side,Surface card,ComboBox name, Label info,ComboBox dots)
    {
        bool first=side==0;
        var title=Words(card,first?"原游戏":"目标游戏",Design.Ink);
        var measure=ButtonFor(card,"去实测","measure",delegate{EditFor(side);});
        measure.Link=true;
        Input(card,name,title.Text);
        Add(card,info);
        info.TextAlign=ContentAlignment.MiddleLeft;info.AutoEllipsis=true;info.ForeColor=Design.Hint;
        var setting=Words(card,first?"当前灵敏度":"换算系数",Design.Hint);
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
            int fieldTop=blockHeight-61;
            At(title,pad,13,180,32,18,true);
            At(measure,w-pad-88,13,94,32,13);
            At(fields[name],pad,54,w-pad*2,41,15);
            At(info,pad,98,w-pad*2,26,13);
            At(setting,pad,fieldTop-28,col+7,24,13);
            At(dpi,pad+col+14,fieldTop-28,col,24,13);
            if(first)At(fields[sourceSetting],pad,fieldTop,col,40,15);
            else At(ratio,pad,fieldTop+1,col,38,15,true);
            At(fields[dots],pad+col+14,fieldTop,col,40,15);
        });
    }
    void RefreshResult()
    {
        decimal initial;
        ratio.Text="—";
        resultBand.Number=resultText;
        resultBand.Distance="—";
        if(current!=null && PositiveDecimal(sourceSetting,out initial))
        {
            try {ratio.Text="× "+(current.Sensitivity/initial).ToString("0.######",Numbers);}
            catch(OverflowException){ratio.Text="—";}
            resultBand.Distance=current.CmPerTurn.ToString("0.####",Numbers)+" cm";
            string[] parts=current.Formula.Split(new[]{"\r\n"},StringSplitOptions.None);
            rule.Text="目标灵敏度 = 原灵敏度 ×（目标圈步数 × 目标实测值）÷（原圈步数 × 原实测值）× 原 DPI ÷ 目标 DPI";
            values.Text=parts.Length>1?parts[1]:"";
            note.Text=Selected(source).ViewMode!=0 || Selected(target).ViewMode!=0 ?
                "开镜换算时，请保持各自实测时的基础灵敏度和倍镜不变。" :
                "按转身 360° 的鼠标移动距离换算，适用于转速与灵敏度成正比的游戏。";
        }
        else{
            rule.Text=formulaText;
            values.Text="";
            note.Text="两边 DPI 相同时填相同数值即可。";
        }
        resultBand.AccessibleName=resultBand.Caption+" "+resultText+"，鼠标移动距离 "+resultBand.Distance;
        tips.SetToolTip(resultBand,resultBand.AccessibleName);
        tips.SetToolTip(values,formulaText);
        resultBand.Invalidate();
    }

    void UpdateHint()
    {
        if(viewHint==null)return;
        viewHint.Text=viewMode.SelectedIndex>0 ?
            "自动测量前先退出开镜。点击按键框录入按键，不同倍镜请分别命名。" :
            startMode.SelectedIndex==1 ? "站定并对准有明显细节的静止景物，松开鼠标后再开始。" :
            "自动选点会水平转动，寻找稳定的画面。请保持角色静止，测量期间松开鼠标。";
    }
    void MakeLibraryPage()
    {
        Add(library,editor);Add(library,activity);
        var badge=Add(editor,new Badge("tune"));
        var title=Words(editor,"测量设置",Design.Ink);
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
        var hint=Add(editor,new Surface{Radius=8,BackColor=Design.Cool,Edge=Color.Transparent});
        viewHint=Words(hint,"",Design.Hint);
        var info=Add(hint,new Badge("info"));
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
        nav[2].EnabledChanged+=delegate{load.Enabled=nav[2].Enabled;};
        tips.SetToolTip(autoBegin,"切回游戏并按 F8，自动测量三圈。");
        tips.SetToolTip(countdownBegin,"选择游戏窗口，切回游戏 3 秒后自动开始。");
        tips.SetToolTip(begin,"自行切换视角。轻点 F6 / F7 微调，长按加速。转满一圈后按 F9 保存。");
        tips.SetToolTip(viewKey,"点击后按下一个键盘键、鼠标右键、中键或侧键。按 Esc 取消录入。");
        positions.Add(delegate{
            int pad=formWidth<475?17:23;
            int width=formWidth-2*pad;
            At(editor,0,0,formWidth,bodyHeight);
            At(activity,bodyWidth-actionWidth,0,actionWidth,bodyHeight);
            At(badge,pad,18,31,31);
            At(title,pad+40,16,140,35,18,true);
            At(load,formWidth-pad-110,16,116,34,13);
            int row=(bodyHeight-145)/4;
            int col=(width-16)/2;
            for(int i=0;i<inputs.Length;i++)
            {
                int r=(i+1)/2, x=pad+(i!=0 && i%2==0?col+16:0), y=61+r*row;
                int w=i==0?width:col;
                At(captions[i],x,y,w,23,14);
                At(i==2?(Control)viewKey:fields[inputs[i]],x,y+27,w,40,14);
            }
            At(hint,pad,bodyHeight-79,width,58);
            At(info,10,17,24,24);
            At(viewHint,42,3,width-52,52,13);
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
