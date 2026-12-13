using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;

// Offline UI smoke test. Use a throwaway XML file, never register hotkeys or
// start a live measurement. The main window is never shown.
public sealed partial class Converter
{
    static void Check(bool success, string name)
    {
        if (!success) throw new Exception(name);
    }

    static void Example(string file)
    {
        var db = new ProfileStore(file);
        db.Load();
        string[] names = { "Apex Legends · 开镜", "Apex Legends", "CS2", "VALORANT", "Overwatch 2" };
        int[] counts = { 12000, 9600, 8000, 14400, 8400 };
        decimal[] sensitivity = { 1.0m, 1.2m, 1.5m, 0.32m, 4.5m };
        for (int i = 0; i < names.Length; i++)
        {
            int n=counts[i];
            db.Upsert(new GameProfile {
                Name=names[i], Counts=n, Dpi=800, Sensitivity=sensitivity[i],
                MeasuredUtc=new DateTime(2026, 12, 1, 17, 36, 0, DateTimeKind.Local).AddMinutes(-13*i),
                ViewMode=i==0?1:0, ViewKey=i==0?(int)Keys.RButton:0,
                AutoScore=i==4?0:97-i,
                Matches=i==4?null:new int[]{98-i,99-i,97-i},
                Samples=i==4?null:string.Format("{0} / {1} / {2}",n-1,n,n+1)
            });
        }
        db.OutputDpi=800;
        db.SourcePlayDpi=800;
        db.LastSource=names[2];
        db.LastTarget=names[1];
        db.SpeedIndex=2;
        db.Save();
    }

    static void Render(Converter f, string dir, float scale, int width, int height, string suffix)
    {
        f.ChangeDpi((int)(scale*96));
        f.shell.Size=new Size(f.Px(width),f.Px(height));
        f.path.Text=@"配置文件    %LOCALAPPDATA%\鼠标灵敏度转换\profiles-v2.xml";
        string[] names={"conversion","measurement","history"};
        for(int i=0;i<names.Length;i++)
        {
            f.SelectPage(i);
            f.shell.PerformLayout();
            f.sourceDpi.SelectionLength=f.targetDpi.SelectionLength=0;
            Check(f.pages[i].Visible,"active page hidden");
            Check(f.pages[i].Width>=f.Px(i==2?720:650),"minimum width");
            using (var b=new Bitmap(f.shell.Width,f.shell.Height))
            {
                f.shell.DrawToBitmap(b,f.shell.ClientRectangle);
                b.Save(Path.Combine(dir,names[i]+suffix+".png"));
            }
        }
    }

    [STAThread] public static int RunTest(string dir)
    {
        try {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Directory.CreateDirectory(dir);
            string file=Path.Combine(dir,Guid.NewGuid()+".xml");
            Example(file);
            using(var f=new Converter(new ProfileStore(file)))
            {
                Check(f.resultText=="1.44","initial conversion "+f.resultText);
                Check(f.source.Text=="CS2" && f.target.Text=="Apex Legends","choice labels");
                Check(f.viewMode.SelectedIndex==1 && f.viewKey.Value==Keys.RButton,"profile load");
                f.shell.Dock=DockStyle.None;
                f.shell.Parent=null;
                f.shell.CreateControl();
                Render(f,dir,1,948,682,"");
                Render(f,dir,1.5f,778,625,"-150");
                Render(f,dir,2,950,700,"-200");
                Render(f,dir,1.25f,710,525,"-small");
                f.SelectPage(0);
                f.targetDpi.Text="1600";
                Check(f.resultText=="0.72","DPI recalculation");
                f.SwapGames();
                Check(f.resultText=="1.5","reverse conversion");
                f.UseProfile(f.store.Find("Apex Legends · 开镜"),1);
                Check(f.resultBand.Caption.Contains("开镜"),"use as target");
                f.EditFor(1);
                Check(f.pageIndex==1 && f.gameName.Text=="Apex Legends","edit gaming profile");
                f.viewMode.SelectedIndex=0;
                Check(f.measuredSetting.Text=="1.2","normal sensitivity");
                f.pending=new GameProfile();
                f.LockMeasurement(true);
                f.SelectPage(2);
                Check(f.pageIndex==1 && f.cancel.Visible && !f.autoBegin.Visible,"measurement lock");
                f.pending=null;
                f.LockMeasurement(false);
                Check(f.autoBegin.Visible && f.nav[0].Enabled,"measurement unlock");
                f.shell.Dispose();
            }
            using(var f=new Converter(new ProfileStore(Path.Combine(dir,Guid.NewGuid()+".xml"))))
            {
                Check(f.pageIndex==1 && f.current==null,"empty profile");
                Check(!f.copy.Enabled,"copy without data");
            }
            Console.WriteLine("Offline layout checks passed.");
            return 0;
        } catch(Exception ex) {Console.WriteLine(ex);return 1;}
    }
}
internal static class Preview
{
    [STAThread] public static int Main(string[] args){return Converter.RunTest(args[0]);}
}
