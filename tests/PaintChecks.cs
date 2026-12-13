using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public sealed partial class Converter
{
    static void CheckPaint(string dir)
    {
        string file = Path.Combine(dir, Guid.NewGuid() + ".xml");
        try
        {
            Example(file);
            using (var f = new Converter(new ProfileStore(file)))
            {
                // Keep the form hidden and the shell docked. Creating the native
                // controls at the original DPI exposes first-layout clipping
                // that a resize or a second pass through SelectPage can hide.
                var create = typeof(Control).GetMethod("CreateControl", BindingFlags.Instance |
                    BindingFlags.NonPublic, null, new[] { typeof(bool) }, null);
                create.Invoke(f, new object[] { true });
                f.OnLoad(EventArgs.Empty);
                f.PerformLayout();
                Rectangle work = Screen.FromControl(f).WorkingArea;
                Check(!f.Visible && work.Contains(f.Bounds), "startup bounds " + f.Bounds + " outside " + work);
                Check(f.pageIndex == 0, "expected conversion at startup");
                f.path.Text = @"配置文件    %LOCALAPPDATA%\鼠标灵敏度转换\profiles-v2.xml";
                using (var image = new Bitmap(f.shell.Width, f.shell.Height))
                {
                    f.shell.DrawToBitmap(image, f.shell.ClientRectangle);
                    image.Save(Path.Combine(dir, "startup.png"), ImageFormat.Png);
                }

                foreach (int page in new[] { 0, 1, 2, 0 })
                {
                    if (page != f.pageIndex) f.SelectPage(page);
                    Check(f.pageIndex == page && !f.Visible, "hidden page switch " + page);
                    foreach (Control input in f.fields.Keys)
                    {
                        if (!f.pages[page].Contains(input)) continue;
                        int visible = Rectangle.Intersect(input.Bounds, input.Parent.ClientRectangle).Height;
                        int line = TextRenderer.MeasureText("游戏 800", input.Font,
                            new Size(8192, 512), TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Height;
                        Check(visible >= line, input.AccessibleName + " clipped at " + f.zoom +
                            "x, visible height " + visible + ", text height " + line);
                    }
                    foreach (UiButton item in f.nav) f.CheckButtonPaint(item);
                    f.CheckButtonPaint(f.openFolder);
                    if (page == 0)
                    {
                        f.CheckButtonPaint((UiButton)f.swap);
                        f.CheckButtonPaint((UiButton)f.copy);
                        f.CheckButtonPaint((UiButton)f.copyFormula);
                    }
                    if (page == 1) f.CheckButtonPaint((UiButton)f.autoBegin);
                }
            }
        }
        finally { File.Delete(file); }
    }

    void CheckButtonPaint(UiButton button)
    {
        byte[] black = PaintOver(button, Color.Black);
        byte[] pink = PaintOver(button, Color.Magenta);
        Check(black.SequenceEqual(pink), "previous buffer visible through button " +
            (button.Text.Length == 0 ? button.AccessibleName : button.Text));
    }

    byte[] PaintOver(UiButton button, Color previous)
    {
        using (var image = new Bitmap(button.Width, button.Height, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(image))
            using (var args = new PaintEventArgs(g, button.ClientRectangle))
            {
                g.Clear(previous);
                // Deliberately invoke only OnPaint, as an opaque native button can.
                InvokePaint(button, args);
            }
            BitmapData pixels = image.LockBits(button.ClientRectangle, ImageLockMode.ReadOnly, image.PixelFormat);
            try
            {
                var bytes = new byte[pixels.Stride * image.Height];
                Marshal.Copy(pixels.Scan0, bytes, 0, bytes.Length);
                return bytes;
            }
            finally { image.UnlockBits(pixels); }
        }
    }
}
