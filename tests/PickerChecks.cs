using System;
using System.IO;
using System.Drawing;
using System.Reflection;
using System.Linq;
using System.Windows.Forms;

public sealed partial class Converter
{
    static void CheckPicker(string dir)
    {
        CheckPickerLayout(dir);
        string file = Path.Combine(dir, Guid.NewGuid() + ".xml");
        try
        {
            Example(file);
            string before = File.ReadAllText(file);
            using (var f = new Converter(new ProfileStore(file)))
            using (f.shell)
            {
                f.shell.Dock = DockStyle.None;
                f.shell.Parent = null;
                f.shell.CreateControl();
                f.SelectPage(0);
                f.TogglePicker(0);
                Check(f.picker.Visible && f.pageIndex == 0, "source picker did not open inline");
                var outside = Message.Create(f.target.Handle, 0x201, IntPtr.Zero, IntPtr.Zero);
                Check(!((IMessageFilter)f).PreFilterMessage(ref outside), "outside press swallowed");
                Check(!f.picker.Visible, "source picker stayed open");
                f.TogglePicker(0);
                Check(f.HandlePickerKey(Keys.Escape) && !f.picker.Visible,"Escape did not close menu");
                f.TogglePicker(1);
                Check(f.picker.Visible, "target picker did not open");
                f.SelectPage(2);
                Check(!f.picker.Visible, "picker survived navigation");
                f.SelectPage(0);

                f.source.Text = "CS";
                Check(f.Selected(f.source) == null && f.current == null && !f.copy.Enabled,
                    "partial source retained an old conversion");
                f.source.Text = "  cs2  ";
                Check(f.Selected(f.source).Name == "CS2" && f.resultText == "1.44", "normalized source lookup");
                f.target.Text = "Apex";
                Check(f.Selected(f.target) == null && f.current == null && !f.copyFormula.Enabled,
                    "partial target retained an old formula");
                f.target.Text = " apex legends" + GameProfile.ScopeSuffix + " ";
                Check(f.Selected(f.target).ViewMode == 1, "scoped name matched ordinary view");
                f.ClosePicker();
                f.ShowQuick(1);
                Check(f.pageIndex == 0 && f.quickSide == 1 && f.gameName.Text == "Apex Legends" &&
                    f.viewMode.SelectedIndex == 1, "quick measurement lost the scoped profile");
                f.CloseQuick();
                Check(f.quickSide == -1 && f.measureFor == -1, "quick close retained target binding");

                f.source.Text = "原游戏草稿";
                f.target.Text = "目标草稿";
                f.ClosePicker();
                f.ShowQuick(0);
                f.SelectPage(1);
                Check(f.quickSide == -1 && f.measureFor == -1 && !f.picker.Visible, "navigation retained source binding");
                f.SelectPage(0);
                Check(f.pending == null && f.measurement == null && f.automatic == null &&
                    !f.overlay.Visible && File.ReadAllText(file) == before, "typing or navigation started a measurement");

                // Feed completed samples directly. No hotkeys, screen capture or mouse events.
                f.source.Text = "原游戏草稿";
                f.target.Text = "目标草稿";
                f.ClosePicker();
                f.ShowQuick(1);
                f.target.Text = "新目标";
                Check(f.quickSide == 1 && f.pageIndex == 0 && f.gameName.Text == "新目标" &&
                    f.pending == null, "target edit did not reach quick settings");
                f.viewMode.SelectedIndex = 0;
                f.measuredSetting.Text = "1.5";
                f.measuredDpi.Text = "1600";
                f.pending = new GameProfile { Name = f.gameName.Text, Sensitivity = 1.5m, Dpi = 1600 };
                f.LockMeasurement(true);
                f.SelectPage(1);
                f.TogglePicker(1);
                Check(!f.picker.Visible && f.pageIndex==0 && f.cancel.Visible && !f.autoBegin.Visible &&
                    !f.source.Enabled && !f.target.Enabled && f.quickSide==1,"inline measurement lock");
                f.SampleSaved(6000);
                var disk = ReadRecords(file);
                Check(disk.LastTarget == "新目标" && disk.Find("新目标").Counts == 6000 &&
                    disk.Find("原游戏草稿") == null && f.source.Text == "原游戏草稿" &&
                    f.targetDpi.Text == "1600" && f.current == null, "target save replaced the unfinished source");
                Check(f.quickSide == -1 && f.pageIndex == 0 && f.pending == null && f.source.Enabled &&
                    f.target.Enabled && f.nav[1].Enabled, "target measurement did not finish");

                f.ShowQuick(0);
                f.source.Text = "新原游戏";
                Check(f.gameName.Text == "新原游戏" && f.quickSide == 0, "source edit did not reach quick settings");
                f.measuredSetting.Text = "2";
                f.measuredDpi.Text = "800";
                f.pending = new GameProfile { Name = f.gameName.Text, Sensitivity = 2m, Dpi = 800 };
                f.LockMeasurement(true);
                f.SampleSaved(4000);
                disk = ReadRecords(file);
                Check(disk.Profiles.Length == 7 && disk.LastSource == "新原游戏" && disk.LastTarget == "新目标" &&
                    f.source.Text == disk.LastSource && f.target.Text == disk.LastTarget && f.resultText == "1.125",
                    "quick samples did not populate the expected conversion");
                f.ShowQuick(0);
                f.pending = new GameProfile();
                f.LockMeasurement(true);
                f.MeasurementCancelled("cancel");
                Check(f.pending == null && f.quickSide == -1 && f.measureFor == -1 && f.pageIndex == 0 &&
                    f.resultText == "1.125" && !f.overlay.Visible, "cancelled quick measurement left stale state");
            }
        }
        finally { File.Delete(file); }
    }

