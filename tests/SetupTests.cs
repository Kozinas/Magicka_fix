using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using MagickaFix.Build;

internal static class SetupTests
{
    private static void Assert(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private static void Reject(Action action, string reason)
    {
        try { action(); }
        catch (Exception) { return; }
        throw new InvalidOperationException("Expected failure: " + reason);
    }

    private static void Snapshot(Form form, string name)
    {
        if (!form.Visible)
        {
            form.ShowInTaskbar = false;
            form.Opacity = 0;
            form.Show();
            Application.DoEvents();
        }
        using (var bitmap = new Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
            bitmap.Save(name + ".png");
        }
    }

    private static string[] Hashes(string path)
    {
        return Rewrite.Originals.Select(file => Rewrite.Hash(Path.Combine(path, file))).ToArray();
    }

    private static void InstallFromWindow(string game, string action)
    {
        int requests = 0;
        bool retry = action == "Update patch";
        bool closed = false;
        using (var form = new SetupWindow(game, () => true, () => true, request =>
        {
            Assert(request.FileName == "steam://rungameid/42910" && request.UseShellExecute,
                "Unexpected Steam launch request");
            requests++;
            if (retry && requests == 1) throw new System.ComponentModel.Win32Exception(1155);
            return null; // A running Steam client can handle the request without a new process.
        }))
        {
            form.ShowInTaskbar = false;
            form.Opacity = 0;
            form.Show();
            Application.DoEvents();
            Snapshot(form, action == "Update patch" ? "upgrade" : "ready");
            form.FormClosed += delegate { closed = true; };
            var install = form.Controls.OfType<Button>().Single(b => b.Text == action);
            if (action != "Play on Steam")
            {
                install.PerformClick();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (!install.Enabled && clock.ElapsedMilliseconds < 30000)
                {
                    Thread.Sleep(20);
                    Application.DoEvents();
                }
            }
            Snapshot(form, "installed");
            Assert(requests == 0 && !closed && install.Text == "Play on Steam", action + " button failed");
            install.PerformClick();
            Application.DoEvents();
            if (retry)
            {
                Assert(!closed && form.Visible && requests == 1 && install.Text == "Try again",
                    "Failed launch did not keep the installer open for retry");
                Snapshot(form, "retry");
                install.PerformClick();
                Application.DoEvents();
            }
            Assert(closed && form.IsDisposed && requests == (retry ? 2 : 1), "Installer did not close after Steam handoff for " + action +
                " (closed=" + closed + ", disposed=" + form.IsDisposed + ", requests=" + requests + ")");
            Console.WriteLine("PASS: simulated Steam handoff and automatic close after " + action +
                (retry ? " including a failed request and retry" : ""));
        }
    }

    private static void SetOriginalExe(string game, string source, bool withLaa)
    {
        // Only the isolated copy is modified. Verify each fixture against the supported hashes.
        string file = Path.Combine(game, Rewrite.Exe);
        byte[] bytes = File.ReadAllBytes(Path.Combine(source, Rewrite.Exe));
        int flags = BitConverter.ToInt32(bytes, 60) + 22;
        bytes[flags] = (byte)((bytes[flags] & ~32) | (withLaa ? 32 : 0));
        File.WriteAllBytes(file, bytes);
        Assert(Rewrite.Hash(file) == (withLaa ? Rewrite.WithLaa : Rewrite.Stock), "Unexpected EXE fixture");
    }

    private static void CheckSteamRecovery(string game, string source)
    {
        var tool = new Installer(game);
        string local = Path.Combine(game, "Magicka_fix", ".local");
        string marker = Path.Combine(local, "active.txt");
        string runtime = Path.Combine(game, Rewrite.Runtime);
        SetOriginalExe(game, source, true);
        tool.Execute("install");
        string old = File.ReadAllText(marker);
        string backup = Path.Combine(local, "backups", old, "original");
        string[] previous = Hashes(backup);
        foreach (string file in Rewrite.Originals)
            File.Copy(Path.Combine(source, file), Path.Combine(game, file), true);
        SetOriginalExe(game, source, false);
        var stock = Hashes(game);
        var runtimeHash = Rewrite.Hash(runtime);
        Assert(tool.Inspect() == InstallState.Partial && tool.Execute("status").Contains("Run Install"),
            "Steam validation with a different LAA flag was not recognized");
        using (var form = new SetupWindow(game))
        {
            Snapshot(form, "steam-restored");
            Assert(form.Controls.OfType<Button>().Count(b => b.Text == "Install patch" && b.Enabled) == 1,
                "Expected the existing Install patch button");
            Assert(form.Controls.OfType<Button>().Any(b => b.Text == "Restore" && b.Visible && b.Enabled),
                "Restore unavailable after Steam verification");
            form.Close();
        }
        Assert(stock.SequenceEqual(Hashes(game)) && runtimeHash == Rewrite.Hash(runtime) &&
            old == File.ReadAllText(marker), "Inspecting or closing setup changed the installation");

        foreach (string file in new[] { Rewrite.Exe, Rewrite.Render, Rewrite.Runtime })
        {
            string path = Path.Combine(game, file);
            byte[] saved = File.ReadAllBytes(path);
            File.AppendAllText(path, "unknown");
            var changed = Hashes(game);
            string changedRuntime = Rewrite.Hash(runtime);
            Reject(delegate { tool.Execute("install"); }, "Unknown file during reinstall");
            Reject(delegate { tool.Execute("restore"); }, "Unknown file during recovery");
            Assert(changed.SequenceEqual(Hashes(game)) && changedRuntime == Rewrite.Hash(runtime) &&
                File.ReadAllText(marker) == old, "Overwrote an unrecognized file");
            File.WriteAllBytes(path, saved);
        }
        using (File.OpenRead(runtime))
            Reject(delegate { tool.Execute("install"); }, "Locked previous runtime");
        Assert(old == File.ReadAllText(marker) && stock.SequenceEqual(Hashes(game)) &&
            runtimeHash == Rewrite.Hash(runtime), "Failed cleanup damaged the Steam installation");
        InstallFromWindow(game, "Install patch");
        string current = File.ReadAllText(marker);
        Assert(tool.Inspect() == InstallState.Current && old != current, "Reinstall did not complete");
        Assert(previous.SequenceEqual(Hashes(backup)), "Previous backup was modified");
        Assert(stock.SequenceEqual(Hashes(Path.Combine(local, "backups", current, "original"))),
            "New backup should preserve the Steam-restored EXE");
        tool.Execute("restore");
        Assert(stock.SequenceEqual(Hashes(game)) && !File.Exists(runtime), "Stock rollback mismatch");

        // Steam can also restore the same stock EXE with a missing runtime.
        tool.Execute("install");
        SetOriginalExe(game, source, false);
        File.Delete(runtime);
        tool.Execute("install");
        Assert(tool.Inspect() == InstallState.Current, "Mixed files or missing runtime were not repaired");
        SetOriginalExe(game, source, true);
        tool.Execute("restore");
        Assert(Rewrite.Hash(Path.Combine(game, Rewrite.Exe)) == Rewrite.WithLaa && !File.Exists(runtime),
            "Restore discarded a supported LAA-only EXE");
        File.Copy(Path.Combine(source, Rewrite.Exe), Path.Combine(game, Rewrite.Exe), true);
        Assert(Hashes(source).SequenceEqual(Hashes(game)), "Recovery fixture was not reset");
        Console.WriteLine("PASS: Steam verification, same Install button, protected files, backups and rollback");
    }

    private static void CheckUpgrade(string game, string source)
    {
        var tool = new Installer(game);
        Assert(tool.Inspect() == InstallState.Earlier, "Previous release was not detected");
        string local = Path.Combine(game, "Magicka_fix", ".local");
        string marker = Path.Combine(local, "active.txt");
        string previous = File.ReadAllText(marker);
        InstallFromWindow(game, "Update patch");
        Assert(tool.Inspect() == InstallState.Current && tool.Execute("status").Contains("Co-op hooks verified") &&
            Rewrite.HasModelCleanup(Path.Combine(game, Rewrite.Exe)) &&
            Rewrite.HasGeometryCleanup(Path.Combine(game, Rewrite.Render)) &&
            Rewrite.HasChapterCleanup(Path.Combine(game, Rewrite.Exe)) &&
            Rewrite.HasEffectFactory(Path.Combine(game, Rewrite.Runtime)) &&
            Rewrite.HasRendererEffects(Path.Combine(game, Rewrite.Render)) &&
            Rewrite.HasContentEffects(Path.Combine(game, Rewrite.Exe), Path.Combine(game, Rewrite.Render)),
            "Upgraded installation lacks a runtime fix");
        Assert(File.ReadAllText(marker) != previous &&
            Directory.Exists(Path.Combine(local, "backups", previous, "original")), "Previous backup lost");
        tool.Execute("restore");
        Assert(Hashes(source).SequenceEqual(Hashes(game)) && !File.Exists(Path.Combine(game, Rewrite.Runtime)),
            "Upgrade restoration mismatch");
        Console.WriteLine("PASS: GUI upgrade, shared shaders, effect factory, chapter cleanup, model cleanup and co-op checks, previous backup and exact restoration");
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Setup.Initialize();
            var root = Path.GetFullPath(args[0]);
            var game = Path.Combine(root, "Second library", "steamapps", "common", "Magicka");
            if (args.Length == 4 && args[3] == "upgrade")
            {
                CheckUpgrade(game, args[1]);
                var existing = new Installer(game);
                existing.Execute("install");
                Assert(existing.Inspect() == InstallState.Current, "Installation should be current");
                var before = Hashes(game);
                var runtime = Rewrite.Hash(Path.Combine(game, Rewrite.Runtime));
                InstallFromWindow(game, "Play on Steam");
                Assert(before.SequenceEqual(Hashes(game)) && runtime == Rewrite.Hash(Path.Combine(game, Rewrite.Runtime)),
                    "Launching changed the installed files");
                existing.Execute("restore");
                Assert(Hashes(args[1]).SequenceEqual(Hashes(game)), "Existing installation restore mismatch");
                Console.WriteLine("PASS: current patch works without repatching");
            }
            string steam = Path.Combine(root, "Steam");
            Console.WriteLine("Detected local Steam game: " + (GameLocation.Find() != null));
            Assert(GameLocation.InSteam(steam) == game, "Secondary Steam library with spaces");
            Assert(GameLocation.InSteam(Path.Combine(root, "Empty")) == null, "Missing Steam directory");
            Assert(!Requirements.Xna31(root), "Missing XNA directory");
            Assert(!Requirements.TrustedXna(Path.Combine(root, "Fake.msi")), "Non-Microsoft package accepted");
            Assert(Requirements.LocalXna(game) == null, "Missing package accepted");
            Assert(Requirements.Net35() && Requirements.Xna31(), "Local runtime detection");
            foreach (int code in new[] { 1602, 1223, 1618, 1641, 3010, 1603 })
                Reject(delegate { Requirements.CheckExit(code); }, "MSI status " + code);
            Requirements.CheckExit(0);
            Console.WriteLine("PASS: Steam library discovery, missing XNA, package and exit checks");

            Assembly package = typeof(Setup).Assembly;
            string[] names = package.GetManifestResourceNames();
            Assert(names.Length == 4 && new[] { "Mono.Cecil.dll", "MagickaFix.dll", "LICENSE",
                "THIRD-PARTY-NOTICES.txt" }.All(names.Contains), "Embedded resources");
            var original = Hashes(game);
            var tool = new Installer(game);
            Assert(tool.Inspect() == InstallState.Clean, "Clean copy not recognized");
            using (var missing = new SetupWindow(game, () => false, () => false))
            {
                Snapshot(missing, "missing");
                Assert(missing.Controls.OfType<Button>().Any(b => b.Text == "Set up and install"), "No component prompt");
                Assert(missing.Controls.OfType<Label>().Any(l => l.Text.Contains("download from Microsoft")), "Missing XNA fallback");
            }
            var bundled = Path.Combine(game, "Dependencies", "xnafx31_redist.msi");
            Directory.CreateDirectory(Path.GetDirectoryName(bundled));
            File.Copy(args[2], bundled);
            Assert(Requirements.LocalXna(game) == bundled, "Unknown XNA package");
            using (var missing = new SetupWindow(game, () => true, () => false))
            {
                Snapshot(missing, "bundled");
                Assert(missing.Controls.OfType<Label>().Any(l => l.Text.Contains("included with the game")), "Missing bundled XNA prompt");
            }
            File.AppendAllText(bundled, "changed");
            Assert(Requirements.LocalXna(game) == null, "Tampered XNA package accepted");
            Assert(original.SequenceEqual(Hashes(game)), "Check changed the game");
            InstallFromWindow(game, "Install patch");
            Assert(tool.Inspect() == InstallState.Current, "GUI installation incomplete");
            var patched = Hashes(game);
            tool.Execute("install");
            Assert(patched.SequenceEqual(Hashes(game)), "Repeated installation modified files");
            File.Copy(Path.Combine(args[1], Rewrite.Animation), Path.Combine(game, Rewrite.Animation), true);
            Assert(tool.Inspect() == InstallState.Partial, "Interrupted patch undetected");
            tool.Execute("restore");
            Assert(original.SequenceEqual(Hashes(game)) && !File.Exists(Path.Combine(game, Rewrite.Runtime)), "Rollback mismatch");
            CheckSteamRecovery(game, args[1]);
            using (File.OpenRead(Path.Combine(game, Rewrite.Render)))
                Reject(delegate { tool.Execute("install"); }, "Locked DLL");
            Assert(original.SequenceEqual(Hashes(game)) && tool.Inspect() == InstallState.Clean, "Locked DLL rollback");
            File.AppendAllText(Path.Combine(game, Rewrite.Exe), "new build");
            var changed = Hashes(game);
            Reject(delegate { tool.Execute("install"); }, "Changed executable");
            Assert(changed.SequenceEqual(Hashes(game)), "Unknown build changed");
            using (var form = new SetupWindow(game))
            {
                form.Check(null);
                Snapshot(form, "unsupported");
                Assert(!form.Controls.OfType<Button>().Any(b => b.Text == "Install patch"), "Unknown build enabled Install");
            }
            Console.WriteLine("PASS: embedded payload, GUI install, repeated install, interrupted state, restore, locked file, unknown build");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
