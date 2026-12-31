using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace MagickaFix.Build
{
    internal enum InstallState { Clean, Earlier, Current, Partial }

    internal sealed class Installer
    {
        // Install the runtime first and the executable last. Restore in reverse order.
        static readonly string[] Legacy = { Rewrite.Runtime, Rewrite.Animation, Rewrite.Render, Rewrite.Exe };
        static readonly string[] Current = { Rewrite.Runtime, Rewrite.Animation, Rewrite.Render,
            Rewrite.Api, Rewrite.Transport, Rewrite.Exe };
        string[] Files = Current;
        readonly string game, local, active;
        string backup;

        internal Installer(string directory)
        {
            game = Path.GetFullPath(directory);
            local = Path.Combine(game, "Magicka_fix", ".local");
            active = Path.Combine(local, "active.txt");
        }
        string Live(string name) { return Path.Combine(game, name); }
        string Before(string name) { return Path.Combine(backup, "original", name); }
        string After(string name) { return Path.Combine(backup, "patched", name); }

        void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        void NotRunning()
        {
            Require(Process.GetProcessesByName("Magicka").Length == 0, "Close Magicka first.");
        }

        void CheckClean()
        {
            foreach (string name in Rewrite.Originals)
                Rewrite.CheckSource(name, Rewrite.Hash(Live(name)));
            Require(!File.Exists(Live(Rewrite.Runtime)), "Unmanaged MagickaFix.dll found.");
        }

        string Fingerprint(string name)
        {
            return File.Exists(name) ? Rewrite.Hash(name) : "-";
        }

        void SetBackup(string id)
        {
            backup = Path.Combine(local, "backups", Guid.ParseExact(id, "N").ToString("N"));
        }

        void SelectBackupFormat()
        {
            // The previous release stored four checksums and no GameSparks files.
            // Never interpret a truncated new manifest as a legacy installation.
            var manifest = File.ReadAllLines(Path.Combine(backup, "sha256.txt"));
            if (manifest.Length != Legacy.Length) return;
            foreach (string name in new[] { Rewrite.Api, Rewrite.Transport })
                Require(!File.Exists(Before(name)) && !File.Exists(After(name)), "Truncated backup manifest.");
            Files = Legacy;
        }

        // Only fixed names are used. The saved checksums protect against accidental
        // changes to a backup, partial Steam updates and a second mod overwriting a file.
        void VerifyBackup()
        {
            var expected = File.ReadAllLines(Path.Combine(backup, "sha256.txt"));
            Require(expected.Length == Files.Length, "Incomplete backup manifest.");
            foreach (string name in Files.Where(n => n != Rewrite.Runtime))
                Rewrite.CheckSource(name, Rewrite.Hash(Before(name)));
            Require(!File.Exists(Before(Rewrite.Runtime)), "Invalid backup state.");
            for (int i = 0; i < Files.Length; i++)
                Require(Rewrite.Hash(After(Files[i])) == expected[i], "Changed patch backup: " + Files[i]);
            Require(Rewrite.CheckLaa(After(Rewrite.Exe), false), "Missing LAA flag.");
        }

        // Return the exact unpatched EXE found during verification, if any.
        // Steam can replace an original with the 4 GB flag with the stock executable.
        string CheckKnownFiles()
        {
            VerifyBackup();
            string originalExe = null;
            foreach (string name in Files)
            {
                string hash = Fingerprint(Live(name));
                if (name == Rewrite.Exe && Rewrite.SupportedOriginalExe(hash))
                {
                    originalExe = hash;
                    continue;
                }
                Require(hash == Fingerprint(Before(name)) || hash == Rewrite.Hash(After(name)),
                    "File changed outside this installation: " + name + ". No automatic overwrite.");
            }
            return originalExe;
        }

        bool Installed()
        {
            return Files.All(name => Fingerprint(Live(name)) == Rewrite.Hash(After(name)));
        }

        void Replace(string name, bool install)
        {
            string live = Live(name);
            string from = install ? Before(name) : After(name);
            string to = install ? After(name) : Before(name);
            string desired = Fingerprint(to);
            if (Fingerprint(live) == desired) return;
            string pending = Path.Combine(backup, Guid.NewGuid().ToString("N") + ".tmp");
            if (desired != "-")
            {
                File.Copy(to, pending);
                Require(Rewrite.Hash(pending) == desired, "Copy verification failed: " + name);
            }
            Require(Fingerprint(live) == Fingerprint(from), "File changed before replacement: " + name);
            if (desired == "-") File.Move(live, pending);
            else if (!File.Exists(live)) File.Move(pending, live);
            else File.Replace(pending, live, null);
            Require(Fingerprint(live) == desired, "Verification failed: " + name);
        }

        void Restore()
        {
            NotRunning();
            string originalExe = CheckKnownFiles();
            // Keep a verified, already restored EXE in place. A reinstall backs up
            // this exact version, while the earlier backup stays in its own folder.
            foreach (string name in Files.Reverse())
            {
                if (name == Rewrite.Exe && originalExe != null) continue;
                Replace(name, false);
            }
            Require(Files.All(n => Fingerprint(Live(n)) ==
                (n == Rewrite.Exe && originalExe != null ? originalExe : Fingerprint(Before(n)))),
                "Restore incomplete.");
            File.Move(active, Path.Combine(backup, "restored.txt"));
        }

        void Install()
        {
            NotRunning();
            CheckClean();
            string id = Guid.NewGuid().ToString("N");
            SetBackup(id);
            string original = Directory.CreateDirectory(Path.Combine(backup, "original")).FullName;
            string patched = Directory.CreateDirectory(Path.Combine(backup, "patched")).FullName;
            foreach (string name in Rewrite.Originals) File.Copy(Live(name), Before(name));
            Rewrite.Stage(original, patched);
            File.WriteAllLines(Path.Combine(backup, "sha256.txt"),
                Files.Select(n => Rewrite.Hash(After(n))).ToArray());
            CheckKnownFiles();
            NotRunning();
            Require(Files.All(n => Fingerprint(Live(n)) == Fingerprint(Before(n))), "Game changed during staging.");
            string marker = Path.Combine(backup, "ready.txt");
            File.WriteAllText(marker, id);
            File.Move(marker, active);
            try
            {
                foreach (string name in Files) Replace(name, true);
                Require(Installed(), "Incomplete installation.");
            }
            catch
            {
                Console.Error.WriteLine("Installation interrupted. Restoring originals.");
                Restore();
                throw;
            }
        }

        internal InstallState Inspect()
        {
            Files = Current;
            if (!File.Exists(active))
            {
                CheckClean();
                return InstallState.Clean;
            }
            SetBackup(File.ReadAllText(active));
            SelectBackupFormat();
            CheckKnownFiles();
            if (!Installed()) return InstallState.Partial;
            if (Files == Legacy || !Rewrite.HasSocketCleanup(After(Rewrite.Transport)) ||
                !Rewrite.HasDisplay(After(Rewrite.Exe)) ||
                !Rewrite.HasCoopFixes(After(Rewrite.Exe)) ||
                !Rewrite.HasModelCleanup(After(Rewrite.Exe)) ||
                !Rewrite.HasGeometryCleanup(After(Rewrite.Render)) ||
                !Rewrite.HasChapterCleanup(After(Rewrite.Exe)) ||
                !Rewrite.HasEffectFactory(After(Rewrite.Runtime)) ||
                !Rewrite.HasRendererEffects(After(Rewrite.Render)) ||
                !Rewrite.HasContentEffects(After(Rewrite.Exe), After(Rewrite.Render))) return InstallState.Earlier;
            return InstallState.Current;
        }

        internal string Execute(string action)
        {
            Require(action == "status" || action == "install" || action == "restore", "Unknown action.");
            var state = Inspect();
            if (action == "restore" && state != InstallState.Clean)
            {
                Restore();
                return "Restored and verified all original files.";
            }
            if (action == "install" && state != InstallState.Current)
            {
                if (state == InstallState.Earlier || state == InstallState.Partial)
                {
                    // Legacy backups did not cover the SDK. Check it before any changes.
                    if (Files == Legacy)
                        foreach (string name in new[] { Rewrite.Api, Rewrite.Transport })
                            Rewrite.CheckSource(name, Rewrite.Hash(Live(name)));
                    Restore();
                    Files = Current;
                }
                Install();
                Require(Inspect() == InstallState.Current, "Verification after installation failed.");
                state = InstallState.Current;
            }
            if (state == InstallState.Clean)
                return "Supported game, no active patch. LAA: " + Rewrite.CheckLaa(Live(Rewrite.Exe), false);
            if (state == InstallState.Partial)
                return "Patch incomplete. Known files verified. Run Install to reapply or Restore to remove the patch.";
            if (state == InstallState.Earlier)
                return "Verified an earlier patch. Run Install to update.";
            return "Memory and GameSparks fixes verified. Socket cleanup active. LAA enabled. Window and icon fixes installed. Co-op hooks verified. Model cleanup verified. Geometry cleanup verified. Chapter caches verified. Effect factory verified. Shared shaders verified. Water and renderer shaders verified. Backup: " + Before("");
        }

        static int Main(string[] args)
        {
            try
            {
                if (args.Length != 2) throw new ArgumentException("Expected action and game directory.");
                Console.WriteLine(new Installer(args[1]).Execute(args[0].ToLowerInvariant()));
                return 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e.Message);
                return 1;
            }
        }
    }
}
