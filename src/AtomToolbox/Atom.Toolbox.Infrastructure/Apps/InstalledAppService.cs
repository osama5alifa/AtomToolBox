using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Domain.Common;
using Atom.Toolbox.Domain.Maintenance;
using Atom.Toolbox.Infrastructure.Processes;
using Microsoft.Win32;

namespace Atom.Toolbox.Infrastructure.Apps;

/// <summary>
/// Desktop applications come from the native Uninstall registry keys (fast, no shell);
/// MSIX/Store packages come from a single Get-AppxPackage pass.
/// </summary>
public sealed partial class InstalledAppService(IProcessRunner processes, IEnvironmentService environment) : IInstalledAppService
{
    private static readonly string[] UninstallRoots =
    [
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall",
        @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
    ];

    internal static int ListedWaitSeconds { get; set; } = 20;

    private readonly object _gate = new();
    private (DateTimeOffset Time, int Changes, IReadOnlyList<InstalledApp> Apps)? _cache;

    public async Task<IReadOnlyList<InstalledApp>> ListAsync(
        IProgress<IReadOnlyList<InstalledApp>>? desktopApps = null,
        CancellationToken cancellationToken = default)
    {
        while (true)
        {
            var changes = AppChanges.Count;
            lock (_gate)
            {
                if (_cache is { } cached && cached.Changes == changes && DateTimeOffset.UtcNow - cached.Time < TimeSpan.FromMinutes(2))
                {
                    return cached.Apps;
                }
            }

            var apps = new List<InstalledApp>();
            apps.AddRange(await Task.Run(() => ReadRegistryApps().ToArray(), cancellationToken).ConfigureAwait(false));
            desktopApps?.Report(Unique(apps));
            apps.AddRange(await ReadStoreAppsAsync(cancellationToken).ConfigureAwait(false));

            var unique = Unique(apps);
            if (changes != AppChanges.Count)
            {
                continue; // Something was installed or removed while this was read.
            }
            lock (_gate)
            {
                _cache = (DateTimeOffset.UtcNow, changes, unique);
            }
            return unique;
        }
    }

    private static InstalledApp[] Unique(IEnumerable<InstalledApp> apps) => apps
        .GroupBy(a => a.Name + "|" + a.Version, StringComparer.OrdinalIgnoreCase)
        .Select(g => g.First())
        .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
        .ToArray();

