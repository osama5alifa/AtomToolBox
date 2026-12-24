// AtomToolBox standalone installer (.NET Framework 4.x, C# 5, built with csc from build.ps1).
// The application payload is embedded as resource "payload.zip" and extracted straight into the
// install folder; no temp folder is needed. Only files of the payload are ever replaced or removed.
// Every step is logged (see SetupLog). Tests: AtomToolboxSetupTest.cs, run by "build.ps1 -Task Test".
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AtomToolboxSetup
{
    internal static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern bool SetDefaultDllDirectories(uint flags);

        [STAThread]
        private static int Main(string[] args)
        {
            // Setup runs from Downloads: Windows DLLs must come from System32, not from the folder beside this file.
            SetDefaultDllDirectories(0x800);
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                Fatal(e.ExceptionObject as Exception);
            };
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e) { Fatal(e.Exception); };
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

            bool uninstall = Array.IndexOf(args, "--uninstall") >= 0;
            bool auto = false;
            bool quiet = false;
            string directory = null;
            foreach (string arg in args)
            {
                if (arg.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase))
                {
                    directory = arg.Substring(6).Trim('"');
                }
                else if (string.Equals(arg, "--auto", StringComparison.OrdinalIgnoreCase))
                {
                    auto = true;
                }
                else if (string.Equals(arg, "--quiet", StringComparison.OrdinalIgnoreCase))
                {
                    quiet = true;
                }
            }

            SetupLog.Write("Start: " + (uninstall ? "uninstall" : "install") + " " + InstallEngine.Build +
                           ", args=[" + string.Join(" ", args) + "], exe=" + Application.ExecutablePath);
            SetupLog.Write("System: " + Environment.OSVersion.VersionString + ", 64-bit OS=" + Environment.Is64BitOperatingSystem +
                           ", 64-bit process=" + Environment.Is64BitProcess + ", arch=" + InstallEngine.OsArchitecture() +
                           ", .NET=" + Environment.Version);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string problem = uninstall ? null : InstallEngine.CheckSystem();
            if (problem == null && !InstallEngine.IsAdministrator())
            {
                problem = "AtomToolBox Setup needs administrator rights." + Environment.NewLine + Environment.NewLine +
                          "Right-click AtomToolbox-Setup.exe and choose \"Run as administrator\", or sign in with an administrator account.";
            }
            if (problem == null)
            {
                int level = InstallEngine.IntegrityLevel();
                SetupLog.Write("Integrity level: 0x" + level.ToString("X"));
                problem = InstallEngine.TooFewRights(level);
            }
            if (problem != null)
            {
                SetupLog.Write("Blocked: " + problem.Replace(Environment.NewLine, " "));
                if (!quiet)
                {
                    MessageBox.Show(problem, InstallEngine.AppName + " Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return 2;
            }

            bool created;
            using (Mutex single = new Mutex(true, @"Local\AtomToolBox.Setup", out created))
            {
                if (!created)
                {
                    SetupLog.Write("Another setup is already running.");
                    if (!quiet)
                    {
                        MessageBox.Show("AtomToolBox Setup is already running.", InstallEngine.AppName + " Setup",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    return 3;
                }

                SetupForm form = new SetupForm(uninstall, directory, auto, quiet);
                Application.Run(form);
                SetupLog.Write("Exit code " + form.ExitCode);
                return form.ExitCode;
            }
        }

        private static void Fatal(Exception ex)
        {
            SetupLog.Write("FATAL: " + ex);
            try
            {
                MessageBox.Show("AtomToolBox Setup stopped because of an unexpected error." + Environment.NewLine + Environment.NewLine +
                                (ex == null ? "" : ex.Message) + Environment.NewLine + Environment.NewLine +
                                "Details: " + SetupLog.Location,
                    InstallEngine.AppName + " Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch
            {
            }
            Environment.Exit(1);
        }
    }

    /// <summary>Setup log. Uses %TEMP%, then %LOCALAPPDATA%, then the setup's own folder, whichever is writable.</summary>
    internal static class SetupLog
    {
        private static readonly object Gate = new object();
        private static string _path;
        private static bool _resolved;

        public static string Location
        {
            get
            {
                Resolve();
                return _path ?? "(no writable log location)";
            }
        }

        public static void Write(string line)
        {
            lock (Gate)
            {
                Resolve();
                if (_path == null)
                {
                    return;
                }
                try
                {
                    File.AppendAllText(_path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + line + Environment.NewLine);
                }
                catch
                {
                }
            }
        }

        private static void Resolve()
        {
            if (_resolved)
            {
                return;
            }
            _resolved = true;

            List<string> candidates = new List<string>();
            try { candidates.Add(Path.GetTempPath()); } catch { }
            try { candidates.Add(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)); } catch { }
            try { candidates.Add(Path.GetDirectoryName(Application.ExecutablePath)); } catch { }

            foreach (string folder in candidates)
            {
                if (string.IsNullOrEmpty(folder))
                {
                    continue;
                }
                try
                {
                    Directory.CreateDirectory(folder);
                    string path = Path.Combine(folder, "AtomToolBox-Setup.log");
                    // Setup runs as administrator: a link here would let any program choose the file it writes to.
                    if (InstallEngine.IsLink(folder) || InstallEngine.IsLink(path))
                    {
                        continue;
                    }
                    File.AppendAllText(path, "");
                    _path = path;
                    return;
                }
                catch
                {
                }
            }
        }
    }

    internal sealed class InstallOptions
    {
        public string TargetDirectory;
        public string[] ShortcutFolders = new string[0];
        public bool Register = true;
        public bool StopRunningApp = true;
        public string UninstallerSource;
    }

    internal sealed class InstallResult
    {
        public string ExePath;
        public int FileCount;
        public readonly List<string> Warnings = new List<string>();
    }

    /// <summary>
    /// The install and uninstall work, kept apart from the window so it can be tested on its own
    /// (target folder, shortcut folders and registry registration are all options).
    /// </summary>
    internal static class InstallEngine
    {
        public const string AppName = "AtomToolBox";
        public const string Version = "0.2.8";

        /// <summary>Version and build date, for example "0.2.8+2026-12-22". build.ps1 adds the attribute.</summary>
        public static readonly string Build = ReadBuild();

        private static string ReadBuild()
        {
            object[] found = typeof(InstallEngine).Assembly.GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false);
            return found.Length == 0 ? Version : ((AssemblyInformationalVersionAttribute)found[0]).InformationalVersion;
        }

        public const string ExeName = "AtomToolbox.exe";
        internal const string SavedFolder = ".replaced-by-setup";
        public const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AtomToolBox";

        public static string DefaultTarget
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), AppName); }
        }

        public static string[] DefaultShortcutFolders
        {
            get
            {
                return new string[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), AppName)
                };
            }
        }

        public static string OsArchitecture()
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Environment"))
                {
                    object value = key == null ? null : key.GetValue("PROCESSOR_ARCHITECTURE");
                    if (value != null)
                    {
                        return value.ToString();
                    }
                }
            }
            catch
            {
            }
            return Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "unknown";
        }

        /// <summary>Returns a message when this PC cannot run AtomToolBox, otherwise null.</summary>
        public static string CheckSystem()
        {
            if (!Environment.Is64BitOperatingSystem)
            {
                return "AtomToolBox needs 64-bit Windows 10 or Windows 11." + Environment.NewLine +
                       "This PC runs 32-bit Windows, so it cannot be installed here.";
            }

            Version os = Environment.OSVersion.Version;
            if (os.Major < 10)
            {
                return "AtomToolBox needs Windows 10 or Windows 11. This PC runs Windows " + os + ".";
            }

            if (string.Equals(OsArchitecture(), "ARM64", StringComparison.OrdinalIgnoreCase) && os.Build < 22000)
            {
                return "AtomToolBox is an x64 app. Windows 10 on ARM cannot run x64 apps; Windows 11 on ARM can.";
            }
            return null;
        }

        public static bool IsAdministrator()
        {
            try
            {
                WindowsPrincipal principal = new WindowsPrincipal(WindowsIdentity.GetCurrent());
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Windows runs a file from a folder labelled "Low" with almost no write rights, also for an administrator.
        /// The setup cannot raise itself, so it says what to do before anything is changed. An unknown level (-1) passes.
        /// </summary>
        public static string TooFewRights(int level)
        {
            if (level < 0 || level >= 0x2000)
            {
                return null;
            }
            return "Windows gives this setup too few rights to install, because the folder it is in is marked as not trusted. Nothing was changed." +
                   Environment.NewLine + Environment.NewLine +
                   "Copy this file to your desktop and start the copy:" + Environment.NewLine + Application.ExecutablePath;
        }

        /// <summary>The integrity level of this process: 0x1000 low, 0x2000 medium, 0x3000 high, -1 unknown.</summary>
        public static int IntegrityLevel()
        {
            const int tokenIntegrityLevel = 25;
            IntPtr buffer = IntPtr.Zero;
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    int length;
                    GetTokenInformation(identity.Token, tokenIntegrityLevel, IntPtr.Zero, 0, out length);
                    if (length <= 0)
                    {
                        return -1;
                    }
                    buffer = Marshal.AllocHGlobal(length);
                    if (!GetTokenInformation(identity.Token, tokenIntegrityLevel, buffer, length, out length))
                    {
                        return -1;
                    }
                    string sid = new SecurityIdentifier(Marshal.ReadIntPtr(buffer)).Value; // S-1-16-<level>
                    return int.Parse(sid.Substring(sid.LastIndexOf('-') + 1), System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            catch
            {
                return -1;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr token, int kind, IntPtr buffer, int size, out int needed);

        public static void StopApp()
        {
            foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName)))
            {
                try
                {
                    SetupLog.Write("Closing running AtomToolBox (pid " + process.Id + ")");
                    process.Kill();
                    process.WaitForExit(3000);
                }
                catch (Exception ex)
                {
                    SetupLog.Write("Could not close pid " + process.Id + ": " + ex.Message);
                }
            }
            Thread.Sleep(300);
        }

        public static InstallResult Install(InstallOptions options, Action<int, string> report)
        {
            InstallResult result = new InstallResult();
            string target = Path.GetFullPath(options.TargetDirectory);
            SetupLog.Write("Install to " + target);

            if (options.StopRunningApp)
            {
                report(0, "Closing running AtomToolBox...");
                StopApp();
            }

            // Only a new folder, an empty one or an AtomToolBox install: everything else holds somebody's files.
            if (Directory.Exists(target) && !File.Exists(Path.Combine(target, ExeName)) &&
                !Directory.Exists(Path.Combine(target, SavedFolder)) && Directory.GetFileSystemEntries(target).Length > 0)
            {
                throw new IOException(target + " already contains other files. Choose an empty folder. Nothing was changed.");
            }

            // 1. Replace file by file. Each old file is kept in SavedFolder until everything is in place.
            string saved = Path.Combine(target, SavedFolder);
            List<string> written = new List<string>();
            try
            {
                Directory.CreateDirectory(target);
                result.FileCount = ExtractPayload(target, saved, written, report);

                result.ExePath = Path.Combine(target, ExeName);
                if (!File.Exists(result.ExePath) || !File.Exists(Path.Combine(target, "AtomToolbox.dll")))
                {
                    throw new IOException("The application files were not installed correctly (AtomToolbox.exe or .dll missing).");
                }
                SetupLog.Write("Extracted " + result.FileCount + " files");
            }
            catch (Exception ex)
            {
                SetupLog.Write("Install failed: " + ex);
                RollBack(target, saved, written);
                throw;
            }

            // 2. Uninstaller, shortcuts and Apps & Features entry. Failures here are warnings:
            //    the app itself is already installed and runs.
            report(93, "Creating the uninstaller...");
            if (!string.IsNullOrEmpty(options.UninstallerSource))
            {
                Try(result, "Uninstaller", delegate
                {
                    File.Copy(options.UninstallerSource, Path.Combine(target, "Uninstall.exe"), true);
                });
            }

            report(95, "Creating shortcuts...");
            foreach (string folder in options.ShortcutFolders)
            {
                string link = Path.Combine(folder, AppName + ".lnk");
                Try(result, "Shortcut " + link, delegate
                {
                    Directory.CreateDirectory(folder);
                    Shortcut.Create(link, result.ExePath, AppName + " " + Version);
                });
            }

            if (options.Register)
            {
                report(97, "Registering in Apps & Features...");
                Try(result, "Apps & Features entry", delegate { Register(target, result.ExePath); });
            }

            // 3. The new install is complete: the replaced files are no longer needed.
            RemoveSaved(target, saved);

            report(100, "Installed.");
            SetupLog.Write("Install finished with " + result.Warnings.Count + " warning(s)");
            return result;
        }

        private static int ExtractPayload(string target, string saved, List<string> written, Action<int, string> report)
        {
            report(2, "Extracting application files...");
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
            {
                if (stream == null)
                {
                    throw new IOException("The installer is damaged: the embedded payload is missing. Download it again.");
                }

                using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    int total = archive.Entries.Count;
                    int index = 0;
                    int files = 0;
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        string destination = Inside(target, entry.FullName);

                        if (entry.Name.Length == 0)
                        {
                            Directory.CreateDirectory(destination);
                        }
                        else
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(destination));
                            try
                            {
                                if (File.Exists(destination))
                                {
                                    Save(destination, Inside(saved, entry.FullName));
                                }
                                written.Add(entry.FullName);
                                entry.ExtractToFile(destination, false);
                            }
                            catch (Exception ex)
                            {
                                throw new IOException("Could not write " + destination + ". " + ex.Message +
                                                      " Close AtomToolBox and any window using this folder, then try again.", ex);
                            }
                            files++;
                        }

                        index++;
                        if (index % 5 == 0 || index == total)
                        {
                            report(2 + (int)(index * 90.0 / total), "Extracting " + index + " / " + total);
                        }
                    }
                    return files;
                }
            }
        }

        /// <summary>The full path of a payload file. Refuses paths that leave the folder, also through a link.</summary>
        private static string Inside(string folder, string name)
        {
            string root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
            string path = Path.GetFullPath(Path.Combine(root, name.Replace('/', '\\')));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("The installer payload contains an invalid path: " + name);
            }
            for (string part = path.TrimEnd('\\'); part.Length > root.Length; part = Path.GetDirectoryName(part))
            {
                if (IsLink(part))
                {
                    throw new IOException(part + " is a link to another place. Remove it and try again.");
                }
            }
            return path;
        }

        internal static bool IsLink(string path)
        {
            try
            {
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
            catch (FileNotFoundException)
            {
                return false;
            }
            catch (DirectoryNotFoundException)
            {
                return false;
            }
        }

        /// <summary>Moves a file out of the way. A copy left by an interrupted setup is the older one and stays.</summary>
        private static void Save(string file, string copy)
        {
            if (File.Exists(copy))
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(copy));
            File.Move(file, copy);
        }

        /// <summary>Removes what this run wrote and puts every saved file back, also those of an earlier interrupted run.</summary>
        private static void RollBack(string target, string saved, List<string> written)
        {
            bool complete = true;
            foreach (string name in PayloadFiles())
            {
                try
                {
                    string file = Inside(target, name);
                    string copy = Inside(saved, name);
                    bool hasCopy = File.Exists(copy);
                    if (hasCopy || written.Contains(name))
                    {
                        File.Delete(file);
                    }
                    if (hasCopy)
                    {
                        File.Move(copy, file);
                    }
                }
                catch (Exception ex)
                {
                    complete = false;
                    SetupLog.Write("Could not put back " + name + ": " + ex.Message);
                }
            }
            RemoveEmptyFolders(target);
            SetupLog.Write(complete ? "Put the previous files back" : "Some previous files are still in " + saved + "; run setup again to finish");
        }

        /// <summary>SavedFolder only ever holds AtomToolBox files that setup moved there itself.</summary>
        private static void RemoveSaved(string target, string saved)
        {
            try
            {
                if (Directory.Exists(saved) && !IsLink(saved))
                {
                    Directory.Delete(saved, true);
                }
            }
            catch (Exception ex)
            {
                SetupLog.Write("Replaced files left at " + saved + ": " + ex.Message);
            }
        }

        internal static List<string> PayloadFiles()
        {
            List<string> names = new List<string>();
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
            {
                if (stream != null)
                {
                    using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Read))
                    {
                        foreach (ZipArchiveEntry entry in archive.Entries)
                        {
                            if (entry.Name.Length > 0)
                            {
                                names.Add(entry.FullName);
                            }
                        }
                    }
                }
            }
            return names;
        }

        /// <summary>Removes the empty folders of the payload, then the target itself when nothing is left in it.</summary>
        private static void RemoveEmptyFolders(string target)
        {
            List<string> folders = new List<string>();
            foreach (string name in PayloadFiles())
            {
                for (string part = Path.GetDirectoryName(name.Replace('/', '\\')); !string.IsNullOrEmpty(part); part = Path.GetDirectoryName(part))
                {
                    foreach (string root in new string[] { target, Path.Combine(target, SavedFolder) })
                    {
                        string folder = Path.Combine(root, part);
                        if (!folders.Contains(folder))
                        {
                            folders.Add(folder);
                        }
                    }
                }
            }
            folders.Sort(delegate(string a, string b) { return b.Length.CompareTo(a.Length); });
            folders.Add(Path.Combine(target, SavedFolder));
            folders.Add(target);
            foreach (string folder in folders)
            {
                // Not recursive: Windows refuses to delete a folder that still holds something.
                try { Directory.Delete(folder); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        private static void Register(string target, string exe)
        {
            long sizeKb = 0;
            foreach (string file in Directory.GetFiles(target, "*", SearchOption.AllDirectories))
            {
                sizeKb += new FileInfo(file).Length / 1024;
            }

            using (RegistryKey key = Registry.LocalMachine.CreateSubKey(UninstallKey))
            {
                key.SetValue("DisplayName", AppName);
                key.SetValue("DisplayVersion", Version);
                key.SetValue("Publisher", "Project Atom");
                key.SetValue("InstallLocation", target);
                key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                key.SetValue("DisplayIcon", exe + ",0");
                key.SetValue("UninstallString", "\"" + Path.Combine(target, "Uninstall.exe") + "\" --uninstall");
                key.SetValue("QuietUninstallString", "\"" + Path.Combine(target, "Uninstall.exe") + "\" --uninstall --auto --quiet");
                key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, sizeKb), RegistryValueKind.DWord);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        private static void Try(InstallResult result, string what, Action action)
        {
            try
            {
                action();
                SetupLog.Write("OK: " + what);
            }
            catch (Exception ex)
            {
                string message = what + ": " + ex.Message;
                result.Warnings.Add(message);
                SetupLog.Write("WARNING: " + message);
            }
        }

        /// <summary>
        /// The folder to uninstall: the uninstaller's own folder, else the registered install
        /// location, else the default. Only a folder that holds AtomToolbox.exe qualifies.
        /// </summary>
        public static string FindInstalledFolder()
        {
            List<string> candidates = new List<string>();
            try { candidates.Add(Path.GetDirectoryName(Application.ExecutablePath)); } catch { }
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(UninstallKey))
                {
                    object location = key == null ? null : key.GetValue("InstallLocation");
                    if (location != null)
                    {
                        candidates.Add(location.ToString());
                    }
                }
            }
            catch
            {
            }
            candidates.Add(DefaultTarget);

            foreach (string folder in candidates)
            {
                if (!string.IsNullOrEmpty(folder) && File.Exists(Path.Combine(folder, ExeName)))
                {
                    return folder;
                }
            }
            return DefaultTarget;
        }

        /// <summary>Removes the files setup installed, and nothing else. Returns a note when files were left.</summary>
        public static string Uninstall(InstallOptions options, Action<int, string> report)
        {
            string target = Path.GetFullPath(options.TargetDirectory);
            SetupLog.Write("Uninstall from " + target);
            // Safety: never touch a folder that is not an AtomToolBox install (for example Downloads).
            if (Directory.Exists(target) && !File.Exists(Path.Combine(target, ExeName)))
            {
                throw new InvalidOperationException(target + " is not an AtomToolBox folder (no " + ExeName + "). Nothing was removed.");
            }
            if (options.StopRunningApp)
            {
                StopApp();
            }

            report(15, "Removing shortcuts...");
            if (!options.Register || IsRegistered(target))
            {
                foreach (string folder in options.ShortcutFolders)
                {
                    try { File.Delete(Path.Combine(folder, AppName + ".lnk")); } catch (Exception ex) { SetupLog.Write("Shortcut: " + ex.Message); }
                    if (string.Equals(Path.GetFileName(folder), AppName, StringComparison.OrdinalIgnoreCase))
                    {
                        try { Directory.Delete(folder); } catch (Exception ex) { SetupLog.Write("Start menu folder: " + ex.Message); }
                    }
                }
                if (options.Register)
                {
                    try { Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, false); } catch (Exception ex) { SetupLog.Write("Registry: " + ex.Message); }
                }
            }

            report(45, "Removing application files...");
            if (!Directory.Exists(target))
            {
                report(100, "Removed.");
                return null;
            }

            string self = Application.ExecutablePath;
            string uninstaller = Path.Combine(target, "Uninstall.exe");
            bool runsFromTarget = string.Equals(self, uninstaller, StringComparison.OrdinalIgnoreCase);
            List<string> names = PayloadFiles();
            // The one runtime file whose name contains the .NET version, so an update can leave an old one.
            foreach (string file in Directory.GetFiles(target, "mscordaccore_*.dll"))
            {
                names.Add(Path.GetFileName(file));
            }
            names.Add("Uninstall.exe");
            foreach (string name in names)
            {
                try
                {
                    string file = Inside(target, name);
                    if (File.Exists(file) && !(runsFromTarget && string.Equals(file, uninstaller, StringComparison.OrdinalIgnoreCase)))
                    {
                        File.SetAttributes(file, FileAttributes.Normal);
                        File.Delete(file);
                    }
                }
                catch (Exception ex)
                {
                    SetupLog.Write("Keep " + name + ": " + ex.Message);
                }
            }
            RemoveSaved(target, Path.Combine(target, SavedFolder));
            RemoveEmptyFolders(target);

            string note = null;
            if (Directory.Exists(target))
            {
                List<string> left = new List<string>();
                foreach (string entry in Directory.GetFileSystemEntries(target))
                {
                    if (!runsFromTarget || !string.Equals(entry, uninstaller, StringComparison.OrdinalIgnoreCase))
                    {
                        left.Add(Path.GetFileName(entry));
                    }
                }
                if (left.Count > 0)
                {
                    note = "These items in " + target + " were left, because setup did not install them or they are in use: " +
                           string.Join(", ", left.GetRange(0, Math.Min(5, left.Count)).ToArray()) + (left.Count > 5 ? ", ..." : "") + ".";
                    SetupLog.Write(note);
                }
            }

            if (runsFromTarget)
            {
                // The running uninstaller cannot delete itself. "rmdir" without /s removes the folder only when it is empty.
                // Full paths and System32 as working folder: cmd would start a "ping.exe" from the current folder first.
                string system = Environment.SystemDirectory;
                ProcessStartInfo cleanup = new ProcessStartInfo(Path.Combine(system, "cmd.exe"),
                    "/d /c \"\"" + Path.Combine(system, "PING.EXE") + "\" 127.0.0.1 -n 3 >nul & del /f /q \"" + self + "\" & rmdir \"" + target + "\"\"");
                cleanup.UseShellExecute = false;
                cleanup.CreateNoWindow = true;
                cleanup.WorkingDirectory = system;
                Process.Start(cleanup);
            }
            report(100, "Removed.");
            SetupLog.Write("Uninstall finished");
            return note;
        }

        /// <summary>False when Apps &amp; Features belongs to another copy of the app.</summary>
        private static bool IsRegistered(string target)
        {
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(UninstallKey))
            {
                string location = key == null ? null : key.GetValue("InstallLocation") as string;
                return string.IsNullOrEmpty(location) ||
                       string.Equals(location.TrimEnd('\\'), target.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    /// <summary>
    /// Creates .lnk files with the Windows shell link API (IShellLinkW). This does not need
    /// Windows Script Host, which custom Windows builds often remove. WScript.Shell is a fallback.
    /// </summary>
    internal static class Shortcut
    {
        public static void Create(string linkPath, string target, string description)
        {
            Exception first = null;
            try
            {
                IShellLinkW link = (IShellLinkW)new ShellLinkCoClass();
                link.SetPath(target);
                link.SetWorkingDirectory(Path.GetDirectoryName(target));
                link.SetIconLocation(target, 0);
                link.SetDescription(description);
                ((IPersistFile)link).Save(linkPath, true);
                Marshal.ReleaseComObject(link);
                if (File.Exists(linkPath))
                {
                    return;
                }
                first = new IOException("The shortcut file was not written.");
            }
            catch (Exception ex)
            {
                first = ex;
            }

            SetupLog.Write("Shell link API failed (" + first.Message + "); trying WScript.Shell");
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
            {
                throw new InvalidOperationException("Windows cannot create shortcuts on this PC (" + first.Message + ").");
            }
            object shell = Activator.CreateInstance(shellType);
            object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { linkPath });
            Type shortcutType = shortcut.GetType();
            shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { target });
            shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(target) });
            shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { target + ",0" });
            shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
            shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            Marshal.ReleaseComObject(shortcut);
            Marshal.ReleaseComObject(shell);
        }

        [ComImport]
        [Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLinkCoClass
        {
        }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, int fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
            void Resolve(IntPtr hwnd, int fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly bool _uninstall;
        private readonly bool _auto;
        private readonly bool _quiet;
        private readonly string _installDir;
        private readonly Button _actionButton;
        private readonly Button _closeButton;
        private readonly ProgressBar _progress;
        private readonly Label _status;
        private readonly CheckBox _launch;

        public int ExitCode = 1;

        internal SetupForm(bool uninstall, string directory, bool auto, bool quiet)
        {
            _uninstall = uninstall;
            _auto = auto;
            _quiet = quiet;
            _installDir = !string.IsNullOrWhiteSpace(directory)
                ? Path.GetFullPath(directory)
                : uninstall ? InstallEngine.FindInstalledFolder() : InstallEngine.DefaultTarget;

            string name = InstallEngine.AppName;
            string version = InstallEngine.Version;
            Text = uninstall ? name + " " + version + " Uninstall" : name + " " + version + " Setup";
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            ClientSize = new Size(560, 260);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(246, 247, 249);
            Font = new Font("Segoe UI", 9F);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Label title = new Label();
            title.Text = uninstall ? "Remove AtomToolBox" : "Install AtomToolBox " + version;
            title.Font = new Font("Segoe UI Semibold", 16F);
            title.AutoSize = true;
            title.Location = new Point(22, 20);
            Controls.Add(title);

            Label description = new Label();
            description.Text = uninstall
                ? "This removes the app, its shortcuts and the Apps & Features entry. Tweaks that are ON stay on. Settings, undo data and backups are kept."
                : "AtomToolBox will be installed to " + _installDir + ". Settings and history from an older version are kept.";
            description.AutoSize = false;
            description.Size = new Size(510, 42);
            description.Location = new Point(25, 60);
            description.ForeColor = Color.FromArgb(80, 84, 92);
            Controls.Add(description);

            _progress = new ProgressBar();
            _progress.Location = new Point(25, 112);
            _progress.Size = new Size(510, 18);
            _progress.Style = ProgressBarStyle.Continuous;
            Controls.Add(_progress);

            _status = new Label();
            _status.Text = uninstall ? "Ready to remove." : "Ready to install.";
            _status.AutoSize = true;
            _status.Location = new Point(25, 138);
            _status.ForeColor = Color.FromArgb(80, 84, 92);
            Controls.Add(_status);

            _launch = new CheckBox();
            _launch.Text = "Launch AtomToolBox when setup finishes";
            _launch.Checked = !uninstall && !quiet;
            _launch.Visible = !uninstall;
            _launch.AutoSize = true;
            _launch.Location = new Point(25, 168);
            Controls.Add(_launch);

            _actionButton = new Button();
            _actionButton.Text = uninstall ? "Uninstall" : "Install";
            _actionButton.Size = new Size(110, 34);
            _actionButton.Location = new Point(314, 208);
            _actionButton.Click += OnAction;
            Controls.Add(_actionButton);
            AcceptButton = _actionButton;

            _closeButton = new Button();
            _closeButton.Text = "Cancel";
            _closeButton.Size = new Size(110, 34);
            _closeButton.Location = new Point(430, 208);
            _closeButton.Click += delegate { Close(); };
            Controls.Add(_closeButton);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
            if (_auto)
            {
                BeginInvoke(new Action(delegate { OnAction(null, EventArgs.Empty); }));
            }
        }

        private void OnAction(object sender, EventArgs e)
        {
            _actionButton.Enabled = false;
            _closeButton.Enabled = false;
            _launch.Enabled = false;
            Thread thread = new Thread(_uninstall ? (ThreadStart)RunUninstall : RunInstall);
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA); // Shell link COM objects prefer STA.
            thread.Start();
        }

        private void Info(string text, MessageBoxIcon icon)
        {
            if (!_quiet)
            {
                MessageBox.Show(this, text, InstallEngine.AppName + " Setup", MessageBoxButtons.OK, icon);
            }
        }

        private void Report(int percent, string text)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<int, string>(Report), new object[] { percent, text });
                return;
            }
            if (percent >= 0)
            {
                _progress.Value = Math.Max(0, Math.Min(100, percent));
            }
            _status.Text = text;
        }

        private void RunInstall()
        {
            try
            {
                InstallOptions options = new InstallOptions();
                options.TargetDirectory = _installDir;
                options.ShortcutFolders = InstallEngine.DefaultShortcutFolders;
                options.UninstallerSource = Application.ExecutablePath;
                InstallResult result = InstallEngine.Install(options, Report);
                bool launch = _launch.Checked;

                BeginInvoke(new Action(delegate
                {
                    ExitCode = 0;
                    string text = InstallEngine.AppName + " " + InstallEngine.Version + " has been installed.";
                    if (result.Warnings.Count > 0)
                    {
                        ExitCode = 0;
                        text += Environment.NewLine + Environment.NewLine + "Some extras could not be created:" +
                                Environment.NewLine + "- " + string.Join(Environment.NewLine + "- ", result.Warnings.ToArray()) +
                                Environment.NewLine + Environment.NewLine + "The app itself is installed: " + result.ExePath;
                        Info(text, MessageBoxIcon.Warning);
                    }
                    else if (!launch)
                    {
                        Info(text + Environment.NewLine + Environment.NewLine + "Start it from the desktop or Start menu shortcut.", MessageBoxIcon.Information);
                    }

                    if (launch)
                    {
                        Launch(result.ExePath);
                    }
                    Close();
                }));
            }
            catch (Exception ex)
            {
                SetupLog.Write("Install error shown to user: " + ex.Message);
                BeginInvoke(new Action(delegate
                {
                    ExitCode = 1;
                    Info("Installation failed." + Environment.NewLine + Environment.NewLine + ex.Message +
                         Environment.NewLine + Environment.NewLine + "Details: " + SetupLog.Location, MessageBoxIcon.Error);
                    if (_quiet)
                    {
                        Close();
                        return;
                    }
                    _actionButton.Enabled = true;
                    _closeButton.Enabled = true;
                    _launch.Enabled = true;
                    Report(0, "Installation failed. See " + SetupLog.Location);
                }));
            }
        }

        private void Launch(string exe)
        {
            try
            {
                ProcessStartInfo start = new ProcessStartInfo(exe);
                start.UseShellExecute = true;
                start.WorkingDirectory = Path.GetDirectoryName(exe);
                Process.Start(start);
                SetupLog.Write("Launched " + exe);
            }
            catch (Exception ex)
            {
                SetupLog.Write("Launch failed: " + ex);
                Info("AtomToolBox was installed but could not be started:" + Environment.NewLine + ex.Message +
                     Environment.NewLine + Environment.NewLine + "Details: " + SetupLog.Location, MessageBoxIcon.Warning);
            }
        }

        private void RunUninstall()
        {
            try
            {
                InstallOptions options = new InstallOptions();
                options.TargetDirectory = _installDir;
                options.ShortcutFolders = InstallEngine.DefaultShortcutFolders;
                string note = InstallEngine.Uninstall(options, Report);
                BeginInvoke(new Action(delegate
                {
                    ExitCode = 0;
                    Info(InstallEngine.AppName + " has been removed." + (note == null ? "" : Environment.NewLine + Environment.NewLine + note), MessageBoxIcon.Information);
                    Close();
                }));
            }
            catch (Exception ex)
            {
                SetupLog.Write("Uninstall error: " + ex);
                BeginInvoke(new Action(delegate
                {
                    ExitCode = 1;
                    Info("Uninstall failed." + Environment.NewLine + Environment.NewLine + ex.Message +
                         Environment.NewLine + Environment.NewLine + "Details: " + SetupLog.Location, MessageBoxIcon.Error);
                    _actionButton.Enabled = true;
                    _closeButton.Enabled = true;
                }));
            }
        }
    }
}
