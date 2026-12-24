using System.Security.AccessControl;
using System.Security.Principal;
using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Infrastructure.Apps;
using Atom.Toolbox.Infrastructure.Fixes;
using Atom.Toolbox.Infrastructure.Maintenance;
using Atom.Toolbox.Infrastructure.Processes;
using Atom.Toolbox.Infrastructure.Registry;

namespace Atom.Toolbox.Desktop;

/// <summary>
/// Safety checks. They use temp folders, a scratch registry key and fake AppX commands:
/// nothing real is cleaned, removed or blocked.
/// </summary>
internal static class SelfTestSafety
{
    private const string ScratchKey = @"Software\AtomToolBoxSelfTest";

    public static async Task RunAsync(Action<string, bool, string?> check, RegistryStore registry, IProcessRunner processes)
    {
        await CleanerAsync(check, processes);
        await DebloatMarksAsync(check, registry, processes);

        check("block: uses the key Windows reads, and never blocks what Windows or this app needs",
            MonitorService.IfeoRoot == @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options" &&
            registry.KeyExists("HKLM", MonitorService.IfeoRoot) &&
            new[] { "explorer.exe", "userinit.exe", "LogonUI.exe", "consent.exe", "AtomToolbox.exe" }.All(e => !MonitorService.CanBlock(e)) &&
            MonitorService.CanBlock("notepad.exe"),
            MonitorService.IfeoRoot);

        InstallerHold(check);
        await RepairsAsync(check, processes);
        await MenusAndPowerAsync(check, processes);

        check("network repair keeps the Windows default for TCP heuristics",
            SystemFixService.Scripts["network"].Contains("heuristics disabled", StringComparison.Ordinal), null);
    }

    private static async Task RepairsAsync(Action<string, bool, string?> check, IProcessRunner processes)
    {
        var partly = SystemFixService.DisplayResult(1, 2, []);
        check("display repair reports a mode that Windows did not save",
            SystemFixService.DisplayResult(2, 2, []).Ok && !partly.Ok && !SystemFixService.DisplayResult(0, 0, []).Ok &&
            !SystemFixService.DisplayResult(1, 1, ["Display broker: failed"]).Ok, partly.Message);

        // Settings of the user that a repair has no reason to touch.
        string[] foreign = ["SearchboxTaskbarMode", "BingSearchEnabled", "AllowSearchToUseLocation", @"PolicyManager\default", "Start-Process explorer", "'Sense'"];
        var touched = SystemFixService.Scripts.SelectMany(s => foreign.Where(f => s.Value.Contains(f, StringComparison.OrdinalIgnoreCase)).Select(f => $"{s.Key}: {f}")).ToArray();
        // What a normal program can change must not steer a script that has administrator rights.
        string[] steered = ["$env:LOCALAPPDATA", "$env:APPDATA", "$env:USERPROFILE", "$env:TEMP", "://"];
        var trusting = SystemFixService.Scripts.SelectMany(s => steered.Where(t => s.Value.Contains(t, StringComparison.OrdinalIgnoreCase)).Select(t => $"{s.Key}: {t}")).ToArray();
        check("repair scripts neither delete in the user's folders nor open links as administrator", trusting.Length == 0, string.Join(", ", trusting));

        check("repairs leave unrelated settings alone", touched.Length == 0, touched.Length == 0 ? null : string.Join(", ", touched));

        var refusing = new CleanerService(new FixedAnswer(5), new FakeWindows.FakeEnvironment(), new ServiceHost());
        var clearing = new CleanerService(new FixedAnswer(0), new FakeWindows.FakeEnvironment(), new ServiceHost());
        var task = new Atom.Toolbox.Domain.Maintenance.CleanerTask("event_logs", "EVENT LOGS", "");
        check("cleaner says so when no event log was cleared", !(await refusing.RunAsync(task)).Ok && (await clearing.RunAsync(task)).Ok, null);

        const string scan = """{"ok":true,"scope":"all-users","provisionedError":"","installed":[{"name":"Atom.SelfTest","packageFullName":"Atom.SelfTest_1_x64__x","publisher":"x"}],"provisioned":[]}""";
        var debloat = new DebloatService(new FixedAnswer(0, scan, "DONE", ""), new Atom.Toolbox.Infrastructure.Catalog.DebloatCatalog(), new FakeWindows.FakeEnvironment());
        var removal = await debloat.RemoveAsync(["pkg:Atom.SelfTest"]);
        check("debloat does not report a removal it could not check", removal.Results.Count == 1 && !removal.Results[0].Ok, removal.Results.FirstOrDefault()?.ToString() ?? removal.Error);

        // With UAC off Explorer is elevated too, so this proves the call, not the lower rights.
        var ran = false;
        int? exit = null;
        string? problem = null;
        try
        {
            UserRights.Run(elevated: true, () => ran = true);
            using var process = UserRights.Start(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c exit 7", Environment.SystemDirectory);
            if (process is not null)
            {
                await process.WaitForExitAsync();
                exit = process.ExitCode;
            }
        }
        catch (Exception ex)
        {
            problem = ex.Message;
        }
        check("work with the user's own rights runs and reports its result", ran && exit is null or 7 && problem is null, problem ?? $"exit code {exit}");
    }

    /// <summary>Starts nothing: gives the prepared answers one after the other, then empty ones.</summary>
    private sealed class FixedAnswer(int exitCode, params string[] output) : IProcessRunner
    {
        private readonly Queue<string> _output = new(output);

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ProcessResult(exitCode, _output.TryDequeue(out var text) ? text : "", "", false, TimeSpan.Zero));
    }

