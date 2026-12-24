using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Atom.Toolbox.Infrastructure.SystemInfo;

/// <summary>
/// The ATOM_* variables for tests and measurements. Any program can set a variable before it starts
/// this app. After a UAC prompt the app has more rights than that program, so there they are ignored.
/// </summary>
public static class TestMode
{
    private static readonly Lazy<bool> Allowed = new(() => !RaisedByUac());

    public static string? Variable(string name) =>
        Allowed.Value && Environment.GetEnvironmentVariable(name) is { } value && !string.IsNullOrWhiteSpace(value) ? value : null;

    /// <summary>TokenElevationTypeFull (2): this process has the raised half of a split administrator token.</summary>
    private static bool RaisedByUac()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return !GetTokenInformation(identity.Token, 18, out var type, sizeof(int), out _) || type == 2;
        }
        catch (Exception)
        {
            return true;
        }
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(IntPtr token, int kind, out int value, int size, out int needed);
}
