using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// One capture session is bound to the foreground game's client area. No frames are saved.
internal sealed class ScreenCapture : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
        public Rectangle Bounds { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
    }

    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point origin);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

    public static Rectangle GameBounds(IntPtr window)
    {
        Rect rect;
        Point origin = Point.Empty;
        if (window == IntPtr.Zero || IsIconic(window) || !GetClientRect(window, out rect) ||
            !ClientToScreen(window, ref origin)) return Rectangle.Empty;
        return new Rectangle(origin, rect.Bounds.Size);
    }

    private readonly IntPtr window;
    private readonly Rectangle client, region;
    private DesktopFrames desktop;
    private Bitmap fallback;
    private int lastFrame, blankFrames;
    private bool disposed;

    public string Method { get { return desktop == null ? "GDI" : "DXGI"; } }

    public ScreenCapture(IntPtr window)
    {
        this.window = window;
        client = GameBounds(window);
        if (client.Width < 320 || client.Height < 200)
            throw new InvalidOperationException("游戏窗口不可见或太小，请放大后重试。");
        CheckWindow();
        // Omit the status window, most of the HUD, and edge decorations.
        region = Rectangle.Inflate(client, -client.Width / 20, -client.Height / 4);
        if (!Screen.FromRectangle(region).Bounds.Contains(region))
            throw new InvalidOperationException("请让游戏画面完整显示在同一块屏幕上。");
        try { desktop = new DesktopFrames(region); }
        catch (COMException) { } // Duplication is unavailable for some display configurations.
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        lastFrame = Environment.TickCount;
    }

    private void CheckWindow()
    {
        if (GetForegroundWindow() != window)
            throw new InvalidOperationException("游戏失去焦点，已停止自动测量。");
        if (GameBounds(window) != client)
            throw new InvalidOperationException("游戏窗口位置或尺寸已改变，请重新测量。");
    }

    public Bitmap Capture()
    {
        if (disposed) throw new ObjectDisposedException("ScreenCapture");
        CheckWindow();
        Bitmap image = null;
        if (desktop != null)
        {
            try
            {
                image = desktop.Read();
                if (image == null && unchecked(Environment.TickCount - lastFrame) < 600) return null;
            }
            catch (COMException) { } // The GPU output may have been reset.
            if (image == null)
            {
                desktop.Dispose();
                desktop = null;
            }
        }
        if (image == null)
        {
            // Also handles desktops that stop presenting while the view is completely still.
            if (fallback == null) fallback = new Bitmap(region.Width, region.Height, PixelFormat.Format32bppRgb);
            using (Graphics g = Graphics.FromImage(fallback))
                g.CopyFromScreen(region.Location, Point.Empty, region.Size, CopyPixelOperation.SourceCopy);
            image = Scale(fallback);
        }
        try
        {
            CheckWindow();
            lastFrame = Environment.TickCount;
            if (IsBlack(image))
            {
                if (++blankFrames >= 6)
                    throw new InvalidOperationException("连续捕获到黑屏，请尝试无边框窗口模式或手动测量。");
                return null;
            }
            blankFrames = 0;
            Bitmap result = image;
            image = null;
            return result;
        }
        finally { if (image != null) image.Dispose(); }
    }

    private static bool IsBlack(Bitmap image)
    {
        for (int y = 1; y < 8; y++)
            for (int x = 1; x < 12; x++)
            {
                Color c = image.GetPixel(image.Width * x / 12, image.Height * y / 8);
                if (c.R > 6 || c.G > 6 || c.B > 6) return false;
            }
        return true;
    }

    private static Bitmap Scale(Bitmap source)
    {
        int width = Math.Min(640, source.Width);
        int height = Math.Max(1, (int)Math.Round((double)source.Height * width / source.Width));
        Bitmap image = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        try
        {
            using (Graphics g = Graphics.FromImage(image))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(source, new Rectangle(0, 0, width, height),
                    0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
            }
            return image;
        }
        catch { image.Dispose(); throw; }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (desktop != null) desktop.Dispose();
        if (fallback != null) fallback.Dispose();
    }

    // Only the matching region travels from GPU to CPU. The staging texture is reused.
    private sealed class DesktopFrames : IDisposable
    {
        private const int NotFound = unchecked((int)0x887A0002), Timeout = unchecked((int)0x887A0027);
        private const int Bgra8 = 87, Staging = 3, CpuRead = 0x20000;
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OutputInfo
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            public Rect Desktop;
            public int Attached, Rotation;
            public IntPtr Monitor;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct FrameInfo
        {
            public long LastPresent, LastPointer;
            public int Accumulated, Coalesced, Protected, PointerX, PointerY, Visible, MetadataSize, ShapeSize;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct TextureInfo
        {
            public int Width, Height, Mips, ArraySize, Format, SampleCount, Quality, Usage, Bind, Access, Misc;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Box { public int Left, Top, Front, Right, Bottom, Back; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Mapping { public IntPtr Bytes; public int Pitch, DepthPitch; }

        [DllImport("dxgi.dll", ExactSpelling = true)]
        private static extern int CreateDXGIFactory1(ref Guid iid, out IntPtr factory);
        [DllImport("d3d11.dll", ExactSpelling = true)]
        private static extern int D3D11CreateDevice(IntPtr adapter, int driver, IntPtr software,
            int flags, IntPtr levels, int count, int sdk, out IntPtr device, out int level, out IntPtr context);

        // Native COM vtable slots from dxgi.h, dxgi1_2.h and d3d11.h in the Windows SDK.
        private delegate int Enumerate(IntPtr self, int index, out IntPtr item);
        private delegate int DescribeOutput(IntPtr self, out OutputInfo info);
        private delegate int Duplicate(IntPtr self, IntPtr device, out IntPtr duplication);
        private delegate int CreateTexture(IntPtr self, ref TextureInfo info, IntPtr initialData, out IntPtr texture);
        private delegate void DescribeTexture(IntPtr self, out TextureInfo info);
        private delegate int Acquire(IntPtr self, int timeout, out FrameInfo info, out IntPtr resource);
        private delegate int ReleaseFrame(IntPtr self);
        private delegate void CopyRegion(IntPtr self, IntPtr destination, int dstIndex, int x, int y, int z,
            IntPtr source, int srcIndex, ref Box box);
        private delegate int Map(IntPtr self, IntPtr texture, int index, int mode, int flags, out Mapping data);
        private delegate void Unmap(IntPtr self, IntPtr texture, int index);

        private static T Slot<T>(IntPtr instance, int index) where T : class
        {
            IntPtr address = Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), index * IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
        }
        private static void Check(int hr)
        {
            if (hr < 0) throw new COMException("无法捕获显示器画面。", hr);
        }
        private static void Release(ref IntPtr ptr)
        {
            if (ptr != IntPtr.Zero) Marshal.Release(ptr);
            ptr = IntPtr.Zero;
        }

        private IntPtr device, context, duplication, staging;
        private Box box;
        private Acquire acquire;
        private ReleaseFrame releaseFrame;
        private CopyRegion copy;
        private Map map;
        private Unmap unmap;

        public DesktopFrames(Rectangle region)
        {
            IntPtr factory = IntPtr.Zero, adapter = IntPtr.Zero, output = IntPtr.Zero;
            try
            {
                Guid iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
                Check(CreateDXGIFactory1(ref iid, out factory));
                Enumerate adapters = Slot<Enumerate>(factory, 12);
                for (int i = 0; ; i++)
                {
                    Check(adapters(factory, i, out adapter));
                    Enumerate outputs = Slot<Enumerate>(adapter, 7);
                    for (int j = 0; ; j++)
                    {
                        int hr = outputs(adapter, j, out output);
                        if (hr == NotFound) break;
                        Check(hr);
                        OutputInfo info;
                        Check(Slot<DescribeOutput>(output, 7)(output, out info));
                        if (info.Attached != 0 && info.Rotation == 1 && info.Desktop.Bounds.Contains(region))
                        {
                            region.Offset(-info.Desktop.Left, -info.Desktop.Top);
                            Initialize(adapter, output, region);
                            return;
                        }
                        Release(ref output);
                    }
                    Release(ref adapter);
                }
            }
            catch { Dispose(); throw; }
            finally { Release(ref output); Release(ref adapter); Release(ref factory); }
        }

        private void Initialize(IntPtr adapter, IntPtr output, Rectangle crop)
        {
            int featureLevel;
            Check(D3D11CreateDevice(adapter, 0, IntPtr.Zero, 0, IntPtr.Zero, 0, 7, out device, out featureLevel, out context));
            Guid iid = new Guid("00cddea8-939b-4b83-a340-a685226666cc");
            IntPtr output1;
            Check(Marshal.QueryInterface(output, ref iid, out output1));
            try { Check(Slot<Duplicate>(output1, 22)(output1, device, out duplication)); }
            finally { Release(ref output1); }
            acquire = Slot<Acquire>(duplication, 8);
            releaseFrame = Slot<ReleaseFrame>(duplication, 14);
            PrepareTexture(crop);
        }

        private void PrepareTexture(Rectangle crop)
        {
            box = new Box { Left = crop.Left, Right = crop.Right, Top = crop.Top, Bottom = crop.Bottom, Back = 1 };
            TextureInfo info = new TextureInfo {
                Width = crop.Width, Height = crop.Height, Mips = 1, ArraySize = 1,
                Format = Bgra8, SampleCount = 1, Usage = Staging, Access = CpuRead
            };
            Check(Slot<CreateTexture>(device, 5)(device, ref info, IntPtr.Zero, out staging));
            copy = Slot<CopyRegion>(context, 46);
            map = Slot<Map>(context, 14);
            unmap = Slot<Unmap>(context, 15);
        }

        public Bitmap Read()
        {
            FrameInfo frame;
            IntPtr resource;
            int hr = acquire(duplication, 20, out frame, out resource);
            if (hr == Timeout) return null;
            Check(hr);
            IntPtr texture = IntPtr.Zero;
            try
            {
                if (frame.Protected != 0) throw new InvalidOperationException("当前画面包含受保护内容，请使用手动测量。");
                if (frame.LastPresent == 0) return null; // Pointer-only update.
                Guid iid = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
                Check(Marshal.QueryInterface(resource, ref iid, out texture));
                return ReadTexture(texture);
            }
            finally
            {
                Release(ref texture);
                Release(ref resource);
                releaseFrame(duplication);
            }
        }

        private Bitmap ReadTexture(IntPtr texture)
        {
            TextureInfo info;
            Slot<DescribeTexture>(texture, 10)(texture, out info);
            if (info.Format != Bgra8 || box.Right > info.Width || box.Bottom > info.Height)
                throw new COMException("显示输出格式或分辨率已改变。");
            copy(context, staging, 0, 0, 0, 0, texture, 0, ref box);
            Mapping data;
            Check(map(context, staging, 0, 1, 0, out data)); // D3D11_MAP_READ
            try
            {
                using (Bitmap source = new Bitmap(box.Right - box.Left, box.Bottom - box.Top,
                    data.Pitch, PixelFormat.Format32bppRgb, data.Bytes)) return Scale(source);
            }
            finally { unmap(context, staging, 0); }
        }

        public void Dispose()
        {
            Release(ref staging);
            Release(ref duplication);
            Release(ref context);
            Release(ref device);
        }
    }
}
