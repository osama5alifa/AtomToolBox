using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Atom.Toolbox.Infrastructure.Processes;

/// <summary>
/// Work with the rights Explorer has, so without the administrator rights of this app: for commands
/// and folders that a normal program could have prepared.
/// </summary>
internal static class UserRights
{
    /// <summary>File work in the user's own folders. A planted link then reaches nothing the user could not reach anyway.</summary>
    public static void Run(bool elevated, Action action)
    {
        using var token = elevated ? ShellToken() : null;
        if (token is null)
        {
            action();
            return;
        }
        WindowsIdentity.RunImpersonated(token, action);
    }

    /// <summary>Null when Explorer belongs to another account; that account cannot write to this one's folders or HKCU.</summary>
    public static Process? Start(string file, string arguments, string workingDirectory)
    {
        using var token = ShellToken();
        if (token is null)
        {
            return null;
        }
        if (!CreateEnvironmentBlock(out var environment, token, false))
        {
            throw new Win32Exception();
        }
        try
        {
            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
            var commandLine = new StringBuilder($"\"{file}\" {arguments}".TrimEnd());
            if (!CreateProcessWithTokenW(token, 0, file, commandLine, 0x0400 /* UNICODE_ENVIRONMENT */, environment, workingDirectory, ref startup, out var started))
            {
                throw new Win32Exception();
            }
            try
            {
                // The open handle keeps the process id reserved until Process has its own.
                var process = Process.GetProcessById(started.ProcessId);
                _ = process.SafeHandle;
                return process;
            }
            finally
            {
                CloseHandle(started.Thread);
                CloseHandle(started.Process);
            }
        }
        finally
        {
            DestroyEnvironmentBlock(environment);
        }
    }

    private static SafeAccessTokenHandle? ShellToken()
    {
        var window = GetShellWindow();
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out var shellId) == 0)
        {
            throw new InvalidOperationException("Explorer is not running, so this could not be done without administrator rights.");
        }
        var shell = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, shellId);
        if (shell == IntPtr.Zero)
        {
            throw new Win32Exception();
        }
        try
        {
            if (!OpenProcessToken(shell, 0x0002 /* TOKEN_DUPLICATE */, out var token))
            {
                throw new Win32Exception();
            }
            using (token)
            {
                // QUERY | ASSIGN_PRIMARY | DUPLICATE | ADJUST_DEFAULT | ADJUST_SESSIONID, SecurityImpersonation, TokenPrimary
                if (!DuplicateTokenEx(token, 0x018B, IntPtr.Zero, 2, 1, out var copy))
                {
                    throw new Win32Exception();
                }
                using var theirs = new WindowsIdentity(copy.DangerousGetHandle());
                using var mine = WindowsIdentity.GetCurrent();
                if (theirs.User == mine.User)
                {
                    return copy;
                }
                copy.Dispose();
                return null;
            }
        }
        finally
        {
            CloseHandle(shell);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string? Reserved;
        public string? Desktop;
        public string? Title;
        public int X, Y, Width, Height, CharsX, CharsY, Fill, Flags;
        public short ShowWindow, Reserved2Size;
        public IntPtr Reserved2, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Process;
        public IntPtr Thread;
        public int ProcessId;
        public int ThreadId;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out SafeAccessTokenHandle token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(SafeAccessTokenHandle token, uint access, IntPtr attributes, int level, int type, out SafeAccessTokenHandle copy);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool CreateEnvironmentBlock(out IntPtr environment, SafeAccessTokenHandle token, bool inherit);

    [DllImport("userenv.dll")]
    private static extern bool DestroyEnvironmentBlock(IntPtr environment);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessWithTokenW(SafeAccessTokenHandle token, uint logonFlags, string application, StringBuilder commandLine,
        uint flags, IntPtr environment, string workingDirectory, ref StartupInfo startup, out ProcessInformation information);
}
