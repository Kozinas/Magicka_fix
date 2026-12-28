using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

[assembly: AssemblyTitle("Magicka Fix")]
[assembly: AssemblyProduct("Magicka Fix")]
[assembly: AssemblyCompany("Kozinas")]
[assembly: AssemblyVersion("1.0.2.0")]
[assembly: InternalsVisibleTo("SetupTests")]

namespace MagickaFix.Build
{
    internal static class Setup
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        internal static readonly string VersionText = typeof(Setup).Assembly.GetName().Version.ToString(3);
        private static Assembly cecil;
        internal static void Initialize()
        {
            Setup.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (Stream s = typeof(Setup).Assembly.GetManifestResourceStream("Mono.Cecil.dll"))
            using (var reader = new BinaryReader(s))
                cecil = Assembly.Load(reader.ReadBytes((int)s.Length));
            AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e) {
                return e.Name == cecil.FullName ? cecil : null;
            };
        }

        [STAThread]
        private static void Main(string[] args)
        {
            try
            {
                Initialize();
                string path = args.Length == 2 && args[0] == "--folder" ? Path.GetFullPath(args[1]) : null;
                Application.Run(new SetupWindow(path));
            }
            catch (Exception error)
            {
                MessageBox.Show(error.Message, "Magicka Fix", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    internal sealed class SetupWindow : Form
    {
        private static readonly Color Ink = Color.FromArgb(27, 34, 54);
        private static readonly Color Muted = Color.FromArgb(82, 96, 117);
        private static readonly Color Accent = Color.FromArgb(101, 62, 189);
        private static readonly Color Good = Color.FromArgb(15, 112, 81);
        private static readonly Color Issue = Color.FromArgb(160, 67, 22);
        private static readonly Color Paper = Color.FromArgb(244, 245, 250);
        private readonly Label path, heading, explanation, build, net, xna;
        private readonly Button browse, primary, secondary, recheck, details;
        private readonly ProgressBar progress;
        private readonly Func<bool> checkNet, checkXna;
        private readonly Func<ProcessStartInfo, Process> startSteam;
        private string folder, report = "";
        private bool busy;
        private Action next;

        internal SetupWindow(string initial) : this(initial, Requirements.Net35, Requirements.Xna31) { }

        internal SetupWindow(string initial, Func<bool> netProbe, Func<bool> xnaProbe,
                             Func<ProcessStartInfo, Process> steamLauncher = null)
        {
            startSteam = steamLauncher ?? Process.Start;
            checkNet = netProbe;
            checkXna = xnaProbe;
            folder = initial;
            AutoScaleMode = AutoScaleMode.None;
            Text = "Magicka Fix";
            Icon = Icon.ExtractAssociatedIcon(typeof(Setup).Assembly.Location);
            BackColor = Paper;
            ClientSize = new Size(650, 508);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            var banner = Box(0, 0, 650, 88, Ink);
            Caption(banner, "Magicka Fix", 25, 11, 350, 43, 21, Color.White, true);
            Caption(banner, "Unofficial patch for Magicka 1.10.4.2", 28, 54, 460, 22, 10, Color.Lavender, false);
            Caption(banner, "STEAM   /   " + Setup.VersionText, 469, 31, 152, 26, 10, Color.FromArgb(246, 201, 114), true)
                .TextAlign = ContentAlignment.MiddleRight;
            Caption(this, "Game folder", 28, 104, 270, 23, 10, Ink, true);
            path = Caption(this, "", 28, 129, 472, 27, 10, Muted, false);
            path.AutoEllipsis = true;
            browse = ButtonAt("Browse...", 510, 112, 112, 40, false, Browse);
            var card = Box(28, 171, 594, 118, Color.White);
            build = Row(card, "Game files", 8);
            net = Row(card, ".NET Framework 3.5", 42);
            xna = Row(card, "XNA Framework 3.1", 76);
            heading = Caption(this, "", 28, 301, 594, 31, 14, Ink, true);
            explanation = Caption(this, "", 28, 336, 594, 53, 10, Muted, false);
            explanation.TextAlign = ContentAlignment.TopLeft;
            explanation.AutoEllipsis = true;
            progress = new ProgressBar { Bounds = new Rectangle(28, 390, 594, 5),
                Style = ProgressBarStyle.Marquee, Visible = false };
            Controls.Add(progress);
            details = ButtonAt("Copy details", 28, 411, 123, 42, false, CopyDetails);
            recheck = ButtonAt("Check again", 160, 411, 120, 42, false, delegate { Check(null); });
            secondary = ButtonAt("Restore", 330, 411, 110, 42, false, Restore);
            primary = ButtonAt("Install patch", 450, 411, 172, 42, true, delegate { if (next != null) next(); });
            var about = new LinkLabel { Text = "About and licenses", LinkColor = Accent, AutoSize = true,
                Font = new Font("Segoe UI", 9), Location = new Point(28, 473) };
            about.LinkClicked += About;
            Controls.Add(about);
            Caption(this, "Saves and graphics settings stay unchanged.", 200, 468, 422, 26, 9, Muted, false)
                .TextAlign = ContentAlignment.MiddleRight;
            float scale;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            Scale(new SizeF(scale, scale));
            if (Height > Screen.PrimaryScreen.WorkingArea.Height)
            {
                AutoScroll = true;
                AutoScrollMinSize = ClientSize;
                Height = Screen.PrimaryScreen.WorkingArea.Height;
                Width += SystemInformation.VerticalScrollBarWidth;
            }
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
            };
            Shown += delegate { Check(null); };
        }

        private Panel Box(int left, int top, int width, int height, Color color)
        {
            var box = new Panel { Bounds = new Rectangle(left, top, width, height), BackColor = color };
            Controls.Add(box);
            return box;
        }

        private Label Caption(Control parent, string text, int x, int y, int width, int height,
                              float size, Color color, bool bold)
        {
            var label = new Label { Text = text, UseMnemonic = false, ForeColor = color,
                Bounds = new Rectangle(x, y, width, height), TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular) };
            parent.Controls.Add(label);
            return label;
        }

        private Label Row(Control parent, string text, int top)
        {
            Caption(parent, text, 16, top, 235, 32, 10, Ink, false);
            var label = Caption(parent, "Checking...", 255, top, 320, 32, 10, Muted, true);
            label.TextAlign = ContentAlignment.MiddleRight;
            return label;
        }

        private Button ButtonAt(string text, int x, int y, int width, int height, bool main, EventHandler onClick)
        {
            var b = new Button { Text = text, Bounds = new Rectangle(x, y, width, height),
                FlatStyle = FlatStyle.Flat, BackColor = main ? Accent : Color.White, Cursor = Cursors.Hand,
                ForeColor = main ? Color.White : Ink, Font = new Font("Segoe UI", 10, FontStyle.Bold) };
            b.FlatAppearance.BorderSize = main ? 0 : 1;
            b.FlatAppearance.BorderColor = Color.FromArgb(210, 214, 228);
            b.Click += onClick;
            Controls.Add(b);
            return b;
        }

        private static void Result(Label item, string text, bool ok)
        {
            item.Text = text;
            item.ForeColor = ok ? Good : Issue;
        }

        private void Offer(string title, string message, string button, Action action)
        {
            heading.Text = title;
            explanation.Text = message;
            primary.Text = button;
            primary.Enabled = action != null;
            next = action;
        }

        internal void Check(string success)
        {
            report = "";
            details.Text = "Copy details";
            secondary.Visible = false;
            try
            {
                if (String.IsNullOrEmpty(folder)) folder = GameLocation.Find();
                path.Text = folder ?? "Select Magicka.exe from your Steam library";
                bool hasNet = checkNet(), hasXna = checkXna();
                Result(net, hasNet ? "Installed" : "Windows setup required", hasNet);
                Result(xna, hasXna ? "Installed" : "Setup required", hasXna);
                Result(build, "Not found", false);
                if (String.IsNullOrEmpty(folder) || !File.Exists(Path.Combine(folder, Rewrite.Exe)))
                {
                    Offer("Locate Magicka", "Choose Magicka.exe in Steam's game folder. You can leave this installer in Downloads.",
                        "Select game", delegate { Browse(null, null); });
                    return;
                }
                Result(build, "Check failed", false);
                var state = new Installer(folder).Inspect();
                bool running = Process.GetProcessesByName("Magicka").Length > 0;
                bool installed = state == InstallState.Current;
                bool partial = state == InstallState.Partial;
                Result(build, partial ? "Incomplete installation" : installed ? "Patched and verified" :
                    state == InstallState.Earlier ? "Update available" : "Compatible", !partial);
                secondary.Visible = state != InstallState.Clean;
                secondary.Enabled = !running;
                if (running)
                    Offer("Magicka is running", "Close the game and select Check again. The installer will never close your game.",
                        "Game running", null);
                else if (partial)
                    Offer("Restore the previous installation", "The files match a known but incomplete installation. Restore the originals before installing again.",
                        "Restore files", delegate { Restore(null, null); });
                else if (!hasNet || !hasXna)
                {
                    string source = !hasXna ? (Requirements.LocalXna(folder) == null ?
                        " XNA will download from Microsoft." : " XNA is included with the game.") : "";
                    Offer("Set up required components", "Follow the Microsoft prompts. Windows may need permission or internet access." + source,
                        installed ? "Set up now" : "Set up and install", Install);
                }
                else if (installed)
                    Offer(success ?? "Magicka Fix is installed", "All patch files are verified. For borderless play, turn off Fullscreen in the game and select your desktop resolution.",
                        "Play on Steam", Play);
                else
                    Offer(success ?? (state == InstallState.Earlier ? "An update is available" : "Ready to install"),
                        "The installer will back up your original files before applying the patch. Reopen this app to restore them.",
                        state == InstallState.Earlier ? "Update patch" : "Install patch", Install);
            }
            catch (Exception e) { Failure(e); }
        }

        private void Browse(object sender, EventArgs args)
        {
            using (var dialog = new OpenFileDialog { Title = "Select Magicka.exe", Filter = "Magicka|Magicka.exe",
                FileName = "Magicka.exe", CheckFileExists = true, RestoreDirectory = true })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                folder = Path.GetDirectoryName(dialog.FileName);
            }
            Check(null);
        }

        private void Install()
        {
            Run(delegate {
                if (!Requirements.Net35()) { Stage("Setting up .NET Framework 3.5"); Requirements.InstallNet(); }
                if (!Requirements.Xna31()) { Stage("Setting up XNA Framework 3.1"); Requirements.InstallXna(folder); }
                Stage("Installing and verifying files");
                new Installer(folder).Execute("install");
            }, "Installation complete");
        }

        private void Restore(object sender, EventArgs args)
        {
            if (MessageBox.Show(this, "Restore the verified original game files and remove the patch?",
                "Restore Magicka", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Run(delegate { new Installer(folder).Execute("restore"); }, "Original files restored");
        }

        private void Stage(string title)
        {
            BeginInvoke((Action)delegate { heading.Text = title; });
        }

        private void Run(Action work, string success)
        {
            if (busy) return;
            busy = progress.Visible = true;
            browse.Enabled = primary.Enabled = secondary.Enabled = recheck.Enabled = details.Enabled = false;
            heading.Text = "Checking your installation";
            explanation.Text = "Please wait. Complete any Microsoft setup prompts that appear.";
            var worker = new BackgroundWorker();
            worker.DoWork += delegate { work(); };
            worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e) {
                busy = progress.Visible = false;
                browse.Enabled = secondary.Enabled = recheck.Enabled = details.Enabled = true;
                Check(e.Error == null ? success : null);
                if (e.Error != null) Failure(e.Error);
                worker.Dispose();
            };
            worker.RunWorkerAsync();
        }

        private void Failure(Exception e)
        {
            report = e.GetType().Name + " - " + e.Message;
            var native = e as Win32Exception;
            if (native != null && native.NativeErrorCode == 1223)
                Offer("Setup cancelled", "No further steps were taken. Select Check again to retry.", "Check again", delegate { Check(null); });
            else if (e is UnauthorizedAccessException && !String.IsNullOrEmpty(folder))
                Offer("Windows denied access", "The game folder may need administrator permission. Reopen this installer with permission, then check the selected folder.",
                    "Reopen as admin", Elevate);
            else if (e is WebException)
                Offer("Microsoft download unavailable", "Check your connection and try again. Game files have not been changed.", "Check again", delegate { Check(null); });
            else if (e is FileNotFoundException || e is DirectoryNotFoundException)
                Offer("A required file is missing", "Check the game folder and backup. Use Copy details for the missing file name. Keep the backup before verifying game files in Steam.",
                    "Select game", delegate { Browse(null, null); });
            else if (e is InvalidDataException || e.Message.StartsWith("File changed", StringComparison.Ordinal))
                Offer("File verification failed", "The installer stopped to protect your files. Check the version and other mods. Use Copy details for the exact file.",
                    "Check again", delegate { Check(null); });
            else
                Offer("Setup stopped", e.Message, "Check again", delegate { Check(null); });
        }

        private void Elevate()
        {
            try
            {
                Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--folder \"" + folder + "\"")
                    { UseShellExecute = true, Verb = "runas" });
                Close();
            }
            catch (Exception e) { Failure(e); }
        }

        private void Play()
        {
            try
            {
                // The shell can reuse an existing Steam process and return no handle.
                var request = new ProcessStartInfo("steam://rungameid/42910") { UseShellExecute = true };
                using (Process steam = startSteam(request)) { }
            }
            catch (Exception e)
            {
                report = e.GetType().Name + " - " + e.Message;
                details.Text = "Copy details";
                Offer("Could not open Steam", "Open Steam, then try again. You can also launch Magicka from your Steam library.",
                    "Try again", Play);
                return;
            }
            Close();
        }

        private void CopyDetails(object sender, EventArgs args)
        {
            try
            {
                Clipboard.SetText("Magicka Fix " + Setup.VersionText + Environment.NewLine + heading.Text + Environment.NewLine +
                    build.Text + " | .NET 3.5 " + net.Text + " | XNA 3.1 " + xna.Text + Environment.NewLine + report);
                details.Text = "Copied";
            }
            catch (ExternalException) { MessageBox.Show(this, report, "Magicka Fix"); }
        }

        private void About(object sender, EventArgs args)
        {
            using (var dialog = new Form { Text = "Magicka Fix | Licenses", Size = new Size(640, 480),
                StartPosition = FormStartPosition.CenterParent, MinimizeBox = false })
            {
                var text = new TextBox { Multiline = true, Dock = DockStyle.Fill, ReadOnly = true,
                    ScrollBars = ScrollBars.Vertical, Font = new Font("Segoe UI", 10), BackColor = Color.White };
                foreach (string name in new[] { "LICENSE", "THIRD-PARTY-NOTICES.txt" })
                    using (var reader = new StreamReader(typeof(Setup).Assembly.GetManifestResourceStream(name)))
                        text.AppendText(reader.ReadToEnd().Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n\r\n");
                text.Select(0, 0);
                dialog.Controls.Add(text);
                dialog.ShowDialog(this);
            }
        }
    }
}
