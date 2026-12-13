using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// A native edit keeps normal caret, paste and IME behavior. Only the separate
// arrow button opens the saved records, even when the name is an exact match.
internal sealed class GameNameBox : TextBox
{
    internal event Action ToggleRequested;
    internal bool Composing { get; private set; }
    internal string MatchedName;
    internal void Toggle() { if(ToggleRequested!=null)ToggleRequested(); }

    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr wp,string lp);
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SendMessage(Handle,0x1501,new IntPtr(1),"输入游戏名或选择记录");
    }
    protected override void WndProc(ref Message m)
    {
        if(m.Msg==0x10d)Composing=true;
        if(m.Msg==0x10e)Composing=false;
        base.WndProc(ref m);
    }
}

public sealed partial class Converter : IMessageFilter
{
    readonly ProfileMenu picker=new ProfileMenu { Visible=false };
    GameProfile[] choices=new GameProfile[0];
    int pickerSide=-1;
    GameNameBox GameBox(int side){return side==0?source:target;}
    GameProfile Selected(GameNameBox field){return store.Find(field.Text);}
    string SavedName(GameNameBox field)
    {
        var p=Selected(field);
        return p==null?null:p.Name;
    }

    void SetupPicker()
    {
        Add(shell,picker);
        picker.Chosen+=delegate(GameProfile p) {
            int side=pickerSide;
            if(side<0)return;
            ClosePicker();
            var box=GameBox(side);
            box.Text=p.Name;
            box.Focus();
            box.SelectAll();
        };
        picker.MeasureRequested+=delegate {
            int side=pickerSide;
            ClosePicker();
            if(side>=0)ShowQuick(side);
        };
        Deactivate+=delegate{ClosePicker();};
        viewport.Scroll+=delegate{ClosePicker();};
    }

    void GameNameChanged(int side)
    {
        var box=GameBox(side);
        string match=SavedName(box);
        bool changed=match!=box.MatchedName;
        box.MatchedName=match;
        if(updating)return;
        if(changed && match!=null)
        {
            updating=true;
            try {SetDefaults(side);}
            finally {updating=false;}
        }
        else if(changed && side==0)sourceSetting.Clear();
        if(side==quickSide)
        {
            if(changed)LoadSideSettings(side);
            else if(match==null)gameName.Text=box.Text.Trim();
            QuickPrompt();
        }
        if(side==pickerSide)LayoutPicker();
        if(changed)dirty=true;
        Recalculate();
    }

    void TogglePicker(int side)
    {
        if(pageIndex!=0 || pending!=null)return;
        bool wasOpen=pickerSide==side;
        ClosePicker();
        var field=GameBox(side);
        field.Focus();
        if(wasOpen)return;
        // The native DPI edits can leave their initial text highlighted
        // after a scale change. Only the name field is active here.
        sourceDpi.SelectionLength=targetDpi.SelectionLength=0;
        // The native DPI edits can leave their initial text highlighted
        // after a scale change. Only the name field is active here.
        sourceDpi.SelectionLength=targetDpi.SelectionLength=0;
        pickerSide=side;
        fields[field].ExpandArrow(true);
        LayoutPicker();
        picker.BringToFront();
        picker.Visible=true;
        Application.AddMessageFilter(this);
    }

    void LayoutPicker()
    {
        var box=GameBox(pickerSide);
        var anchor=fields[box];
        string selected=SavedName(box), typed=box.Text.Trim();
        var records=selected!=null || typed.Length==0?choices:choices.Where(p=>
            p.Name.IndexOf(typed,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
        var pt=shell.PointToClient(anchor.PointToScreen(Point.Empty));
        int above=pt.Y-Px(10), below=shell.Height-pt.Y-anchor.Height-Px(10);
        bool up=below<Px(150) && above>below;
        int width=Math.Min(anchor.Width+Px(4),shell.Width-Px(12));
        int height=picker.Prepare(records,selected,typed,zoom,width,Math.Max(Px(100),up?above:below));
        int x=Math.Max(Px(6),Math.Min(pt.X-Px(2),shell.Width-width-Px(6)));
        int y=up?pt.Y-height-Px(4):pt.Y+anchor.Height+Px(4);
        picker.SetBounds(x,Math.Max(0,Math.Min(y,shell.Height-height)),width,height);
    }

    void ClosePicker()
    {
        if(pickerSide<0)return;
        Application.RemoveMessageFilter(this);
        fields[GameBox(pickerSide)].ExpandArrow(false);
        pickerSide=-1;
        picker.Visible=false;
    }

    // Observe only clicks while the menu is visible. Never intercept ordinary
    // keystrokes, or clicks intended for the other side of the conversion.
    bool IMessageFilter.PreFilterMessage(ref Message m)
    {
        if(pickerSide<0)return false;
        if(m.Msg==0x201 || m.Msg==0x204 || m.Msg==0x207 || m.Msg==0xA1)
        {
            Control c=Control.FromChildHandle(m.HWnd);
            FieldBox owner=fields[GameBox(pickerSide)];
            if(c==null || (c!=picker && c!=owner && !owner.Contains(c)))ClosePicker();
        }
        else if(m.Msg==0x20a && m.HWnd!=picker.Handle && picker.ClientRectangle.Contains(picker.PointToClient(Cursor.Position)))
        {
            int delta=(short)(m.WParam.ToInt64()>>16);
            picker.ScrollRows(-Math.Sign(delta)*2);
            return true;
        }
        return false;
    }

    bool HandlePickerKey(Keys keys)
    {
        if(pageIndex!=0 || pending!=null)return false;
        if(pickerSide>=0)
        {
            if(GameBox(pickerSide).Composing)return false;
            if(keys==Keys.Escape){ClosePicker();return true;}
            if(keys==Keys.Tab || keys==(Keys.Shift|Keys.Tab))ClosePicker();
            else if(picker.HandleKey(keys))return true;
        }
        int side=source.Focused?0:target.Focused?1:-1;
        if(side>=0 && !GameBox(side).Composing && keys==Keys.Enter)
        {
            ClosePicker();
            ShowQuick(side);
            return true;
        }
        if(keys==Keys.Escape && quickSide>=0 && !viewKey.Focused && !viewMode.DroppedDown &&
            !startMode.DroppedDown && !speed.DroppedDown && (side<0 || !GameBox(side).Composing))
        {CloseQuick();return true;}
        return false;
    }
}
