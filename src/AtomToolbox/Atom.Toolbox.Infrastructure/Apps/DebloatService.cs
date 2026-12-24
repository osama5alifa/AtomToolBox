using System.Text.Json;
using System.Text.RegularExpressions;
using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Domain.Maintenance;
using Atom.Toolbox.Infrastructure.Processes;

namespace Atom.Toolbox.Infrastructure.Apps;

/// <summary>
/// AppX inventory and removal.
/// The scan lists the curated catalog groups plus every other installed app package, so any
/// app can be removed. Windows components that Windows marks as not removable are listed as
/// "advanced" and removed with the AppX end-of-life marker. Packages that keep Windows working
/// (shell, Start, Settings, sign-in, frameworks) are never listed.
/// Package names reach PowerShell only after they match <see cref="PackageName"/> and appear in
/// the latest scan; nothing typed in the UI is interpolated.
/// </summary>
public sealed partial class DebloatService(
    IProcessRunner processes,
    IDebloatCatalog catalog,
    IEnvironmentService environment) : IDebloatService
{
    public const string OtherCategory = "OTHER INSTALLED APPS";
    public const string ComponentCategory = "WINDOWS COMPONENTS (ADVANCED)";

    private static readonly TimeSpan ScanTimeout = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan RemoveTimeout = TimeSpan.FromMinutes(20);

    /// <summary>
    /// Never offered for removal: removing any of these breaks Start, the taskbar, Settings,
    /// sign-in, the lock screen, Windows Search, printing dialogs or every Store app.
    /// </summary>
    internal static readonly HashSet<string> NeverRemove = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.Windows.ShellExperienceHost",
        "Microsoft.Windows.StartMenuExperienceHost",
        "MicrosoftWindows.Client.CBS",
        "MicrosoftWindows.Client.Core",
        "MicrosoftWindows.Client.FileExp",
        "MicrosoftWindows.Client.WebExperience",
        "MicrosoftWindows.UndockedDevKit",
        "Microsoft.Windows.Search",
        "windows.immersivecontrolpanel",
        "Microsoft.AAD.BrokerPlugin",
        "Microsoft.AccountsControl",
        "Microsoft.CredDialogHost",
        "Microsoft.LockApp",
        "Microsoft.Win32WebViewHost",
        "Microsoft.Windows.CloudExperienceHost",
        "Microsoft.Windows.OOBENetworkCaptivePortal",
        "Microsoft.Windows.OOBENetworkConnectionFlow",
        "Microsoft.AsyncTextService",
        "Microsoft.Windows.Apprep.ChxApp",
        "Microsoft.BioEnrollment",
        "Microsoft.Windows.XGpuEjectDialog",
        "Windows.PrintDialog",
        "Windows.CBSPreview",
        "NcsiUwpApp",
        "Microsoft.Windows.ShellExperienceHost",
        "Microsoft.SecHealthUI",
        "Microsoft.WindowsAppRuntime",
        "Microsoft.DesktopAppInstaller.Native"
    };

    /// <summary>Framework and runtime prefixes: other apps depend on them.</summary>
    private static readonly string[] NeverRemovePrefixes =
    [
        "Microsoft.VCLibs", "Microsoft.UI.Xaml", "Microsoft.NET.", "Microsoft.WindowsAppRuntime",
        "Microsoft.Services.Store.Engagement", "Microsoft.Advertising.Xaml", "Microsoft.DirectXRuntime",
        "MicrosoftCorporationII.WinAppRuntime", "Microsoft.LanguageExperiencePack", "Microsoft.Windows.Ai."
    ];

    /// <summary>Removable, but other features rely on them. Shown with a CAUTION badge.</summary>
    private static readonly Dictionary<string, string> CautionNotes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Microsoft.WindowsStore"] = "Without the Store you cannot install or update Store apps.",
        ["Microsoft.DesktopAppInstaller"] = "Provides winget and .appx installs.",
        ["Microsoft.StorePurchaseApp"] = "Needed for Store purchases.",
        ["Microsoft.XboxIdentityProvider"] = "Needed for Xbox and Game Pass sign-in.",
        ["Microsoft.Xbox.TCUI"] = "Used by games for Xbox sign-in dialogs.",
        ["Microsoft.Windows.SecHealthUI"] = "This is the Windows Security app.",
        ["Microsoft.Windows.ContentDeliveryManager"] = "Also provides Windows Spotlight lock-screen images.",
        ["Microsoft.WindowsCalculator"] = "The Windows calculator.",
        ["Microsoft.Windows.Photos"] = "The default image viewer.",
        ["Microsoft.HEIFImageExtension"] = "Opens HEIF/HEIC photos.",
        ["Microsoft.WebpImageExtension"] = "Opens WebP images.",
        ["Microsoft.VP9VideoExtensions"] = "Plays VP9 video.",
        ["Microsoft.WebMediaExtensions"] = "Plays OGG/Vorbis/Theora media.",
        ["Microsoft.HEVCVideoExtension"] = "Plays HEVC/H.265 video."
    };

    /// <summary>Friendly names for package ids that do not explain themselves.</summary>
    private static readonly Dictionary<string, string> FriendlyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Microsoft.549981C3F5F10"] = "Cortana",
        ["Microsoft.MSPaint"] = "Paint 3D",
        ["Microsoft.Microsoft3DViewer"] = "3D Viewer",
        ["Microsoft.WindowsStore"] = "Microsoft Store",
        ["Microsoft.StorePurchaseApp"] = "Store Purchase App",
        ["Microsoft.DesktopAppInstaller"] = "App Installer (winget)",
        ["Microsoft.Windows.Photos"] = "Photos",
        ["Microsoft.WindowsCalculator"] = "Calculator",
        ["Microsoft.Wallet"] = "Microsoft Pay (Wallet)",
        ["Microsoft.Winget.Source"] = "winget package source",
        ["Microsoft.MicrosoftEdge"] = "Microsoft Edge (legacy UWP)",
        ["Microsoft.MicrosoftEdgeDevToolsClient"] = "Edge DevTools client (legacy)",
        ["Microsoft.Windows.ContentDeliveryManager"] = "Content Delivery Manager (suggested apps, Spotlight)",
        ["Microsoft.Windows.ParentalControls"] = "Parental Controls",
        ["Microsoft.Windows.PeopleExperienceHost"] = "People bar",
        ["Microsoft.Windows.NarratorQuickStart"] = "Narrator Quick Start",
        ["Microsoft.Windows.SecureAssessmentBrowser"] = "Take a Test",
        ["Microsoft.Windows.CallingShellApp"] = "Calling shell (Phone Link calls)",
        ["Microsoft.Windows.CapturePicker"] = "Capture picker",
        ["Microsoft.Windows.AssignedAccessLockApp"] = "Kiosk (assigned access) lock app",
        ["Microsoft.Windows.PinningConfirmationDialog"] = "Pinning confirmation dialog",
        ["Microsoft.Windows.SecHealthUI"] = "Windows Security app",
        ["Microsoft.XboxGameCallableUI"] = "Xbox game UI",
        ["Microsoft.ECApp"] = "Eye Control",
        ["Microsoft.XboxIdentityProvider"] = "Xbox Identity Provider",
        ["Microsoft.Xbox.TCUI"] = "Xbox TCUI"
    };

    private readonly object _gate = new();
    private (DateTimeOffset Time, int Changes, DebloatScanResult Result)? _cache;

    public async Task<DebloatScanResult> ScanAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        var changes = AppChanges.Count;
        lock (_gate)
        {
            if (!force && _cache is { } cached && cached.Changes == changes && DateTimeOffset.UtcNow - cached.Time < TimeSpan.FromSeconds(60))
            {
                return cached.Result;
            }
        }

        var snapshot = await ReadSnapshotAsync(cancellationToken).ConfigureAwait(false);
        if (snapshot is null)
        {
            return new DebloatScanResult([], environment.IsElevated, true, "The AppX scan returned no readable result.");
        }

        var result = BuildResult(snapshot);
        lock (_gate)
        {
            if (_cache is not { } newer || newer.Changes <= changes)
            {
                _cache = (DateTimeOffset.UtcNow, changes, result);
            }
        }
        return result;
    }

    private DebloatScanResult BuildResult(Snapshot snapshot)
    {
        var installedByName = snapshot.Installed
            .Where(p => p.Name.Length > 0)
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var provisionedByName = snapshot.Provisioned
            .Where(p => p.Family.Length > 0)
            .GroupBy(p => p.Family, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        var apps = new List<DebloatApp>();
        var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Curated catalog groups.
        foreach (var entry in catalog.Entries)
        {
            var names = entry.PackageNames.Where(n => !IsNeverRemove(n)).ToArray();
            foreach (var name in entry.PackageNames)
            {
                covered.Add(name);
            }

            var installed = names.SelectMany(name => installedByName.TryGetValue(name, out var list) ? list : []).ToList();
            var provisioned = names.Sum(name => provisionedByName.GetValueOrDefault(name));
            var system = installed.Any(p => p.NonRemovable || p.IsSystem);
            apps.Add(new DebloatApp(
                entry.Id, entry.Name, entry.Category, entry.Description, names,
                installed.Count, provisioned, 0,
                installed.Count > 0 || provisioned > 0,
                Advanced: system,
                Caution: names.Any(CautionNotes.ContainsKey)));
        }

        // 2. Every other installed app package, so anything can be removed.
        foreach (var (name, packages) in installedByName.OrderBy(kv => DisplayName(kv.Key), StringComparer.OrdinalIgnoreCase))
        {
            if (covered.Contains(name) || IsNeverRemove(name) || !PackageName().IsMatch(name) ||
                packages.All(p => p.IsFramework || p.IsResource))
            {
                continue;
            }

            var system = packages.Any(p => p.NonRemovable || p.IsSystem);
            var first = packages[0];
            var note = CautionNotes.TryGetValue(name, out var caution) ? caution + " " : "";
            var description = system
                ? note + "Windows component. Windows marks it as not removable; AtomToolBox removes it with the AppX end-of-life marker. Only remove it if you know you do not need it."
                : note + $"Installed app package{(first.Publisher.Length > 0 ? " from " + first.Publisher : "")}.";

            apps.Add(new DebloatApp(
                "pkg:" + name,
                DisplayName(name),
                system ? ComponentCategory : OtherCategory,
                description,
                [name],
                packages.Count,
                provisionedByName.GetValueOrDefault(name),
                0,
                true,
                Advanced: system,
                Caution: caution is not null));
        }

        // Provisioned-only packages (not installed for any user) that are not in the catalog.
        foreach (var (family, count) in provisionedByName)
        {
            if (covered.Contains(family) || installedByName.ContainsKey(family) || IsNeverRemove(family) ||
                !PackageName().IsMatch(family))
            {
                continue;
            }
            apps.Add(new DebloatApp("pkg:" + family, DisplayName(family), OtherCategory,
                "Provisioned for new users only.", [family], 0, count, 0, true));
        }

        var partial = snapshot.Scope != "all-users" || !string.IsNullOrWhiteSpace(snapshot.ProvisionedError);
        return new DebloatScanResult(apps, environment.IsElevated, partial, snapshot.ProvisionedError);
    }

    public async Task<DebloatRemovalResult> RemoveAsync(
        IReadOnlyList<string> ids,
        IProgress<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        if (!environment.IsElevated)
        {
            return new DebloatRemovalResult(false, [], Error: "Administrator privileges are required to remove Windows apps.");
        }

        // Only ids from the latest scan are accepted, so every package name was listed by Windows
        // itself or by the shipped catalog.
        var current = await ScanAsync(force: false, cancellationToken).ConfigureAwait(false);
        var byId = current.Apps.ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);
        var selected = ids.Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(id => byId.GetValueOrDefault(id))
            .Where(a => a is { CanRemove: true })
            .Cast<DebloatApp>()
            .ToArray();
        if (selected.Length == 0)
        {
            return new DebloatRemovalResult(false, [], Error: "No valid apps were selected.");
        }

        var names = selected
            .SelectMany(e => e.PackageNames)
            .Where(n => !IsNeverRemove(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (names.Length == 0 || names.Any(n => !PackageName().IsMatch(n)))
        {
            return new DebloatRemovalResult(false, [], Error: "The selection contains an invalid package name.");
        }

        log?.Report($"Removing {selected.Length} app(s) for all users…");
        var script = BuildRemovalScript(names, dryRun: false);
        var run = await processes.RunAsync(PowerShell.Command(script, RemoveTimeout), cancellationToken).ConfigureAwait(false);
        if (run.TimedOut)
        {
            log?.Report("The removal helper timed out; verifying what was removed…");
        }
        foreach (var line in run.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("LOG ", StringComparison.Ordinal))
            {
                log?.Report(line[4..].Trim());
            }
        }

        await Task.Delay(900, cancellationToken).ConfigureAwait(false);
        AppChanges.Add();
        var verification = await ScanAsync(force: true, cancellationToken).ConfigureAwait(false);
        var after = verification.Apps.ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);

        var outcomes = new List<DebloatRemovalOutcome>();
        foreach (var entry in selected)
        {
            var errors = new List<string>();
            // A scan that could not be read lists nothing at all; that is no proof of a removal.
            if (verification.Apps.Count == 0)
            {
                errors.Add("Windows did not list the installed apps afterwards, so it is unknown whether this was removed. Scan again.");
            }
            // Dynamic entries disappear from the scan once removed; catalog entries stay with zero counts.
            if (after.TryGetValue(entry.Id, out var remaining))
            {
                if (remaining.InstalledCount > 0)
                {
                    errors.Add($"{remaining.InstalledCount} installed package(s) are still present.");
                }
                if (remaining.ProvisionedCount > 0)
                {
                    errors.Add($"{remaining.ProvisionedCount} provisioned package(s) are still present.");
                }
            }

            outcomes.Add(new DebloatRemovalOutcome(entry.Id, entry.Name, errors.Count == 0, errors, errors));
            log?.Report($"{entry.Name}: {(errors.Count == 0 ? "removed" : string.Join(" ", errors))}");
        }

        var helperError = run.Ok || run.TimedOut ? null : FirstLine(run);
        return new DebloatRemovalResult(true, outcomes, Partial: verification.Partial, Error: helperError);
    }

    internal static bool IsNeverRemove(string name) =>
        NeverRemove.Contains(name) ||
        NeverRemovePrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)) ||
        Guid.TryParse(name, out _);

    internal static string DisplayName(string packageName)
    {
        if (FriendlyNames.TryGetValue(packageName, out var friendly))
        {
            return friendly;
        }

        var name = packageName;
        foreach (var prefix in new[] { "MicrosoftWindows.", "Microsoft.Windows.", "Microsoft.", "MicrosoftCorporationII." })
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && name.Length > prefix.Length)
            {
                name = name[prefix.Length..];
                break;
            }
        }
        // Split "WindowsSoundRecorder" into "Windows Sound Recorder"; keep other publishers' ids.
        return CamelSplit().Replace(name.Replace('.', ' '), "$1 $2");
    }

    private async Task<Snapshot?> ReadSnapshotAsync(CancellationToken cancellationToken)
    {
        const string script = """
            $ErrorActionPreference = 'SilentlyContinue'
            $scope = 'all-users'
            $installed = @()
            try {
              $installed = @(Get-AppxPackage -AllUsers -ErrorAction Stop)
            } catch {
              $scope = 'current-user'
              $installed = @(Get-AppxPackage)
            }
            $provisioned = @()
            $provisionedError = ''
            try {
              $provisioned = @(Get-AppxProvisionedPackage -Online -ErrorAction Stop)
            } catch {
              $provisionedError = $_.Exception.Message
            }
            [PSCustomObject]@{
              ok = $true
              scope = $scope
              provisionedError = $provisionedError
              installed = @($installed | ForEach-Object {
                [PSCustomObject]@{
                  name = $_.Name
                  packageFullName = $_.PackageFullName
                  publisher = [string]$_.PublisherId
                  nonRemovable = [bool]$_.NonRemovable
                  framework = [bool]$_.IsFramework
                  resource = [bool]$_.IsResourcePackage
                  system = ([string]$_.SignatureKind -eq 'System')
                }
              })
              provisioned = @($provisioned | ForEach-Object {
                [PSCustomObject]@{
                  packageName = $_.PackageName
                  displayName = $_.DisplayName
                }
              })
            } | ConvertTo-Json -Compress -Depth 5
            """;

        var result = await processes.RunAsync(PowerShell.Command(script, ScanTimeout), cancellationToken).ConfigureAwait(false);
        using var document = PowerShell.ParseJson(result.StandardOutput);
        if (document is null || document.RootElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var root = document.RootElement;
        var installed = new List<InstalledPackage>();
        if (root.TryGetProperty("installed", out var installedArray))
        {
            foreach (var item in Array(installedArray))
            {
                installed.Add(new InstalledPackage(
                    GetString(item, "name"),
                    GetString(item, "packageFullName"),
                    GetString(item, "publisher"),
                    GetBool(item, "nonRemovable"),
                    GetBool(item, "framework"),
                    GetBool(item, "resource"),
                    GetBool(item, "system")));
            }
        }

        var provisioned = new List<ProvisionedPackage>();
        if (root.TryGetProperty("provisioned", out var provisionedArray))
        {
            foreach (var item in Array(provisionedArray))
            {
                var packageName = GetString(item, "packageName");
                provisioned.Add(new ProvisionedPackage(packageName.Split('_')[0], GetString(item, "displayName")));
            }
        }

        return new Snapshot(
            installed,
            provisioned,
            GetString(root, "scope") is { Length: > 0 } scope ? scope : "all-users",
            GetString(root, "provisionedError"));
    }

    /// <summary>
    /// Removal for every user, in four steps per package name:
    /// 1. <c>Remove-AppxPackage -AllUsers</c>.
    /// 2. If Windows refuses (a component marked not removable, error 0x80073CFA), add the
    ///    AppX end-of-life marker for every user and try again; then try each user on its own. The
    ///    markers added here are always deleted again: left behind, they can disturb later updates.
    /// 3. Remove the provisioned copy so new users do not get it.
    /// 4. Add a <c>Deprovisioned</c> marker so feature updates do not reinstall it.
    /// With <paramref name="dryRun"/> nothing is changed; the script only reports what it would do.
    /// </summary>
    internal static string BuildRemovalScript(IReadOnlyList<string> names, bool dryRun)
    {
        var quoted = string.Join(", ", names.Select(n => "'" + n.Replace("'", "''") + "'"));
        return $$"""
            $ErrorActionPreference = 'SilentlyContinue'
            $dry = ${{(dryRun ? "true" : "false")}}
            $store = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Appx\AppxAllUserStore'
            $sids = @('S-1-5-18') + @(Get-ChildItem -LiteralPath $store -ErrorAction SilentlyContinue |
                Where-Object { $_.PSChildName -like 'S-1-5-21-*' } | ForEach-Object { $_.PSChildName })
            function Log([string]$text) { Write-Output ('LOG ' + $text) }
            foreach ($n in @({{quoted}})) {
              $packages = @(Get-AppxPackage -AllUsers -Name $n -ErrorAction SilentlyContinue)
              foreach ($p in $packages) {
                $full = $p.PackageFullName
                if ($dry) { Log "$n -> would remove $full (end-of-life fallback for $($sids.Count) account(s))"; continue }
                $done = $false
                try { Remove-AppxPackage -Package $full -AllUsers -ErrorAction Stop; $done = $true }
                catch { Log "$n -> standard removal refused: $($_.Exception.Message.Split([char]10)[0])" }
                if (-not $done) {
                  $marks = @($sids | ForEach-Object { "$store\EndOfLife\$_\$full" } | Where-Object { -not (Test-Path -LiteralPath $_) })
                  foreach ($mark in $marks) { New-Item -Path $mark -Force -ErrorAction SilentlyContinue | Out-Null }
                  try { Remove-AppxPackage -Package $full -AllUsers -ErrorAction Stop; $done = $true; Log "$n -> removed with the end-of-life marker" }
                  catch {
                    foreach ($sid in $sids) {
                      try { Remove-AppxPackage -Package $full -User $sid -ErrorAction Stop; $done = $true } catch { }
                    }
                    if (-not $done) { Log "$n -> could not be removed: $($_.Exception.Message.Split([char]10)[0])" }
                  }
                  finally {
                    foreach ($mark in $marks) { Remove-Item -LiteralPath $mark -Recurse -Force -ErrorAction SilentlyContinue }
                  }
                }
                if ($done) {
                  New-Item -Path "$store\Deprovisioned\$($p.PackageFamilyName)" -Force -ErrorAction SilentlyContinue | Out-Null
                  Log "$n -> removed"
                }
              }
              foreach ($pp in @(Get-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Where-Object { $_.PackageName -like ($n + '_*') })) {
                if ($dry) { Log "$n -> would remove provisioned copy $($pp.PackageName)"; continue }
                try { Remove-AppxProvisionedPackage -Online -PackageName $pp.PackageName -ErrorAction Stop | Out-Null; Log "$n -> provisioned copy removed" }
                catch { Log "$n -> provisioned copy kept: $($_.Exception.Message.Split([char]10)[0])" }
              }
              if (-not $packages -and $dry) { Log "$n -> not installed" }
            }
            Write-Output 'DONE'
            """;
    }

    private static IEnumerable<JsonElement> Array(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Array => element.EnumerateArray().ToArray(),
        JsonValueKind.Object => [element],
        _ => []
    };

    private static string GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    private static bool GetBool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static string? FirstLine(ProcessResult result)
    {
        var text = result.StandardError.Length > 0 ? result.StandardError : result.StandardOutput;
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
    }

    private sealed record InstalledPackage(
        string Name, string PackageFullName, string Publisher,
        bool NonRemovable, bool IsFramework, bool IsResource, bool IsSystem);

    private sealed record ProvisionedPackage(string Family, string DisplayName);

    private sealed record Snapshot(
        IReadOnlyList<InstalledPackage> Installed,
        IReadOnlyList<ProvisionedPackage> Provisioned,
        string Scope,
        string ProvisionedError);

    [GeneratedRegex(@"^[A-Za-z0-9._-]+$")]
    private static partial Regex PackageName();

    [GeneratedRegex(@"([a-z0-9])([A-Z])")]
    private static partial Regex CamelSplit();
}
