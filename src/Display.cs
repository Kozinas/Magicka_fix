using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Xna.Framework;

namespace MagickaFix
{
    // One instance per game window. XNA owns the form and all device changes.
    public sealed class Display
    {
        private readonly Form form;
        private readonly GraphicsDeviceManager graphics;
        private readonly FormBorderStyle originalStyle;
        private readonly Timer refresh = new Timer();
        private bool borderless;
        private IntPtr large, small, taskbarWindow;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern uint ExtractIconEx(string path, int index, out IntPtr large,
                                                out IntPtr small, uint count);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr kind, IntPtr icon);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);

        public static void AttachWindow(Form form, GraphicsDeviceManager graphics)
        {
            new Display(form, graphics);
        }

        private Display(Form window, GraphicsDeviceManager manager)
        {
            form = window;
            graphics = manager;
            originalStyle = form.FormBorderStyle;
            form.Disposed += Release;
            if (!Array.Exists(Environment.GetCommandLineArgs(), arg =>
                    String.Equals(arg, "-magicka-framed", StringComparison.OrdinalIgnoreCase)))
                graphics.PreparingDeviceSettings += Prepare;

            // Use the two native sizes from this installation, even if XNA picked a
            // blank shell association. Keep the handles alive until the form closes.
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Magicka.exe");
            ExtractIconEx(path, 0, out large, out small, 1);
            if (large == IntPtr.Zero || small == IntPtr.Zero) return;
            form.ShowIcon = true;
            form.Icon = Icon.FromHandle(large);
            form.HandleCreated += ApplyIcons;
            form.HandleDestroyed += ClearIdentity;
            form.StyleChanged += ApplyIcons;
            form.Shown += WindowShown;
            ApplyIcons(null, EventArgs.Empty);

            // Explorer can cache a generic group icon while the game is loading.
            // Return to the normal Steam group once the window is pumping messages.
            refresh.Interval = 3000;
            refresh.Tick += ClearIdentity;
            if (form.IsHandleCreated && Taskbar.SetIdentity(form.Handle, true))
            {
                taskbarWindow = form.Handle;
                if (form.Visible) refresh.Start();
            }
        }

        private void WindowShown(object sender, EventArgs args)
        {
            ApplyIcons(sender, args);
            if (taskbarWindow != IntPtr.Zero) refresh.Start();
        }

        private void ApplyIcons(object sender, EventArgs args)
        {
            if (!form.IsHandleCreated || form.Disposing || form.IsDisposed) return;
            const int WM_SETICON = 0x80;
            SendMessage(form.Handle, WM_SETICON, IntPtr.Zero, small);
            SendMessage(form.Handle, WM_SETICON, new IntPtr(1), large);
        }

        private void ClearIdentity(object sender, EventArgs args)
        {
            refresh.Stop();
            if (taskbarWindow == IntPtr.Zero) return;
            Taskbar.SetIdentity(taskbarWindow, false);
            taskbarWindow = IntPtr.Zero;
        }

        private void Prepare(object sender, PreparingDeviceSettingsEventArgs args)
        {
            var p = args.GraphicsDeviceInformation.PresentationParameters;
            if (p.IsFullScreen || form.WindowState != FormWindowState.Normal) return;
            var bounds = Screen.FromControl(form).Bounds;
            if (p.BackBufferWidth == bounds.Width && p.BackBufferHeight == bounds.Height)
            {
                // Set the frame before XNA computes the outer size for this buffer.
                form.FormBorderStyle = FormBorderStyle.None;
                form.Bounds = bounds;
                borderless = true;
            }
            else if (borderless)
            {
                form.FormBorderStyle = originalStyle;
                borderless = false;
            }
        }

        private void Release(object sender, EventArgs args)
        {
            graphics.PreparingDeviceSettings -= Prepare;
            form.HandleCreated -= ApplyIcons;
            form.HandleDestroyed -= ClearIdentity;
            form.StyleChanged -= ApplyIcons;
            form.Shown -= WindowShown;
            form.Disposed -= Release;
            refresh.Dispose();
            if (large != IntPtr.Zero) DestroyIcon(large);
            if (small != IntPtr.Zero && small != large) DestroyIcon(small);
        }
    }
}
