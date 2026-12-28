using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace MagickaFix.Build
{
    internal static class Installer
    {
        // Install the runtime first and the executable last. Restore in reverse order.
        static readonly string[] Legacy = { Rewrite.Runtime, Rewrite.Animation, Rewrite.Render, Rewrite.Exe };
        static readonly string[] Current = { Rewrite.Runtime, Rewrite.Animation, Rewrite.Render,
            Rewrite.Api, Rewrite.Transport, Rewrite.Exe };
        static string[] Files = Current;
        static string game, local, active, backup;
        static string Live(string name) { return Path.Combine(game, name); }
        static string Before(string name) { return Path.Combine(backup, "original", name); }
        static string After(string name) { return Path.Combine(backup, "patched", name); }

        static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        static void NotRunning()
        {
            Require(Process.GetProcessesByName("Magicka").Length == 0, "Close Magicka first.");
        }

        static void CheckClean()
        {
            foreach (string name in Rewrite.Originals)
                Rewrite.CheckSource(name, Rewrite.Hash(Live(name)));
            Require(!File.Exists(Live(Rewrite.Runtime)), "Unmanaged MagickaFix.dll found.");
        }

        static string Fingerprint(string name)
        {
            return File.Exists(name) ? Rewrite.Hash(name) : "-";
        }

        static void SetBackup(string id)
        {
            backup = Path.Combine(local, "backups", Guid.ParseExact(id, "N").ToString("N"));
        }

        static void SelectBackupFormat()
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
        static void VerifyBackup()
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

        static void CheckKnownFiles()
        {
            VerifyBackup();
            foreach (string name in Files)
            {
                string hash = Fingerprint(Live(name));
                Require(hash == Fingerprint(Before(name)) || hash == Rewrite.Hash(After(name)),
                    "File changed outside this installation: " + name + ". No automatic overwrite.");
            }
        }

        static bool Installed()
        {
            return Files.All(name => Fingerprint(Live(name)) == Rewrite.Hash(After(name)));
        }

        static void Replace(string name, bool install)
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

        static void Restore()
        {
            NotRunning();
            CheckKnownFiles();
            foreach (string name in Files.Reverse()) Replace(name, false);
            Require(Files.All(n => Fingerprint(Live(n)) == Fingerprint(Before(n))), "Restore incomplete.");
            File.Move(active, Path.Combine(backup, "restored.txt"));
            Console.WriteLine("Restored and verified all original files.");
        }

        static void Install()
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
            Console.WriteLine("Memory and GameSparks fixes installed and verified. Socket cleanup active. LAA enabled. Window and icon fixes installed. Backup: " + original);
        }

        static int Main(string[] args)
        {
            try
            {
                Require(args.Length == 2, "Expected action and game directory.");
                string action = args[0].ToLowerInvariant();
                Require(action == "status" || action == "install" || action == "restore", "Unknown action.");
                game = Path.GetFullPath(args[1]);
                local = Path.Combine(game, "Magicka_fix", ".local");
                active = Path.Combine(local, "active.txt");
                if (File.Exists(active))
                {
                    SetBackup(File.ReadAllText(active));
                    SelectBackupFormat();
                    if (action == "restore") Restore();
                    else
                    {
                        CheckKnownFiles();
                        Require(Installed(), "Partial installation. Run Restore before reapplying.");
                        bool needsSockets = Files == Legacy || !Rewrite.HasSocketCleanup(After(Rewrite.Transport));
                        bool upgrade = needsSockets || !Rewrite.HasDisplay(After(Rewrite.Exe));
                        if (upgrade && action == "install")
                        {
                            // The memory-only backup does not cover the two SDK files.
                            if (Files == Legacy)
                                foreach (string name in new[] { Rewrite.Api, Rewrite.Transport })
                                    Rewrite.CheckSource(name, Rewrite.Hash(Live(name)));
                            Restore();
                            Files = Current;
                            Install();
                        }
                        else if (Files == Legacy)
                            Console.WriteLine("Verified memory fix only. Run Install to add the GameSparks and window fixes.");
                        else if (needsSockets)
                            Console.WriteLine("Verified memory and retry fixes. Run Install to add socket cleanup and window fixes.");
                        else if (upgrade)
                            Console.WriteLine("Verified memory and GameSparks fixes. Run Install to add window and icon fixes.");
                        else
                            Console.WriteLine("Memory and GameSparks fixes verified. Socket cleanup active. LAA enabled. Window and icon fixes installed. Backup: " + Before(""));
                    }
                }
                else if (action == "install") Install();
                else
                {
                    CheckClean();
                    Console.WriteLine("Supported game, no active patch. LAA: " + Rewrite.CheckLaa(Live(Rewrite.Exe), false));
                }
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
