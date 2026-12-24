// Tests for the install engine. build.ps1 -Task Test compiles this file together with
// AtomToolboxSetup.cs and a three-file payload. Only a new folder under %TEMP% is used:
// no shortcuts, no registry, no Program Files, and no running app is closed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace AtomToolboxSetup
{
    internal static class SetupTest
    {
        private static int _failed;
        private static string _root;

        private static int Main()
        {
            _root = Path.Combine(Path.GetTempPath(), "atom-setup-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            Environment.SetEnvironmentVariable("TMP", _root); // The setup log goes here too.
            Environment.SetEnvironmentVariable("TEMP", _root);
            try
            {
                Run("installer: version " + InstallEngine.Build + " names the build date", BuildDate);
                Run("installer: says so when Windows gives it too few rights", Rights);
                Run("installer: fresh install, then uninstall leaves nothing", Fresh);
                Run("installer: refuses a folder with other files", Foreign);
                Run("installer: update keeps files it did not install", Update);
                Run("installer: a file in use brings the old version back", InUse);
                Run("installer: continues after an interrupted update", Interrupted);
                Run("installer: uninstall removes only its own files", Uninstall);
                Run("installer: never writes or deletes through a linked folder", Linked);
            }
            finally
            {
                foreach (string link in Links) { try { Directory.Delete(link); } catch { } }
                try { Directory.Delete(_root, true); } catch (Exception ex) { Console.WriteLine("Left " + _root + ": " + ex.Message); }
            }
            Console.WriteLine(_failed == 0 ? "RESULT: PASS" : "RESULT: FAIL (" + _failed + ")");
            return _failed;
        }

        private static readonly List<string> Links = new List<string>();

        private static void Run(string name, Func<string, string> test)
        {
            string problem;
            try
            {
                problem = test(Path.Combine(_root, "t" + Guid.NewGuid().ToString("N").Substring(0, 6)));
            }
            catch (Exception ex)
            {
                problem = ex.ToString();
            }
            if (problem != null) { _failed++; }
            Console.WriteLine((problem == null ? "[PASS] " : "[FAIL] ") + name + (problem == null ? "" : " - " + problem));
        }

        private static string BuildDate(string target)
        {
            DateTime day;
            return InstallEngine.Build.StartsWith(InstallEngine.Version + "+", StringComparison.Ordinal) &&
                   DateTime.TryParseExact(InstallEngine.Build.Substring(InstallEngine.Version.Length + 1), "yyyy-MM-dd",
                       System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out day)
                ? null : "found " + InstallEngine.Build;
        }

        private static string Rights(string target)
        {
            if (InstallEngine.IntegrityLevel() < 0x1000) { return "own level not read"; }
            foreach (int level in new[] { -1, 0x2000, 0x3000, 0x4000 })
            {
                if (InstallEngine.TooFewRights(level) != null) { return "level " + level + " is refused"; }
            }
            foreach (int level in new[] { 0, 0x1000 })
            {
                string text = InstallEngine.TooFewRights(level);
                if (text == null || !text.Contains("desktop")) { return "level " + level + " gets no advice"; }
            }
            return null;
        }

        private static InstallOptions Options(string target)
        {
            InstallOptions options = new InstallOptions();
            options.TargetDirectory = target;
            options.Register = false;
            options.StopRunningApp = false;
            return options;
        }

        private static string Install(string target)
        {
            try { InstallEngine.Install(Options(target), delegate { }); return null; }
            catch (Exception ex) { return ex.Message; }
        }

        private static void Write(string folder, string name, string text)
        {
            string path = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
        }

        /// <summary>Every file with its text, so nothing can change unnoticed.</summary>
        private static string State(string folder)
        {
            if (!Directory.Exists(folder)) { return "(no folder)"; }
            List<string> lines = new List<string>();
            foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            {
                lines.Add(file.Substring(folder.Length + 1) + "=" + File.ReadAllText(file).Trim());
            }
            lines.Sort(StringComparer.OrdinalIgnoreCase);
            return string.Join("|", lines.ToArray());
        }

        private const string New = "AtomToolbox.dll=new dll|AtomToolbox.exe=new exe|cs\\x.resources.dll=new res";

        private static string Expect(string actual, string expected)
        {
            return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase) ? null : "expected " + expected + ", found " + actual;
        }

        private static void OldVersion(string target)
        {
            Write(target, "AtomToolbox.exe", "old exe");
            Write(target, "AtomToolbox.dll", "old dll");
            Write(target, "cs\\x.resources.dll", "old res");
        }

        private static string Fresh(string target)
        {
            string problem = Install(target) ?? Expect(State(target), New);
            if (problem != null) { return problem; }
            string note = InstallEngine.Uninstall(Options(target), delegate { });
            return note ?? Expect(State(target), "(no folder)");
        }

        private static string Foreign(string target)
        {
            Write(target, "letter.txt", "letter");
            Write(target, "photos\\a.jpg", "photo");
            string before = State(target);
            return Install(target) == null ? "it was installed" : Expect(State(target), before);
        }

        private static string Update(string target)
        {
            OldVersion(target);
            Write(target, "notes.txt", "mine");
            Write(target, "cs\\mine.txt", "mine");
            return Install(target) ?? Expect(State(target),
                "AtomToolbox.dll=new dll|AtomToolbox.exe=new exe|cs\\mine.txt=mine|cs\\x.resources.dll=new res|notes.txt=mine");
        }

        private static string InUse(string target)
        {
            OldVersion(target);
            string before = State(target);
            string message;
            // The last file of the payload, so the others were already replaced.
            using (File.Open(Path.Combine(target, "cs\\x.resources.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                message = Install(target);
            }
            return message == null ? "the locked file was not noticed" : Expect(State(target), before);
        }

        private static string Interrupted(string target)
        {
            // As left by a crash: the exe already replaced, its old version saved, the dll moved away and not yet written.
            OldVersion(target);
            Write(target, InstallEngine.SavedFolder + "\\AtomToolbox.dll", "old dll");
            Write(target, InstallEngine.SavedFolder + "\\AtomToolbox.exe", "old exe");
            Write(target, "AtomToolbox.exe", "half written");
            File.Delete(Path.Combine(target, "AtomToolbox.dll"));
            string message;
            using (File.Open(Path.Combine(target, "cs\\x.resources.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                message = Install(target);
            }
            string problem = message == null ? "the locked file was not noticed"
                : Expect(State(target), "AtomToolbox.dll=old dll|AtomToolbox.exe=old exe|cs\\x.resources.dll=old res");
            return problem ?? Install(target) ?? Expect(State(target), New);
        }

        private static string Uninstall(string target)
        {
            string problem = Install(target);
            if (problem != null) { return problem; }
            Write(target, "Uninstall.exe", "copy of setup");
            Write(target, "mscordaccore_amd64_amd64_8.0.1.dll", "older runtime");
            Write(target, "notes.txt", "mine");
            Write(target, "cs\\mine.txt", "mine");
            string note = InstallEngine.Uninstall(Options(target), delegate { });
            return Expect(State(target), "cs\\mine.txt=mine|notes.txt=mine") ??
                   (note != null && note.Contains("notes.txt") ? null : "the files left were not named: " + note);
        }

        private static string Linked(string target)
        {
            string outside = target + "-outside";
            Write(outside, "x.resources.dll", "not ours");
            Write(target, "AtomToolbox.exe", "old exe");
            string link = Path.Combine(target, "cs");
            ProcessStartInfo start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c mklink /J \"" + link + "\" \"" + outside + "\"");
            start.UseShellExecute = false;
            start.RedirectStandardOutput = true;
            using (Process process = Process.Start(start)) { process.WaitForExit(); }
            Links.Add(link);
            if (!InstallEngine.IsLink(link)) { return "the test could not create a junction"; }
            string problem = Install(target) == null ? "it was installed through the link" : Expect(State(outside), "x.resources.dll=not ours");
            if (problem != null) { return problem; }
            InstallEngine.Uninstall(Options(target), delegate { });
            return Expect(State(outside), "x.resources.dll=not ours");
        }
    }
}
