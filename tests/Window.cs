using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Xna.Framework;
using MagickaFix;

// Exercise XNA's real WinForms window and D3D9 device without starting Magicka.
internal sealed class WindowTest : Game
{
    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr kind, IntPtr icon);

    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private static void CheckIcons(Form form)
    {
        const int WM_GETICON = 0x7f;
        foreach (int kind in new[] { 0, 1 })
        {
            IntPtr handle = SendMessage(form.Handle, WM_GETICON, new IntPtr(kind), IntPtr.Zero);
            Check(handle != IntPtr.Zero, "Missing icon " + kind);
            using (Icon icon = Icon.FromHandle(handle))
            using (Bitmap bitmap = icon.ToBitmap())
            {
                int visible = 0;
                for (int x = 0; x < bitmap.Width; x++)
                    for (int y = 0; y < bitmap.Height; y++)
                        if (bitmap.GetPixel(x, y).A > 64) visible++;
                Check(visible > bitmap.Width * bitmap.Height / 4, "Empty icon " + kind);
            }
        }
    }

    private static void Resize(GraphicsDeviceManager manager, Size size)
    {
        manager.PreferredBackBufferWidth = size.Width;
        manager.PreferredBackBufferHeight = size.Height;
        manager.ApplyChanges();
        var p = manager.GraphicsDevice.PresentationParameters;
        Check(!p.IsFullScreen && p.BackBufferWidth == size.Width && p.BackBufferHeight == size.Height,
            "Unexpected back buffer");
    }

    private void Exercise(bool framed)
    {
        var manager = new GraphicsDeviceManager(this);
        var form = (Form)Control.FromHandle(Window.Handle);
        var screen = Screen.FromControl(form).Bounds;
        var smaller = new Size(screen.Width / 2, screen.Height / 2);
        var frame = form.FormBorderStyle;
        Resize(manager, smaller);
        form.ShowIcon = false;
        Display.AttachWindow(form, manager);
        Check(form.ShowIcon && form.ShowInTaskbar, "Taskbar icon disabled");
        CheckIcons(form);
        for (int pass = 0; pass < 2; ++pass)
        {
            Resize(manager, screen.Size);
            if (framed) Check(form.FormBorderStyle == frame, "Ignored framed option");
            else
            {
                Check(form.FormBorderStyle == FormBorderStyle.None, "Frame still present");
                Check(form.Bounds == screen && form.ClientSize == screen.Size, "Clipped client area");
            }
            CheckIcons(form);
            Resize(manager, smaller);
            Check(form.FormBorderStyle == frame && form.ClientSize == smaller, "Window frame lost");
            CheckIcons(form);
        }
        // Removal succeeds only if the real HWND still holds our exact AppUserModelID.
        var identity = typeof(Display).Assembly.GetType("MagickaFix.Taskbar", true)
            .GetMethod("SetIdentity", BindingFlags.Static | BindingFlags.NonPublic);
        Check(!(bool)identity.Invoke(null, new object[] { form.Handle, true }), "Overwrote a taskbar identity");
        Check((bool)identity.Invoke(null, new object[] { form.Handle, false }), "Taskbar identity missing");
        Check((bool)identity.Invoke(null, new object[] { form.Handle, true }), "Taskbar identity not cleared");
        if (!framed)
        {
            // Exercise the real UI timer without putting a test window on the desktop.
            typeof(Form).GetMethod("OnShown", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(form, new object[] { EventArgs.Empty });
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 3500)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(20);
            }
            Check(!(bool)identity.Invoke(null, new object[] { form.Handle, false }), "Taskbar refresh missing");
            Check((bool)identity.Invoke(null, new object[] { form.Handle, true }), "Unexpected taskbar identity");
            Check((bool)identity.Invoke(null, new object[] { form.Handle, false }), "Identity cleanup failed");
            CheckIcons(form);
        }
        Console.WriteLine("XNA window OK, desktop {0}x{1}, framed override {2}, two icons and taskbar identity.",
            screen.Width, screen.Height, framed);
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            SetProcessDPIAware();
            using (var test = new WindowTest())
                test.Exercise(Array.IndexOf(args, "-magicka-framed") >= 0);
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
