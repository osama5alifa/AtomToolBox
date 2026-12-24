using System.Diagnostics;
using Atom.Toolbox.Infrastructure.SystemInfo;

namespace Atom.Toolbox.Infrastructure.Processes;

/// <summary>
/// Programs this elevated app starts get a full path and a fixed environment. Any normal program can
/// change the user's PATH, PSModulePath, COR_*, CORECLR_* and DOTNET_* variables; none of them is passed on.
/// </summary>
internal static class CleanStart
{
    private static readonly string System32 = Environment.SystemDirectory;
    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static readonly string PowerShellHome = Path.Combine(System32, "WindowsPowerShell", "v1.0");
    private static readonly string[] Folders = [System32, Windows, Path.Combine(System32, "wbem"), PowerShellHome];

    /// <summary>A temp folder that only administrators can write to. The self-test replaces it.</summary>
    public static Func<string> TempFolder { get; set; } = () =>
        Directory.CreateDirectory(Path.Combine(new EnvironmentService().ProtectedDirectory, "temp")).FullName;

    /// <summary>Removes what setups and uninstallers left in the temp folder more than a day ago.</summary>
    public static void RemoveOldTempFiles()
    {
        foreach (var entry in new DirectoryInfo(TempFolder()).EnumerateFileSystemInfos())
        {
            try
            {
                if (entry.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-1))
                {
                    continue;
                }
                if (entry is DirectoryInfo folder)
                {
                    folder.Delete(recursive: true);
                }
                else
                {
                    entry.Delete();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Still in use.
            }
        }
    }

    private static readonly Lazy<Dictionary<string, string>> Variables = new(() =>
    {
        static string Folder(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);
        var user = Folder(Environment.SpecialFolder.UserProfile);
        var programData = Folder(Environment.SpecialFolder.CommonApplicationData);
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["SystemRoot"] = Windows,
            ["windir"] = Windows,
            ["SystemDrive"] = Path.GetPathRoot(Windows)!.TrimEnd('\\'),
            ["ComSpec"] = Path.Combine(System32, "cmd.exe"),
            ["PATH"] = string.Join(';', Folders),
            ["PATHEXT"] = ".COM;.EXE;.BAT;.CMD;.VBS;.VBE;.JS;.JSE;.WSF;.WSH;.MSC",
            ["PSModulePath"] = Path.Combine(PowerShellHome, "Modules"),
            ["ProgramData"] = programData,
            ["ALLUSERSPROFILE"] = programData,
            ["ProgramFiles"] = Folder(Environment.SpecialFolder.ProgramFiles),
            ["ProgramW6432"] = Folder(Environment.SpecialFolder.ProgramFiles),
            ["ProgramFiles(x86)"] = Folder(Environment.SpecialFolder.ProgramFilesX86),
            ["CommonProgramFiles"] = Folder(Environment.SpecialFolder.CommonProgramFiles),
            ["CommonProgramW6432"] = Folder(Environment.SpecialFolder.CommonProgramFiles),
            ["CommonProgramFiles(x86)"] = Folder(Environment.SpecialFolder.CommonProgramFilesX86),
            ["PUBLIC"] = Path.GetDirectoryName(Folder(Environment.SpecialFolder.CommonDocuments)) ?? "",
            ["USERPROFILE"] = user,
            ["HOMEDRIVE"] = Path.GetPathRoot(user)!.TrimEnd('\\'),
            ["HOMEPATH"] = user[(Path.GetPathRoot(user)!.Length - 1)..],
            ["APPDATA"] = Folder(Environment.SpecialFolder.ApplicationData),
            ["LOCALAPPDATA"] = Folder(Environment.SpecialFolder.LocalApplicationData),
            ["USERNAME"] = Environment.UserName,
            ["USERDOMAIN"] = Environment.UserDomainName,
            ["COMPUTERNAME"] = Environment.MachineName,
            ["OS"] = "Windows_NT",
            ["NUMBER_OF_PROCESSORS"] = Environment.ProcessorCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["PROCESSOR_ARCHITECTURE"] = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture ==
                                         System.Runtime.InteropServices.Architecture.Arm64 ? "ARM64" : "AMD64"
        };
    });

    /// <summary>The full path of a Windows program given by name, or null when Windows does not have it.</summary>
    public static string? Find(string program)
    {
        if (Path.IsPathFullyQualified(program))
        {
            return File.Exists(program) ? program : null;
        }
        if (program.Length == 0 || Path.GetFileName(program) != program)
        {
            return null;
        }
        var name = Path.HasExtension(program) ? program : program + ".exe";
        return Folders.Select(folder => Path.Combine(folder, name)).FirstOrDefault(File.Exists);
    }

    /// <summary>Fills in %NAME% from the fixed environment, never from the user's own variables.</summary>
    public static string Expand(string text) => System.Text.RegularExpressions.Regex.Replace(
        text, "%([^%]+)%", match => Variables.Value.GetValueOrDefault(match.Groups[1].Value, match.Value));

    /// <param name="userTemp">For vendor setups: what they start later may run without administrator rights and needs the normal temp folder.</param>
    public static void Apply(ProcessStartInfo start, bool userTemp = false)
    {
        start.Environment.Clear();
        foreach (var (name, value) in Variables.Value)
        {
            start.Environment[name] = value;
        }
        var temp = userTemp ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp") : TempFolder();
        start.Environment["TEMP"] = temp;
        start.Environment["TMP"] = temp;
    }
}
