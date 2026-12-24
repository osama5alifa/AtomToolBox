using System.Reflection;

namespace Atom.Toolbox.Infrastructure.SystemInfo;

/// <summary>
/// The app version as "major.minor.patch", read from the assembly. Set it only in
/// <c>Directory.Build.props</c>; the installer (<c>installer/AtomToolboxSetup.cs</c>) and
/// <c>build.ps1</c> are separate builds and keep their own copy.
/// </summary>
public static class AppVersion
{
    public static string Text { get; } = Read();

    /// <summary>Version and build date, for example "0.2.8+2026-12-22".</summary>
    public static string Full { get; } =
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? Text;

    /// <summary>The day this build was made, as "yyyy-MM-dd".</summary>
    public static string BuildDate { get; } = Full[(Full.IndexOf('+') + 1)..];

    private static string Read()
    {
        var version = typeof(AppVersion).Assembly.GetName().Version;
        return version is null ? "0.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
    }
}
