using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace MagickaFix.Build
{
    internal static class GameLocation
    {
        private static string ReadConfig(string path)
        {
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length < 4194304) return File.ReadAllText(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return "";
        }

        internal static string InLibrary(string root)
        {
            string apps = Path.Combine(root, "steamapps");
            string manifest = ReadConfig(Path.Combine(apps, "appmanifest_42910.acf"));
            var match = Regex.Match(manifest, "(?i)\"installdir\"\\s*\"([^\"/\\\\:]+)\"");
            string name = match.Success ? match.Groups[1].Value : "Magicka";
            if (name == "." || name == "..") return null;
            string folder = Path.Combine(apps, "common", name);
            return File.Exists(Path.Combine(folder, Rewrite.Exe)) ? folder : null;
        }

        internal static string InSteam(string steam)
        {
            if (String.IsNullOrEmpty(steam)) return null;
            string found = InLibrary(steam);
            if (found != null) return found;
            foreach (string dir in new[] { "steamapps", "config" })
            {
                string vdf = ReadConfig(Path.Combine(steam, dir, "libraryfolders.vdf"));
                foreach (Match m in Regex.Matches(vdf, "(?i)\"(?:path|[0-9]+)\"\\s*\"([A-Z]:[^\"\\r\\n]+)\""))
                {
                    string library = m.Groups[1].Value.Replace(@"\\", @"\");
                    found = InLibrary(library);
                    if (found != null) return found;
                }
            }
            return null;
        }

        internal static string Find()
        {
            var start = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            for (int i = 0; i < 3 && start != null; i++, start = start.Parent)
                if (File.Exists(Path.Combine(start.FullName, Rewrite.Exe))) return start.FullName;

            var roots = new List<string>();
            roots.Add(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string);
            roots.Add(Registry.GetValue(@"HKEY_LOCAL_MACHINE\Software\Valve\Steam", "InstallPath", null) as string);
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
            foreach (string root in roots)
            {
                string folder = InSteam(root);
                if (folder != null) return Path.GetFullPath(folder);
            }
            return null;
        }
    }

    internal static class Requirements
    {
        private const string XnaSteam = "187E7E6B08FE35428D945612A7D258BFED25FAD53CC54882983ABDC73FE60F91";
        private const string XnaOnline = "409173B3A4F4EE6FF4E6910EECE26F95AF8073EFAE2C9FA4C0F8DAD24F7774DE";
        private const string NetOnline = "B969D1D0A662BDFD20F42AED9F0EDE21122723FBBCEE545F16DA7150FF01926D";
        private const string XnaUrl = "https://download.microsoft.com/download/5/9/1/5912526c-b950-4662-99b6-119a83e60e5c/xnafx31_redist.msi";
        private const string NetUrl = "https://download.microsoft.com/download/298af580-974e-4001-a07d-bb200d7c5792/DotNet35Setup.exe";
        private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        internal static bool Net35()
        {
            return Object.Equals(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\NET Framework Setup\NDP\v3.5",
                "Install", null), 1) && File.Exists(Path.Combine(Windows, @"Microsoft.NET\Framework\v2.0.50727\mscorlib.dll"));
        }

        internal static bool Xna31(string windows)
        {
            foreach (string name in new[] { "Microsoft.Xna.Framework", "Microsoft.Xna.Framework.Game" })
            {
                string assembly = Path.Combine(windows, @"assembly\GAC_32", name, "3.1.0.0__6d5c3888ef60e27d", name + ".dll");
                if (!File.Exists(assembly)) return false;
                try
                {
                    var identity = System.Reflection.AssemblyName.GetAssemblyName(assembly);
                    if (identity.Name != name || identity.Version != new Version(3, 1, 0, 0)) return false;
                }
                catch (BadImageFormatException) { return false; }
            }
            return true;
        }

        internal static bool Xna31() { return Xna31(Windows); }

        internal static bool TrustedXna(string path)
        {
            if (!File.Exists(path)) return false;
            string hash = Rewrite.Hash(path);
            return hash == XnaSteam || hash == XnaOnline;
        }

        internal static string LocalXna(string game)
        {
            string file = Path.Combine(game, "Dependencies", "xnafx31_redist.msi");
            return TrustedXna(file) ? file : null;
        }

        private static int Run(string file, string arguments)
        {
            var start = new ProcessStartInfo(file, arguments) { UseShellExecute = true };
            using (var process = Process.Start(start))
            {
                if (process == null) throw new InvalidOperationException("Windows could not start component setup.");
                process.WaitForExit();
                return process.ExitCode;
            }
        }

        internal static void CheckExit(int result)
        {
            if (result == 3010 || result == 1641)
                throw new InvalidOperationException("Restart Windows, then reopen Magicka Fix to continue.");
            if (result == 1602 || result == 1223)
                throw new OperationCanceledException("Setup was cancelled. You can try again when ready.");
            if (result == 1618)
                throw new InvalidOperationException("Another installation is in progress. Wait for it to finish, then retry.");
            if (result != 0)
                throw new InvalidOperationException("Windows component setup returned code " + result + ". Restart Windows and try again.");
        }

        // Only the two pinned Microsoft packages may run. No application or game code is downloaded.
        private static void Package(bool net, string local)
        {
            string temporary = null;
            try
            {
                if (local == null)
                {
                    temporary = Path.Combine(Path.GetTempPath(), "MagickaFix-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(temporary);
                    local = Path.Combine(temporary, net ? "DotNet35Setup.exe" : "xnafx31_redist.msi");
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    using (var client = new WebClient())
                        client.DownloadFile(net ? NetUrl : XnaUrl, local);
                }
                using (var locked = File.Open(local, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (net ? Rewrite.Hash(local) != NetOnline : !TrustedXna(local))
                        throw new InvalidDataException("The Microsoft package did not pass verification. It was not started.");
                    if (net) CheckExit(Run(local, ""));
                    else CheckExit(Run(Path.Combine(Environment.SystemDirectory, "msiexec.exe"),
                        "/i \"" + local + "\" /norestart"));
                }
            }
            finally
            {
                if (temporary != null)
                {
                    try { File.Delete(local); Directory.Delete(temporary); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        internal static void InstallNet()
        {
            int build;
            string version = Convert.ToString(Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", ""));
            if (!Int32.TryParse(version, out build)) throw new InvalidOperationException("Cannot identify your Windows build.");
            if (build >= 28000) Package(true, null);
            else
            {
                // Use the native Windows feature dialog from a 32-bit application.
                string path = Path.Combine(Windows, @"Sysnative\fondue.exe");
                if (!File.Exists(path)) path = Path.Combine(Environment.SystemDirectory, "fondue.exe");
                if (!File.Exists(path)) throw new FileNotFoundException("Windows Features is unavailable. Check your Windows installation.");
                CheckExit(Run(path, "/enable-feature:NetFx3"));
            }
            if (!Net35()) throw new InvalidOperationException(".NET Framework 3.5 is still unavailable. Finish Windows setup and select Check again.");
        }

        internal static void InstallXna(string game)
        {
            Package(false, LocalXna(game));
            if (!Xna31()) throw new InvalidOperationException("XNA 3.1 is still missing. Run setup again and choose Repair if offered.");
        }
    }
}