    private static async Task MenusAndPowerAsync(Action<string, bool, string?> check, IProcessRunner processes)
    {
        // Read-only: each "remove" entry must name a menu extension that Windows has. Print is not one (its text says so).
        var missing = new Atom.Toolbox.Infrastructure.ContextMenu.ContextMenuService(new RegistryStore()).Entries
            .Where(e => e.Kind == Atom.Toolbox.Domain.Maintenance.ContextMenuKind.Block && e.Id != "print" &&
                        !new RegistryStore().KeyExists("HKLM", @"SOFTWARE\Classes\CLSID\" + e.ValueName))
            .Select(e => e.Id).ToArray();
        check("context menu entries name real Windows menu extensions", missing.Length == 0, string.Join(", ", missing));

        var aliases = (await processes.RunAsync(new ProcessRequest("powercfg.exe", ["/aliasesh"]))).StandardOutput.Split('\n')
            .Select(line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Where(p => p.Length == 2)
            .ToLookup(p => p[1], p => p[0], StringComparer.OrdinalIgnoreCase);
        var wrong = Atom.Toolbox.Infrastructure.Power.PowerValues.Aliases.Where(a => aliases[a.Key].Any() && !aliases[a.Key].Contains(a.Value, StringComparer.OrdinalIgnoreCase)).Select(a => a.Key).ToArray();
        var known = Atom.Toolbox.Infrastructure.Power.PowerValues.Aliases.Count(a => aliases[a.Key].Any());
        check("power setting names match this Windows", known > 15 && wrong.Length == 0, $"{known} compared{string.Concat(wrong.Select(w => ", wrong: " + w))}");
    }

    private static async Task CleanerAsync(Action<string, bool, string?> check, IProcessRunner processes)
    {
        var root = Path.Combine(Path.GetTempPath(), "atom-selftest-clean-" + Guid.NewGuid().ToString("N"));
        var clean = Path.Combine(root, "clean");
        var denied = Path.Combine(clean, "a-denied");
        var later = Path.Combine(clean, "z-later");
        var outside = Path.Combine(root, "outside");
        var link = Path.Combine(clean, "m-link");
        var rootLink = Path.Combine(root, "root-link");
        foreach (var folder in new[] { denied, later, outside })
        {
            Directory.CreateDirectory(folder);
        }
        var keep = Path.Combine(outside, "keep.txt");
        await File.WriteAllTextAsync(keep, "keep");
        await File.WriteAllTextAsync(Path.Combine(clean, "a.txt"), "a");
        await File.WriteAllTextAsync(Path.Combine(denied, "hidden.txt"), "x");
        await File.WriteAllTextAsync(Path.Combine(later, "b.txt"), "b");

        var deniedInfo = new DirectoryInfo(denied);
        var rule = new FileSystemAccessRule(
            new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.ListDirectory, AccessControlType.Deny);
        try
        {
            foreach (var path in new[] { link, rootLink })
            {
                await processes.RunAsync(new ProcessRequest("cmd.exe", ["/d", "/c", "mklink", "/J", path, outside], Timeout: TimeSpan.FromSeconds(20)));
            }
            var linked = File.Exists(Path.Combine(link, "keep.txt")) && File.Exists(Path.Combine(rootLink, "keep.txt"));

            var security = deniedInfo.GetAccessControl();
            security.AddAccessRule(rule);
            deniedInfo.SetAccessControl(security);

            CleanerService.DeleteContents(clean, recursive: true);
            CleanerService.DeleteContents(rootLink, recursive: true);

            check("cleaner never deletes through a linked folder", linked && File.Exists(keep),
                $"links created={linked}, outside file kept={File.Exists(keep)}");
            check("cleaner skips an unreadable folder and cleans the rest",
                !File.Exists(Path.Combine(clean, "a.txt")) && !File.Exists(Path.Combine(later, "b.txt")), null);
        }
        finally
        {
            if (deniedInfo.Exists)
            {
                var security = deniedInfo.GetAccessControl();
                security.RemoveAccessRule(rule);
                deniedInfo.SetAccessControl(security);
            }
            foreach (var path in new[] { link, rootLink })
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: false); // Removes the link, not its target.
                }
            }
            Directory.Delete(root, recursive: true);
        }

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        check("cleaner refuses a drive root, the profile and the Windows folder",
            CleanerService.HoldsUserOrSystemFiles(@"C:\") && CleanerService.HoldsUserOrSystemFiles(profile) &&
            CleanerService.HoldsUserOrSystemFiles(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) &&
            !CleanerService.HoldsUserOrSystemFiles(Path.GetTempPath()) &&
            !CleanerService.HoldsUserOrSystemFiles(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp")),
            null);
    }

    /// <summary>
    /// Runs the real removal script with the AppX commands replaced by functions and its registry
    /// path moved to a scratch key. One fake package gives way to the marker, one always refuses.
    /// </summary>
    private static async Task DebloatMarksAsync(Action<string, bool, string?> check, RegistryStore registry, IProcessRunner processes)
    {
        const string real = @"HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Appx\AppxAllUserStore";
        const string scratch = @"HKCU:\" + ScratchKey + @"\Appx";
        const string fakes = """
            function Get-AppxPackage { param([switch]$AllUsers, $Name, $ErrorAction) [PSCustomObject]@{ PackageFullName = "$($Name)_1"; PackageFamilyName = "$($Name)_f" } }
            function Remove-AppxPackage { param($Package, [switch]$AllUsers, $User, $ErrorAction)
              if ($Package -like 'Atom.Fake.Yields*' -and (Test-Path -LiteralPath "$store\EndOfLife\S-1-5-18\$Package")) { return }
              throw 'refused' }
            function Get-AppxProvisionedPackage { }
            function Remove-AppxProvisionedPackage { throw 'must not run' }

            """;
        var script = fakes + DebloatService.BuildRemovalScript(["Atom.Fake.Yields", "Atom.Fake.Refuses"], dryRun: false)
            .Replace(real, scratch, StringComparison.Ordinal);
        if (script.Contains("HKLM:", StringComparison.OrdinalIgnoreCase))
        {
            check("debloat removes its end-of-life markers", false, "the script still names HKLM; not run");
            return;
        }

        const string marks = ScratchKey + @"\Appx\EndOfLife\S-1-5-18\";
        try
        {
            registry.EnsureKey("HKCU", marks + "Atom.Other.App_1");
            var run = await processes.RunAsync(PowerShell.Command(script, TimeSpan.FromSeconds(60)));
            check("debloat removes its end-of-life markers",
                run.StandardOutput.Contains("Atom.Fake.Yields -> removed with the end-of-life marker", StringComparison.Ordinal) &&
                run.StandardOutput.Contains("Atom.Fake.Refuses -> could not be removed", StringComparison.Ordinal) &&
                !registry.KeyExists("HKCU", marks + "Atom.Fake.Yields_1") &&
                !registry.KeyExists("HKCU", marks + "Atom.Fake.Refuses_1") &&
                registry.KeyExists("HKCU", marks + "Atom.Other.App_1"),
                "after success and after failure; another program's marker is kept" + (run.Ok ? "" : " — " + run.Combined));
        }
        finally
        {
            registry.DeleteKeyTree("HKCU", ScratchKey);
        }
    }

    private static void InstallerHold(Action<string, bool, string?> check)
    {
        var file = Path.Combine(Path.GetTempPath(), "atom-selftest-hold-" + Guid.NewGuid().ToString("N") + ".exe");
        var copy = file + ".new";
        File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), file);
        File.WriteAllText(copy, "changed");
        var blocked = 0;
        var runs = false;
        try
        {
            using (AppInstallerService.HoldUnchanged(file))
            {
                foreach (var attack in new Action[]
                         {
                             () => File.WriteAllText(file, "changed"),
                             () => File.Delete(file),
                             () => File.Move(copy, file, overwrite: true)
                         })
                {
                    try
                    {
                        attack();
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        blocked++;
                    }
                }
                using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file, "/?")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
                });
                runs = process is not null;
                process?.WaitForExit(10000);
            }
        }
        finally
        {
            File.Delete(file);
            File.Delete(copy);
        }
        check("a checked installer cannot be changed or replaced before it runs", blocked == 3 && runs,
            $"write, delete and replace blocked={blocked} of 3, still starts={runs}");
    }
}