    public async Task<OperationResult> UninstallAsync(InstalledApp app, CancellationToken cancellationToken = default)
    {
        try
        {
            return await RemoveAsync(app, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            AppChanges.Add();
        }
    }

    private async Task<OperationResult> RemoveAsync(InstalledApp app, CancellationToken cancellationToken)
    {
        if (app.IsWindowsApp)
        {
            if (string.IsNullOrWhiteSpace(app.PackageFullName))
            {
                return OperationResult.Fail("The package name is missing.");
            }

            var fullName = app.PackageFullName.Replace("'", "''");
            var script =
                "$ErrorActionPreference='Stop'; " +
                $"$p = @(Get-AppxPackage -AllUsers | Where-Object {{ $_.PackageFullName -eq '{fullName}' }}); " +
                "if ($p.Count -eq 0) { throw 'Windows does not list this app any more. Refresh the list.' }; " +
                "$p | Remove-AppxPackage -AllUsers -ErrorAction Stop; " +
                $"if (Get-AppxPackage | Where-Object {{ $_.PackageFullName -eq '{fullName}' }}) {{ throw 'The app is still installed.' }}";
            var result = await processes.RunAsync(PowerShell.Command(script, TimeSpan.FromMinutes(2)), cancellationToken)
                .ConfigureAwait(false);
            return result.Ok
                ? OperationResult.Success
                : OperationResult.Fail(FirstError(result) ?? "Windows could not remove the app.");
        }

        if (string.IsNullOrWhiteSpace(app.UninstallString))
        {
            return OperationResult.Fail("This application has no uninstall command.");
        }

        if (Parse(app.UninstallString) is not { } command)
        {
            return OperationResult.Fail("The program's uninstall command does not point to a file on this PC. Use Windows Settings > Apps.");
        }

        // Any normal program can write an HKCU entry, or replace a program in the user's own folders.
        var limited = environment.IsElevated && (app.PerUser || InUserFolder(command.File));
        int exitCode;
        try
        {
            using var process = (limited ? UserRights.Start(command.File, command.Arguments, Environment.SystemDirectory) : null)
                                ?? StartNormal(command.File, command.Arguments);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(30));
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            exitCode = process.ExitCode;
        }
        catch (OperationCanceledException)
        {
            return OperationResult.Fail("The uninstaller did not finish in time.");
        }
        catch (System.ComponentModel.Win32Exception ex) when (limited && ex.NativeErrorCode == 740) // ELEVATION_REQUIRED
        {
            return OperationResult.Fail("This uninstaller wants administrator rights, but any program could have changed it. " +
                                        "If you trust it, remove the app in Windows Settings > Apps.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
        {
            return OperationResult.Fail("The uninstaller could not be started: " + ex.Message);
        }

        if (exitCode == 1602)
        {
            return OperationResult.Fail("The uninstall was cancelled.");
        }
        // 1641 and 3010: removed, Windows wants a restart.
        if (exitCode is not (0 or 1641 or 3010))
        {
            return OperationResult.Fail($"The uninstaller exited with code {exitCode}.");
        }

        // Many uninstallers copy themselves, start the copy and end at once.
        for (var second = 0; second < ListedWaitSeconds && StillListed(app); second++)
        {
            await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
        }
        return StillListed(app)
            ? OperationResult.Fail("The uninstaller ran, but Windows still lists the app. Finish the uninstaller's window, then refresh the list.")
            : OperationResult.Success;
    }

    /// <summary>Program and arguments of an uninstall command, without cmd. Null when the program is not found.</summary>
    internal static (string File, string Arguments)? Parse(string command)
    {
        command = command.Trim();
        // 0.2.7 passed the product code without its braces, which msiexec takes for a file name.
        if (MsiPattern().Match(command) is { Success: true } msi && CleanStart.Find("msiexec.exe") is { } msiexec)
        {
            return (msiexec, $"/x {{{msi.Groups["product"].Value}}} /norestart");
        }

        if (command.StartsWith('"'))
        {
            var end = command.IndexOf('"', 1);
            return end > 1 && CleanStart.Find(command[1..end]) is { } quoted ? (quoted, command[(end + 1)..].Trim()) : null;
        }
        // Without quotes: the first ".exe" that is a real file, so "C:\Program.exe" is never tried by accident.
        foreach (Match match in ProgramEnd().Matches(command))
        {
            if (CleanStart.Find(command[..match.Index] + match.Groups["ext"].Value) is { } file)
            {
                return (file, command[(match.Index + match.Groups["ext"].Length)..].Trim());
            }
        }
        var space = command.IndexOf(' ');
        return CleanStart.Find(space < 0 ? command : command[..space]) is { } bare ? (bare, space < 0 ? "" : command[(space + 1)..].Trim()) : null;
    }

    private static bool InUserFolder(string file) => Path.GetFullPath(file).StartsWith(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static Process StartNormal(string file, string arguments)
    {
        var start = new ProcessStartInfo(file, arguments) { UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory };
        CleanStart.Apply(start);
        return Process.Start(start) ?? throw new InvalidOperationException("Windows did not start it.");
    }

    private static bool StillListed(InstalledApp app)
    {
        if (app.RegistryPath?.Split('|') is not [var path, var bits])
        {
            return false;
        }
        var view = bits == "32" ? RegistryView.Registry32 : RegistryView.Registry64;
        using var hive = RegistryKey.OpenBaseKey(app.PerUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, view);
        using var entry = hive.OpenSubKey(path[(path.IndexOf('\\') + 1)..]);
        return entry?.GetValue("DisplayName") is not null;
    }

    private static IEnumerable<InstalledApp> ReadRegistryApps()
    {
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                foreach (var root in UninstallRoots)
                {
                    using var uninstall = baseKey.OpenSubKey(root);
                    if (uninstall is null)
                    {
                        continue;
                    }

                    foreach (var subName in uninstall.GetSubKeyNames())
                    {
                        using var entry = uninstall.OpenSubKey(subName);
                        if (entry is null)
                        {
                            continue;
                        }

                        var name = entry.GetValue("DisplayName")?.ToString()?.Trim();
                        if (string.IsNullOrWhiteSpace(name))
                        {
                            continue;
                        }

                        var systemComponent = entry.GetValue("SystemComponent");
                        if (systemComponent is int component && component == 1)
                        {
                            continue;
                        }

                        var size = entry.GetValue("EstimatedSize");
                        yield return new InstalledApp(
                            name,
                            entry.GetValue("Publisher")?.ToString()?.Trim() ?? "",
                            entry.GetValue("DisplayVersion")?.ToString()?.Trim() ?? "",
                            size is int kb ? Math.Max(0, kb) : 0,
                            CleanStart.Expand(entry.GetValue("UninstallString", null, RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString() ?? ""),
                            false,
                            null,
                            entry.GetValue("InstallLocation")?.ToString(),
                            hive == RegistryHive.CurrentUser,
                            entry.Name + (view == RegistryView.Registry32 ? "|32" : "|64"));
                    }
                }
            }
        }
    }

    private async Task<IReadOnlyList<InstalledApp>> ReadStoreAppsAsync(CancellationToken cancellationToken)
    {
        const string script = """
            $ErrorActionPreference = 'SilentlyContinue'
            Get-AppxPackage |
              Where-Object { $_.Name -notmatch 'Microsoft\.Windows\.|Microsoft\.VCLibs|Microsoft\.UI\.Xaml|Microsoft\.NET|Windows\.' } |
              Sort-Object Name |
              ForEach-Object {
                $display = $_.Name
                $manifest = Get-AppxPackageManifest -Package $_.PackageFullName -ErrorAction SilentlyContinue
                if ($manifest -and $manifest.Package.Properties.DisplayName -and $manifest.Package.Properties.DisplayName -notmatch '^ms-') {
                  $display = $manifest.Package.Properties.DisplayName
                }
                [PSCustomObject]@{
                  name = $display
                  publisher = $_.Publisher
                  version = [string]$_.Version
                  packageName = $_.PackageFullName
                  installLocation = $_.InstallLocation
                }
              } | ConvertTo-Json -Compress
            """;

        var result = await processes.RunAsync(PowerShell.Command(script, TimeSpan.FromSeconds(45)), cancellationToken)
            .ConfigureAwait(false);
        using var document = PowerShell.ParseJson(result.StandardOutput);
        if (document is null)
        {
            return [];
        }

        var apps = new List<InstalledApp>();
        foreach (var element in AsArray(document.RootElement))
        {
            var name = GetString(element, "name");
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            apps.Add(new InstalledApp(
                name,
                GetString(element, "publisher"),
                GetString(element, "version"),
                0,
                "",
                true,
                GetString(element, "packageName"),
                GetString(element, "installLocation")));
        }
        return apps;
    }

    private static IEnumerable<JsonElement> AsArray(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Array => element.EnumerateArray().ToArray(),
        JsonValueKind.Object => [element],
        _ => []
    };

    private static string GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    private static string? FirstError(ProcessResult result)
    {
        var text = result.StandardError.Length > 0 ? result.StandardError : result.StandardOutput;
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
    }

    [GeneratedRegex(@"^""?([a-z]:\\[^""]*\\)?msiexec(\.exe)?""?\s.*\{(?<product>[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12})\}", RegexOptions.IgnoreCase)]
    private static partial Regex MsiPattern();

    [GeneratedRegex(@"(?<ext>\.(exe|com|bat|cmd))(?=\s|$)", RegexOptions.IgnoreCase)]
    private static partial Regex ProgramEnd();
}
