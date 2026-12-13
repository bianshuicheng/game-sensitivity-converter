using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

public sealed partial class Converter
{
    UiButton openFolder, copyPath, confirmDelete, cancelDelete, undoDelete;
    Label confirmation;
    GameProfile[] deleting;
    RemovedRecords removed;
    string saveIssue;
    bool loadFailed;

    sealed class RemovedRecords
    {
        internal GameProfile[] Profiles;
        internal string From, To;
        internal int FromDpi, ToDpi;
        internal decimal Setting;
        internal bool Contains(string name)
        {
            return Profiles.Any(p=>String.Equals(p.Name,name,StringComparison.OrdinalIgnoreCase));
        }
        internal string Description
        {
            get {return Profiles.Length==1?"「"+Profiles[0].Name+"」":Profiles.Length+" 条记录";}
        }
    }

    void MakeFooter()
    {
        Add(shell,bottom);
        string fullPath="配置文件    "+store.FilePath;
        string localRoot=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)+"\\";
        bool local=store.FilePath.StartsWith(localRoot,StringComparison.OrdinalIgnoreCase);
        path=Words(bottom,fullPath,Design.Hint);
        tips.SetToolTip(path,store.FilePath);
        Add(bottom,footer);
        footer.AutoEllipsis=true;
        footer.TextAlign=ContentAlignment.MiddleLeft;
        footer.UseMnemonic=false;
        footer.TextChanged+=delegate{
            notice.Stop();
            if(footer.Text.Length>0 && footer.Text!=saveIssue)notice.Start();
            UpdateFooter();
        };
        notice.Tick+=delegate{notice.Stop();footer.Text=saveIssue??"";};
        openFolder=ButtonFor(bottom,"打开目录","folder",OpenFolder);
        copyPath=ButtonFor(bottom,"复制路径","copy",delegate{CopyText(store.FilePath);});
        openFolder.Link=copyPath.Link=true;
        tips.SetToolTip(openFolder,store.FilePath);
        tips.SetToolTip(copyPath,store.FilePath);
        confirmation=Words(bottom,"",Design.Danger);
        cancelDelete=ButtonFor(bottom,"取消","",CancelDelete);
        confirmDelete=ButtonFor(bottom,"确认删除","trash",ConfirmDelete,true);
        confirmDelete.Danger=true;
        undoDelete=ButtonFor(bottom,"撤销删除","undo",UndoDelete);
        positions.Add(delegate{
            int right=appWidth-gutter;
            int width=right-gutter-224;
            At(path,gutter+1,0,width,43,13);
            if(local)
                path.Text=TextRenderer.MeasureText(fullPath,path.Font).Width+Px(12)<=path.Width?
                    fullPath:"配置文件    %LOCALAPPDATA%\\"+store.FilePath.Substring(localRoot.Length);
            At(footer,gutter+1,0,width,43,14);
            At(openFolder,right-105,4,105,35);
            At(copyPath,right-216,4,108,35);
            At(undoDelete,right-216,4,108,35);
            At(confirmation,gutter+4,0,width,43,14,true);
            At(cancelDelete,right-213,4,85,35);
            At(confirmDelete,right-120,4,120,35,14,true);
        });
    }

    void UpdateFooter()
    {
        bool ask=deleting!=null, undo=removed!=null && pageIndex==2;
        confirmation.Visible=cancelDelete.Visible=confirmDelete.Visible=ask;
        bottom.BackColor=ask?Color.FromArgb(255,241,240):Design.Canvas;
        footer.ForeColor=footer.Text==saveIssue?Design.Danger:Design.Accent;
        tips.SetToolTip(footer,footer.Text);
        footer.Visible=!ask && footer.Text.Length>0;
        path.Visible=!ask && footer.Text.Length==0;
        openFolder.Visible=!ask;
        undoDelete.Visible=!ask && undo;
        copyPath.Visible=!ask && !undo;
    }

    void SaveIssue(string message)
    {
        saveIssue=message;
        footer.Text=message??"";
        UpdateFooter();
    }

    bool SameTargets(GameProfile[] items)
    {
        return items!=null && items.Length>0 && items.All(p=>p!=null) &&
            items.Select(p=>p.Name).SequenceEqual(history.DeleteTargets.Select(p=>p.Name),StringComparer.OrdinalIgnoreCase);
    }

    void RequestDelete(params GameProfile[] profiles)
    {
        if(pending!=null || pageIndex!=2 || deleting!=null || loadFailed || !SameTargets(profiles))return;
        var snapshot=profiles.Select(p=>store.Find(p.Name)).ToArray();
        if(snapshot.Any(p=>p==null))return;
        deleting=snapshot;
        int n=deleting.Length, scoped=deleting.Count(p=>p.ViewMode!=0);
        if(n==1)
            confirmation.Text="删除这条"+(scoped==0?"普通视角":"开镜")+"记录？  「"+deleting[0].GameName+"」";
        else
            confirmation.Text="删除勾选的 "+n+" 条记录？    普通视角 "+(n-scoped)+" 条，开镜 "+scoped+" 条";
        tips.SetToolTip(confirmation,String.Join("、",deleting.Take(8).Select(p=>p.Name))+(n>8?" 等 "+n+" 条":""));
        UpdateFooter();
        cancelDelete.Focus();
    }

    void CancelDelete()
    {
        if(deleting==null)return;
        deleting=null;
        UpdateFooter();
    }

    void ConfirmDelete()
    {
        var batch=deleting;
        CancelDelete();
        if(pageIndex!=2 || pending!=null || !SameTargets(batch))return;
        var data=new RemovedRecords{Profiles=batch};
        // One XML replacement for the whole batch. A write conflict must leave
        // the list, checked rows, previous undo and both conversion inputs intact.
        try
        {
            store.Commit(next=>{
                ReadSettings(next);
                if(data.Contains(next.LastSource))data.From=next.LastSource;
                if(data.Contains(next.LastTarget))data.To=next.LastTarget;
                data.Setting=next.SourcePlaySensitivity;
                data.FromDpi=next.SourcePlayDpi;
                data.ToDpi=next.OutputDpi;
                foreach(var item in batch)next.Remove(item.Name);
            });
        }
        catch(Exception ex){SaveIssue("未删除记录。"+ex.Message);return;}
        removed=data;
        UpdateUndoHint();
        ApplyRecordChange(data.From!=null,data.To!=null);
        if(data.Contains(EditorName()))
        {
            FillEditor(null);
            status.Text="填写左侧设置，选择一种测量方式。";
        }
        footer.Text="已删除 "+data.Description+"。可在本次运行中撤销最近一次删除。";
    }

    void UpdateUndoHint()
    {
        tips.SetToolTip(undoDelete,removed==null?"":"恢复最近删除的 "+removed.Description+"。退出程序后不可撤销。");
    }

    void ExcludeRecreatedRecord(string name)
    {
        if(removed==null || !removed.Contains(name))return;
        removed.Profiles=removed.Profiles.Where(p=>!String.Equals(p.Name,name,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(removed.Profiles.Length==0)removed=null;
        UpdateUndoHint();
    }

    void UndoDelete()
    {
        var data=removed;
        if(data==null || deleting!=null || pageIndex!=2 || pending!=null)return;
        if(data.Profiles.Any(p=>store.Find(p.Name)!=null)){footer.Text="已存在同名记录，无法覆盖。";return;}
        bool fromEmpty=String.IsNullOrWhiteSpace(source.Text) && data.Contains(data.From);
        bool toEmpty=String.IsNullOrWhiteSpace(target.Text) && data.Contains(data.To);
        try
        {
            store.Commit(next=>{
                ReadSettings(next);
                foreach(var item in data.Profiles)next.Upsert(item);
                if(fromEmpty){
                    next.LastSource=data.From;
                    next.SourcePlayDpi=data.FromDpi;
                    next.SourcePlaySensitivity=data.Setting;
                }
                if(toEmpty){
                    next.LastTarget=data.To;
                    next.OutputDpi=data.ToDpi;
                }
            });
        }
        catch(Exception ex){SaveIssue("未恢复记录。"+ex.Message);return;}
        removed=null;
        ApplyRecordChange(fromEmpty,toEmpty);
        history.SelectRecord(data.Profiles[0].Name);
        footer.Text="已恢复 "+data.Description+"。";
    }

    void ApplyRecordChange(bool updateFrom,bool updateTo)
    {
        dirty=false;
        SaveIssue(null);
        updating=true;
        try
        {
            // A name still being typed is a draft, not a saved selection.
            // Refreshing the other side must not replace or persist it.
            bool draftFrom=!updateFrom && source.MatchedName==null && source.Text.Length>0;
            bool draftTo=!updateTo && target.MatchedName==null && target.Text.Length>0;
            RebuildChoices(draftFrom?source.Text:store.LastSource,draftTo?target.Text:store.LastTarget);
            if(draftFrom && source.MatchedName!=null)updateFrom=true;
            if(draftTo && target.MatchedName!=null)updateTo=true;
            RestoreInputs(updateFrom,updateTo);
        }
        finally{updating=false;}
        RefreshWriteHint();
        Recalculate();
    }
}
