namespace Atom.Toolbox.Infrastructure.SystemInfo;

/// <summary>
/// The app version as "major.minor.patch", read from the assembly. Set it only in
/// <c>Directory.Build.props</c>; the installer (<c>installer/AtomToolboxSetup.cs</c>) and
/// <c>build.ps1</c> are separate builds and keep their own copy.
/// </summary>
public static class AppVersion
{
    public static string Text { get; } = Read();

    private static string Read()
    {
        var version = typeof(AppVersion).Assembly.GetName().Version;
        return version is null ? "0.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
    }
}
