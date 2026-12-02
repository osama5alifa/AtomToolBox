// AtomToolBox standalone installer (.NET Framework 4.x, C# 5, built with csc from build.ps1).
// The application payload is embedded as resource "payload.zip" and extracted straight into the
// install folder; no temp folder is needed. Every step is logged (see SetupLog).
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
        [STAThread]
        private static int Main(string[] args)
        {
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

            SetupLog.Write("Start: " + (uninstall ? "uninstall" : "install") + " " + InstallEngine.Version +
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
        public const string Version = "0.2.7";
        public const string ExeName = "AtomToolbox.exe";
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

            // 1. Make room. Rename the old install so it can be restored if anything fails.
            string backup = null;
            if (Directory.Exists(target))
            {
                string candidate = target + ".old-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                try
                {
                    Directory.Move(target, candidate);
                    backup = candidate;
                    SetupLog.Write("Old install moved to " + backup);
                }
                catch (Exception ex)
                {
                    // Folder open in Explorer or similar: install over it in place instead.
                    SetupLog.Write("Could not rename the old folder (" + ex.Message + "); installing in place.");
                    ClearFolder(target);
                }
            }

            try
            {
                Directory.CreateDirectory(target);
                result.FileCount = ExtractPayload(target, report);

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
                RollBack(target, backup);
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

            // 3. The new install works: the backup is no longer needed.
            if (backup != null)
            {
                try
                {
                    Directory.Delete(backup, true);
                    SetupLog.Write("Removed old install " + backup);
                }
                catch (Exception ex)
                {
                    SetupLog.Write("Old install left at " + backup + ": " + ex.Message);
                }
            }

            report(100, "Installed.");
            SetupLog.Write("Install finished with " + result.Warnings.Count + " warning(s)");
            return result;
        }

        private static int ExtractPayload(string target, Action<int, string> report)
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
                    string root = Path.GetFullPath(target).TrimEnd('\\') + "\\";
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        string destination = Path.GetFullPath(Path.Combine(target, entry.FullName.Replace('/', '\\')));
                        if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new IOException("The installer payload contains an invalid path: " + entry.FullName);
                        }

                        if (entry.Name.Length == 0)
                        {
                            Directory.CreateDirectory(destination);
                        }
                        else
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(destination));
                            try
                            {
                                entry.ExtractToFile(destination, true);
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

        private static void ClearFolder(string folder)
        {
            foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            {
                try
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                    File.Delete(file);
                }
                catch (Exception ex)
                {
                    throw new IOException("Could not replace " + file + ". It is in use. Close AtomToolBox and try again. (" + ex.Message + ")", ex);
                }
            }
        }

        private static void RollBack(string target, string backup)
        {
            if (backup == null)
            {
                return;
            }
            try
            {
                if (Directory.Exists(target))
                {
                    Directory.Delete(target, true);
                }
                Directory.Move(backup, target);
                SetupLog.Write("Rolled back to the previous install");
            }
            catch (Exception ex)
            {
                SetupLog.Write("Rollback failed; previous install is at " + backup + ": " + ex.Message);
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

        public static void Uninstall(string target, Action<int, string> report)
        {
            SetupLog.Write("Uninstall from " + target);
            // Safety: never empty a folder that is not an AtomToolBox install (for example Downloads).
            if (Directory.Exists(target) && !File.Exists(Path.Combine(target, ExeName)))
            {
                throw new InvalidOperationException(target + " is not an AtomToolBox folder (no " + ExeName + "). Nothing was removed.");
            }
            StopApp();

            report(15, "Removing shortcuts...");
            foreach (string folder in DefaultShortcutFolders)
            {
                try { File.Delete(Path.Combine(folder, AppName + ".lnk")); } catch { }
            }
            try { Directory.Delete(DefaultShortcutFolders[1], true); } catch { }
            try { Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, false); } catch (Exception ex) { SetupLog.Write("Registry: " + ex.Message); }

            report(45, "Removing application files...");
            string self = Application.ExecutablePath;
            if (Directory.Exists(target))
            {
                foreach (string file in Directory.GetFiles(target))
                {
                    if (!string.Equals(file, self, StringComparison.OrdinalIgnoreCase))
                    {
                        try { File.Delete(file); } catch (Exception ex) { SetupLog.Write("Keep " + file + ": " + ex.Message); }
                    }
                }
                foreach (string dir in Directory.GetDirectories(target))
                {
                    try { Directory.Delete(dir, true); } catch (Exception ex) { SetupLog.Write("Keep " + dir + ": " + ex.Message); }
                }

                // The running uninstaller cannot delete itself: remove it and the folder after exit.
                ProcessStartInfo cleanup = new ProcessStartInfo("cmd.exe",
                    "/d /c ping 127.0.0.1 -n 3 >nul & del /f /q \"" + self + "\" & rmdir /s /q \"" + target + "\"");
                cleanup.WindowStyle = ProcessWindowStyle.Hidden;
                cleanup.CreateNoWindow = true;
                cleanup.WorkingDirectory = Path.GetTempPath();
                Process.Start(cleanup);
            }
            report(100, "Removed.");
            SetupLog.Write("Uninstall finished");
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
                ? "This removes the application, shortcuts and the Apps & Features entry. Your settings in %LOCALAPPDATA%\\AtomToolBox are kept."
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
                InstallEngine.Uninstall(_installDir, Report);
                BeginInvoke(new Action(delegate
                {
                    ExitCode = 0;
                    Info(InstallEngine.AppName + " has been removed.", MessageBoxIcon.Information);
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
