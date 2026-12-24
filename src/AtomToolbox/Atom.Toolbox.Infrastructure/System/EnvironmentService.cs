using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Infrastructure.Processes;

namespace Atom.Toolbox.Infrastructure.SystemInfo;

/// <param name="root">Tests only: keeps every data folder under this one.</param>
public sealed class EnvironmentService(string? root = null) : IEnvironmentService
{
    private static readonly Lazy<bool> Elevated = new(CheckElevated);
    private static readonly Lazy<string> Downloads = new(ResolveDownloads);

    private static string? RootOverride => TestMode.Variable("ATOM_DATA_ROOT");

    public bool IsElevated => Elevated.Value;

    public string AppDataDirectory => EnsureDirectory(Path.Combine(
        root ?? RootOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AtomToolBox"));

    public string LocalAppDataDirectory => EnsureDirectory(Path.Combine(
        root ?? RootOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AtomToolBox"));

    public string DownloadsDirectory => Downloads.Value;

    public string ProtectedDirectory => _protected ??= IsElevated
        ? Security.AdminFolder.Ensure(Path.Combine(
            root ?? RootOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AtomToolBox.Protected"))
        : EnsureDirectory(Path.Combine(LocalAppDataDirectory, "protected"));

    private string? _protected;

    public void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new ArgumentException("Only http(s) links can be opened.", nameof(url));
        }
        StartShell(uri.AbsoluteUri);
    }

    /// <summary>
    /// Windows tools start directly, with their full path. Looking a name or a "ms-settings:" link up
    /// through the shell would read the user's part of the registry, which any program can change.
    /// </summary>
    public void OpenShortcut(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return;
        }
        var space = command.IndexOf(' ');
        var name = space < 0 ? command : command[..space];
        var arguments = space < 0 ? "" : command[(space + 1)..];
        if (name.Contains(':'))
        {
            StartShell(command);
            return;
        }

        var file = CleanStart.Find(name);
        if (file is null)
        {
            // Windows Terminal is a Store app; its link sits in the user's profile.
            var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Microsoft\WindowsApps", name + ".exe");
            if (!File.Exists(alias))
            {
                throw new FileNotFoundException($"{name} is not part of this Windows edition.");
            }
            StartShell(alias);
            return;
        }
        (file, arguments) = Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".msc" => (CleanStart.Find("mmc.exe")!, $"\"{file}\""),
            ".cpl" => (CleanStart.Find("control.exe")!, $"\"{file}\""),
            _ => (file, arguments)
        };
        var start = new ProcessStartInfo(file, arguments) { UseShellExecute = !IsElevated, WorkingDirectory = Environment.SystemDirectory };
        // A console the user opens keeps the user's PATH, like every console opened as administrator.
        if (IsElevated && name is not ("cmd" or "powershell"))
        {
            CleanStart.Apply(start, userTemp: true);
        }
        Process.Start(start)?.Dispose();
    }

    public void OpenPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }
        StartShell(path);
    }

    public void RestartExplorer()
    {
        foreach (var process in Process.GetProcessesByName("explorer"))
        {
            try
            {
                process.Kill();
            }
            catch (Exception)
            {
                // Explorer may already be exiting.
            }
            finally
            {
                process.Dispose();
            }
        }

        // Windows restarts the shell by itself, without administrator rights. Help only when it does not.
        for (var wait = 0; wait < 15; wait++)
        {
            Thread.Sleep(200);
            var running = Process.GetProcessesByName("explorer");
            Array.ForEach(running, p => p.Dispose());
            if (running.Length > 0)
            {
                return;
            }
        }
        try
        {
            Process.Start(new ProcessStartInfo(CleanStart.Find("explorer.exe")!) { UseShellExecute = false })?.Dispose();
        }
        catch (Exception)
        {
            // Signing out and in brings the desktop back.
        }
    }

    /// <summary>Hands the target to the running Explorer, which opens it without this app's administrator rights.</summary>
    private static void StartShell(string target) =>
        Process.Start(new ProcessStartInfo(CleanStart.Find("explorer.exe")!, $"\"{target}\"") { UseShellExecute = false })?.Dispose();

    /// <summary>
    /// Creates a per-user data folder. If Windows refuses (restricted account, broken profile,
    /// security software), the path is still returned: saving state then fails quietly in
    /// <c>JsonFile.Write</c> instead of stopping the app at startup ("could not start" in 0.2.6).
    /// </summary>
    private static string EnsureDirectory(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or NotSupportedException)
        {
            // State persistence is optional; the app must still start.
        }
        return path;
    }

    private static bool CheckElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string ResolveDownloads()
    {
        var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        try
        {
            var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
            var result = SHGetKnownFolderPath(id, 0, IntPtr.Zero, out var pointer);
            if (result != 0 || pointer == IntPtr.Zero)
            {
                return fallback;
            }
            try
            {
                return Marshal.PtrToStringUni(pointer) ?? fallback;
            }
            finally
            {
                Marshal.FreeCoTaskMem(pointer);
            }
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath(
        [MarshalAs(UnmanagedType.LPStruct)] Guid rfid,
        uint flags,
        IntPtr token,
        out IntPtr path);
}