    static void CapturePicker(Converter f,string dir,string label)
    {
        using(var b=new Bitmap(f.shell.Width,f.shell.Height))
        {
            f.shell.DrawToBitmap(b,f.shell.ClientRectangle);
            if(f.picker.Visible)
            {
                Point pt=new Point(f.picker.Left+f.picker.Width/2,f.picker.Top+f.picker.Height/2);
                Check(f.shell.GetChildAtPoint(pt)==f.picker,"picker behind page");
                // WinForms prints sibling controls in reverse z-order in DrawToBitmap.
                // Render the verified frontmost child last for the offline preview.
                f.picker.DrawToBitmap(b,f.picker.Bounds);
            }
            b.Save(Path.Combine(dir,label+".png"));
        }
    }

    static void CheckPickerLayout(string dir)
    {
        string file=Path.Combine(dir,Guid.NewGuid()+".xml");
        try
        {
            var db=ReadRecords(file);
            db.LastSource="示例游戏普通视角";
            db.LastTarget="DemoPro";
            db.OutputDpi=1600;
            string[] games={"Demo","Demo1","DemoPro","示例游戏","示例游戏-复测","示例游戏 · 开镜","示例游戏普通视角","示例游戏普通视角 · 开镜"};
            for(int i=0;i<games.Length;i++)
            {
                bool scoped=games[i].EndsWith(GameProfile.ScopeSuffix);
                db.Upsert(new GameProfile{Name=games[i],Sensitivity=i<3?10m:scoped?0.8m:0.65m,
                    Counts=i<3?6750:6510,Dpi=1600,MeasuredUtc=DateTime.UtcNow,ViewMode=scoped?1:0,
                    ViewKey=scoped?(int)Keys.RButton:0});
            }
            db.Save();
            using(var f=new Converter(new ProfileStore(file)))
            using(f.shell)
            {
                f.shell.Dock=DockStyle.None;
                f.shell.Parent=null;
                f.shell.CreateControl();
                f.SelectPage(0);
                var arrow=f.fields[f.source].Controls.OfType<UiButton>().Single();
                foreach(int dpi in new[]{96,120,144,192})
                {
                    bool small=dpi==120;
                    f.ChangeDpi(dpi);
                    f.shell.Size=new Size(f.Px(small?710:948),f.Px(small?525:682));
                    f.path.Text=@"配置文件    %LOCALAPPDATA%\鼠标灵敏度转换\profiles-v2.xml";
                    f.source.Text=db.LastSource;
                    f.target.Text=db.LastTarget;
                    f.source.Focus();
                    Check(!f.picker.Visible,"focus must not open history");
                    arrow.PerformClick();
                    Check(f.picker.Visible && f.pickerSide==0 && f.shell.ClientRectangle.Contains(f.picker.Bounds),"dropdown bounds");
                    var box=f.fields[f.source];
                    var anchor=f.shell.PointToClient(box.PointToScreen(Point.Empty));
                    Check(f.picker.Top>=anchor.Y+box.Height && Math.Abs(f.picker.Left-anchor.X)<f.Px(5),"overlapping dropdown");
                    CapturePicker(f,dir,"picker-"+dpi);
                    arrow.PerformClick();
                    Check(!f.picker.Visible,"arrow did not collapse");
                    f.source.Text="DemoP";
                    Check(!f.picker.Visible,"typing opened menu");
                    arrow.PerformClick();
                    Check(f.picker.HandleKey(Keys.Down) && f.picker.HandleKey(Keys.Enter) &&
                          f.source.Text=="DemoPro" && !f.picker.Visible,"pick a filtered record");
                    f.source.Text=db.LastSource;
                    f.target.Text="Apex Legends";
                    f.TogglePicker(1);
                    Check(f.picker.Visible && f.pickerSide==1,"right menu");
                    int x=f.Px(26),y=f.picker.Height-f.Px(24);
                    var click=new MouseEventArgs(MouseButtons.Left,1,x,y,0);
                    foreach(string method in new[]{"OnMouseDown","OnMouseUp"})
                        typeof(ProfileMenu).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(f.picker,new object[]{click});
                    Check(f.pageIndex==0 && f.quickSide==1 && !f.picker.Visible && f.gameName.Text=="Apex Legends","measure from menu");
                    Check(f.measuredSetting.Visible && f.begin.Visible && f.autoBegin.Visible && !f.resultBand.Visible,
                        "measurement controls not inline");
                    f.measuredSetting.Text="1.2";
                    CapturePicker(f,dir,"quick-"+dpi);
                    f.quickMore.PerformClick();
                    Check(f.pageIndex==1 && f.quickSide<0 && f.measureFor==1 && f.measuredSetting.Text=="1.2" &&
                          f.library.Contains(f.measuredSetting) && f.gameName.Text=="Apex Legends","full editor handoff");
                    f.SelectPage(0);
                    f.sideMeasure[0].PerformClick();
                    Check(f.quickSide==0 && f.quick.Contains(f.viewMode) && f.gameName.Text==db.LastSource,"source retest button");
                    f.quickClose.PerformClick();
                    Check(f.quickSide<0 && !f.quick.Visible && f.resultBand.Visible,"restore conversion controls");
                }
                Check(f.measurement==null && f.automatic==null && !f.overlay.Visible,"input must not arm measurement");
            }
        }
        finally{File.Delete(file);}
    }
}
