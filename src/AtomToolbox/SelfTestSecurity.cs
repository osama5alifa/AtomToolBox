using System.Text;
using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Domain.Maintenance;
using Atom.Toolbox.Infrastructure.Apps;
using Atom.Toolbox.Infrastructure.Catalog;
using Atom.Toolbox.Infrastructure.Maintenance;
using Atom.Toolbox.Infrastructure.Processes;
using Atom.Toolbox.Infrastructure.Registry;
using Atom.Toolbox.Infrastructure.Security;
using Atom.Toolbox.Infrastructure.State;
using Atom.Toolbox.Infrastructure.SystemInfo;

namespace Atom.Toolbox.Desktop;

/// <summary>
/// The app runs as administrator, and any normal program can change the user's variables, folders
/// and HKCU. These checks plant such changes and make sure the app does not act on them. Only temp
/// folders and HKCU\Software\AtomToolBoxSelfTest are written.
/// </summary>
internal static class SelfTestSecurity
{
    private const string Scratch = @"Software\AtomToolBoxSelfTest\Security";

    public static async Task RunAsync(Action<string, bool, string?> check, string root)
    {
        await ProcessesAsync(check, root);
        await LinksAsync(check, root);
        await BackupsAsync(check, root);
        await BlockedAppsAsync(check, root);
        await UninstallAsync(check, root);
        await AppInstallerAsync(check, root);
    }

    private static async Task ProcessesAsync(Action<string, bool, string?> check, string root)
    {
        var planted = Directory.CreateDirectory(Path.Combine(root, "planted")).FullName;
        File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), Path.Combine(planted, "atom-planted.exe"));
        File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), Path.Combine(planted, "netsh.exe"));

        var variables = new Dictionary<string, string>
        {
            ["PATH"] = planted + ";" + Environment.GetEnvironmentVariable("PATH"),
            ["PSModulePath"] = planted,
            ["ComSpec"] = Path.Combine(planted, "netsh.exe"),
            ["windir"] = planted,
            ["COR_ENABLE_PROFILING"] = planted,
            ["CORECLR_PROFILER_PATH"] = planted,
            ["DOTNET_STARTUP_HOOKS"] = planted,
            ["ATOM_PLANTED"] = planted
        };
        var before = variables.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        var folder = Environment.CurrentDirectory;
        ProcessResult seen, missing, modules;
        try
        {
            foreach (var (name, value) in variables)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
            Environment.CurrentDirectory = planted;
            seen = await ProcessRunner.Shared.RunAsync(new ProcessRequest("cmd.exe", ["/d", "/c", "set&cd&where netsh"]));
            missing = await ProcessRunner.Shared.RunAsync(new ProcessRequest("atom-planted.exe", []));
            modules = await ProcessRunner.Shared.RunAsync(PowerShell.Command("$env:PSModulePath; 'é漢'", TimeSpan.FromSeconds(30)));
        }
        finally
        {
            Environment.CurrentDirectory = folder;
            foreach (var (name, value) in before)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
        check("child programs get none of the user's variables",
            seen.Ok && !seen.Combined.Contains(planted, StringComparison.OrdinalIgnoreCase) &&
            modules.Ok && !modules.Combined.Contains(planted, StringComparison.OrdinalIgnoreCase),
            seen.Combined.Split('\n').FirstOrDefault(l => l.Contains(planted, StringComparison.OrdinalIgnoreCase))?.Trim());
        check("only programs in the Windows folders are started by name",
            missing.ExitCode == -1 && CleanStart.Find("..\\cmd.exe") is null && CleanStart.Find("cmd") is not null, missing.Combined);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var held = await ProcessRunner.Shared.RunAsync(new ProcessRequest("cmd.exe", ["/d", "/c", "echo first&start /b ping.exe -n 13 127.0.0.1"]));
        var heldSeconds = watch.Elapsed.TotalSeconds;
        check("a helper that keeps the output open does not hang the app",
            held.Ok && held.StandardOutput.Contains("first") && heldSeconds < 8, $"{heldSeconds:0.0} s");
        watch.Restart();
        var slow = await ProcessRunner.Shared.RunAsync(new ProcessRequest("ping.exe", ["-n", "30", "127.0.0.1"], Timeout: TimeSpan.FromSeconds(1)));
        check("a program that takes too long is stopped", slow.TimedOut && watch.Elapsed.TotalSeconds < 8, $"{watch.Elapsed.TotalSeconds:0.0} s");

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var oem = Encoding.GetEncoding(System.Globalization.CultureInfo.InstalledUICulture.TextInfo.OEMCodePage);
        check("program output is read in every encoding Windows uses",
            modules.StandardOutput.EndsWith("é漢", StringComparison.Ordinal) &&
            ProcessRunner.Decode(Encoding.Unicode.GetBytes("Windows Resource Protection")) == "Windows Resource Protection" &&
            ProcessRunner.Decode(Encoding.UTF8.GetBytes("é漢")) == "é漢" &&
            ProcessRunner.Decode(oem.GetBytes("é1234")) == oem.GetString(oem.GetBytes("é1234")) &&
            ProcessRunner.Decode([]) == "", $"code page {oem.CodePage}");
    }

    private static async Task LinksAsync(Action<string, bool, string?> check, string root)
    {
        var outside = Directory.CreateDirectory(Path.Combine(root, "outside")).FullName;
        var link = Path.Combine(root, "profile", "AtomToolBox");
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        var made = await ProcessRunner.Shared.RunAsync(new ProcessRequest("cmd.exe", ["/d", "/c", "mklink", "/J", link, outside]));
        try
        {
            JsonFile.Write(Path.Combine(link, "settings.json"), "x");
            var logs = Path.Combine(link, "logs");
            Directory.CreateDirectory(logs);
            var refused = Refuses(() => AppLog.Append(Path.Combine(logs, "app.log"), "x", 1000));
            var app = new AppInstallerService(new EnvironmentService(Path.Combine(root, "profile")));
            var source = Path.Combine(root, "source.txt");
            File.WriteAllText(source, "x");
            var copyRefused = Refuses(() => app.CopyInto(source, Path.Combine(link, "Programs", "x", "x.exe")));
            var written = Directory.GetFiles(outside, "*", SearchOption.AllDirectories);
            check("state files, log and portable apps are never written through a link",
                made.Ok && Directory.Exists(link) && refused && copyRefused && written.Length == 0, string.Join(", ", written));
        }
        finally
        {
            Directory.Delete(link, recursive: false);
        }

        var state = Path.Combine(root, "state", "AtomToolBox", "settings.json");
        JsonFile.Write(state, new List<string> { "one" });
        var good = JsonFile.Read<List<string>>(state, []);
        File.WriteAllText(state, "{ damaged");
        var damaged = JsonFile.Read<List<string>>(state, []);
        JsonFile.Write(state, new List<string> { "two" });
        check("a damaged state file is kept as a copy",
            good is ["one"] && damaged.Count == 0 && File.ReadAllText(state + ".damaged") == "{ damaged" &&
            Directory.GetFiles(Path.GetDirectoryName(state)!).Length == 2, null);
    }

    private static bool Refuses(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    private static async Task BackupsAsync(Action<string, bool, string?> check, string root)
    {
        const string header = "Windows Registry Editor Version 5.00\r\n\r\n";
        const string key = @"HKEY_CURRENT_USER\Software\AtomToolBoxSelfTest";
        string[] branches = [key];
        var registry = new RegistryStore();
        var file = Path.Combine(root, "export.reg");
        registry.SetString("HKCU", Scratch, "two lines", "a\r\nb \"c\" \\", expand: false);
        registry.SetString("HKCU", Scratch, "expand", "%PATH%", expand: true);
        registry.SetString("HKCU", Scratch, "", "default", expand: false);
        registry.Write("HKCU", Scratch, "long", new RegistryValue(RegistryValueType.Binary, new byte[200]));
        registry.SetDWord("HKCU", Scratch, "number = \"1\"", 1);
        try
        {
            await ProcessRunner.Shared.RunAsync(new ProcessRequest("reg.exe", ["export", @"HKCU\Software\AtomToolBoxSelfTest", file, "/y"]));
        }
        finally
        {
            registry.DeleteKeyTree("HKCU", Scratch);
        }
        var export = await File.ReadAllTextAsync(file);
        var accepted = RegFile.Problem(export, branches);
        string[] bad =
        [
            export.Replace("[" + key, @"[HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft"),
            header + $"[-{key}\\x]\r\n",
            header + $"[{key}2]\r\n",
            header + $" [HKEY_LOCAL_MACHINE\\SOFTWARE\\x]\r\n",
            header + $"[{key}]\r\n\"a\"=\"b\r\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\x]\r\n\"\r\n",
            header + $"[{key}]\r\n\"a\"=hex:00,\\\r\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\x]\r\n",
            header + $"[{key}]\r[HKEY_LOCAL_MACHINE\\SOFTWARE\\x]\r\n",
            header + $"[{key}]\r\n\"a\"=\"b\" [HKEY_LOCAL_MACHINE\\SOFTWARE\\x]\r\n",
            header + $"[{key}]\r\n\"a\"=\"not finished\r\n",
            header + $"[{key}]\r\n\"a\"=-\r\n",
            header + $"[{key}]\r\n\0\r\n",
            "REGEDIT4\r\n[" + key + "]\r\n",
            ""
        ];
        var wrong = bad.Where(text => RegFile.Problem(text, branches) is null).ToArray();
        check("a registry backup with foreign keys or damaged lines is refused",
            export.Contains("two lines") && accepted is null && wrong.Length == 0,
            $"own export: {accepted ?? "accepted"}; {bad.Length - wrong.Length} of {bad.Length} bad files refused");

        // Real, read-only exports of all six branches of this PC must pass the same check.
        var environment = new EnvironmentService(Path.Combine(root, "backup"));
        var service = new BackupService(ProcessRunner.Shared, environment, registry);
        var made = await service.CreateRegistryBackupAsync();
        var imports = new ImportRecorder();
        var restore = new BackupService(imports, environment, registry);
        var problems = new List<string>();
        foreach (var backup in made.Value ?? [])
        {
            var result = await restore.RestoreAsync(backup);
            if (!result.Ok || imports.Texts.LastOrDefault() != await File.ReadAllTextAsync(backup.FilePath))
            {
                problems.Add($"{backup.Name}: {result.Error}");
            }
        }
        check("every branch of this PC can be backed up and passes the import check",
            made.Value?.Count > 3 && problems.Count == 0, $"{made.Value?.Count} files" + string.Concat(problems.Select(p => "; " + p)));

        var old = Directory.CreateDirectory(Path.Combine(environment.AppDataDirectory, "backups")).FullName;
        await File.WriteAllTextAsync(Path.Combine(old, "HKCU_Control_Panel_old.reg"), header + "[HKEY_CURRENT_USER\\Control Panel\\Desktop]\r\n\"a\"=\"b\"\r\n");
        await File.WriteAllTextAsync(Path.Combine(old, "swapped.reg"), header + "[HKEY_LOCAL_MACHINE\\SOFTWARE\\Microsoft]\r\n\"a\"=\"b\"\r\n");
        var listed = (await restore.ListBackupsAsync()).Where(b => b.Unprotected).ToArray();
        imports.Texts.Clear();
        var oldGood = await restore.RestoreAsync(listed.First(b => b.Name.EndsWith("old.reg")));
        var oldBad = await restore.RestoreAsync(listed.First(b => b.Name == "swapped.reg"));
        check("backups of older versions stay usable, a swapped one is refused",
            listed.Length == 2 && oldGood.Ok && !oldBad.Ok && imports.Texts.Count == 1 && !imports.File!.StartsWith(old), oldBad.Error);
    }

    private sealed class ImportRecorder : IProcessRunner
    {
        public List<string> Texts { get; } = [];
        public string? File { get; private set; }

        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            File = request.Arguments[1];
            Texts.Add(await System.IO.File.ReadAllTextAsync(File, cancellationToken));
            return new ProcessResult(0, "", "", false, TimeSpan.Zero);
        }
    }

    private static async Task BlockedAppsAsync(Action<string, bool, string?> check, string root)
    {
        const string evil = @"C:\Users\Public\evil.exe";
        var windows = new FakeWindows();
        var data = new FakeWindows.FakeEnvironment(Path.Combine(root, "blocked"));
        var key = MonitorService.IfeoRoot + @"\atomtest.exe";
        var service = new MonitorService(windows.Registry, data);
        windows.Registry.SetString("HKLM", key, "Debugger", "real debugger", expand: false);
        var blocked = await service.BlockAsync("atomtest.exe");
        var unblocked = await service.UnblockAsync("atomtest.exe");
        var restored = windows.Registry.TryRead("HKLM", key, "Debugger", out var value) ? value.AsText() : null;

        // The same block, but recorded in the old file, which any program can edit.
        await service.BlockAsync("atomtest.exe");
        File.Delete(Path.Combine(data.ProtectedDirectory, "blocked.json"));
        File.WriteAllText(Path.Combine(data.AppDataDirectory, "blocked.json"),
            System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["atomtest.exe"] = new { previousDebugger = evil, blockedAt = "2026-01-01T00:00:00+00:00" }
            }));
        var shown = await service.ListBlockedAsync();
        var oldUnblocked = await service.UnblockAsync("atomtest.exe");
        var left = windows.Registry.TryRead("HKLM", key, "Debugger", out var after) ? after.AsText() : null;
        check("unblock puts the earlier value back, but never one from the old, open file",
            blocked.Ok && unblocked.Ok && restored == "real debugger" && shown.Count == 1 && oldUnblocked.Ok && left is null &&
            (await service.ListBlockedAsync()).Count == 0,
            $"after unblock: {restored ?? "none"}; from the old file: {left ?? "none"} {blocked.Error}{oldUnblocked.Error}");
    }

    private static async Task UninstallAsync(Action<string, bool, string?> check, string root)
    {
        var system = Environment.SystemDirectory;
        var folder = Directory.CreateDirectory(Path.Combine(root, "My App")).FullName;
        var uninstaller = Path.Combine(folder, "un install.exe");
        File.Copy(Path.Combine(system, "whoami.exe"), uninstaller);
        const string product = "{12345678-ABCD-abcd-0123-123456789ABC}";
        (string Command, string? File, string Arguments)[] cases =
        [
            ($"\"{uninstaller}\" /S \"a b\"", uninstaller, "/S \"a b\""),
            ($"{uninstaller} /S", uninstaller, "/S"),
            (uninstaller, uninstaller, ""),
            ($"MsiExec.exe /I{product}", Path.Combine(system, "msiexec.exe"), $"/x {product} /norestart"),
            ($"\"{system}\\msiexec.exe\" /X {product} /qb", Path.Combine(system, "msiexec.exe"), $"/x {product} /norestart"),
            ("rundll32.exe dfshim.dll,ShArpMaintain x", Path.Combine(system, "rundll32.exe"), "dfshim.dll,ShArpMaintain x"),
            ("atom-planted.exe /S", null, ""),
            ($"\"{folder}\\missing.exe\" /S", null, ""),
            ("& calc.exe", null, ""),
            ("\"", null, "")
        ];
        var wrong = cases.Where(c => InstalledAppService.Parse(c.Command) is var parsed &&
                                     (c.File is null ? parsed is not null : parsed is not { } p || p.File != c.File || p.Arguments != c.Arguments))
            .Select(c => c.Command).ToArray();
        check("uninstall commands are split safely, without cmd", wrong.Length == 0, wrong.Length == 0 ? $"{cases.Length} commands" : string.Join(" ; ", wrong));

        var registry = new RegistryStore();
        var service = new InstalledAppService(ProcessRunner.Shared, new EnvironmentService(Path.Combine(root, "uninstall")));
        InstalledApp App(string arguments, bool perUser) => new("Self-test", "", "", 0,
            $"\"{Path.Combine(system, "cmd.exe")}\" /d /c {arguments}", false, null, null, perUser, @"HKEY_CURRENT_USER\" + Scratch + "|64");
        InstalledAppService.ListedWaitSeconds = 1;
        try
        {
            registry.SetString("HKCU", Scratch, "DisplayName", "Self-test", expand: false);
            var failed = await service.UninstallAsync(App("exit 5", perUser: false));
            var stays = await service.UninstallAsync(App("exit 0", perUser: true));
            var removed = await service.UninstallAsync(App($"reg.exe delete \"HKCU\\{Scratch}\" /f", perUser: true));
            check("uninstall reports what really happened",
                !failed.Ok && failed.Error!.Contains('5') && !stays.Ok && stays.Error!.Contains("still lists") && removed.Ok,
                $"{failed.Error} | {stays.Error} | {removed.Error ?? "removed"}");
        }
        finally
        {
            InstalledAppService.ListedWaitSeconds = 20;
            registry.DeleteKeyTree("HKCU", Scratch);
        }
    }

    private static async Task AppInstallerAsync(Action<string, bool, string?> check, string root)
    {
        static bool Is(string type, params byte[] bytes) => AppInstallerService.HasExpectedType(new MemoryStream(bytes), type);
        var html = Encoding.ASCII.GetBytes("<!DOCTYPE html><html>");
        check("a web page is never taken for an installer",
            Is("exe_inno", (byte)'M', (byte)'Z', 0, 0) && Is("msi", 0xD0, 0xCF, 0x11, 0xE0) && Is("zip_extract", 0x50, 0x4B, 3, 4) &&
            !Is("exe_inno", html) && !Is("msi", html) && !Is("zip_extract", html) && !Is("portable", html) && !Is("msi", (byte)'M', (byte)'Z', 0, 0) && !Is("exe_inno"), null);

        static string? Signer(string? name, SignatureStatus status, params string[] expected) =>
            AppInstallerService.SignerProblem(new SignatureCheck(status, name, "detail"), expected);
        check("a different or unknown publisher is asked about",
            Signer("Google LLC", SignatureStatus.Valid, "Google LLC") is null &&
            Signer("MUSECY SM LTD", SignatureStatus.Valid, "Other", "Musecy SM Ltd.") is null &&
            Signer("Evil Ltd", SignatureStatus.Valid, "Google LLC") is not null &&
            Signer("Google LLC", SignatureStatus.Valid) is not null &&
            Signer("Google LLC", SignatureStatus.Invalid, "Google LLC") is not null &&
            Signer(null, SignatureStatus.Unsigned, "Google LLC") is not null, null);

        var apps = CatalogResources.Apps;
        var problems = apps.Where(a => a.InstallType != "bundled" && !a.Url.StartsWith("https://") || a.FileName != Path.GetFileName(a.FileName) ||
                                       a.InstallType is not ("exe_inno" or "msi" or "portable" or "zip_extract" or "bundled") ||
                                       (a.InstallType == "msi") != a.FileName.EndsWith(".msi")).Select(a => a.Id).ToArray();
        check("app list uses https and fitting file names", apps.Count == 52 && problems.Length == 0,
            $"{apps.Count} apps, {apps.Count(a => a.Publishers.Count > 0)} with a known publisher" + string.Concat(problems.Select(p => "; " + p)));

        var setup = CatalogResources.ReadSetup(apps.Single(a => a.InstallType == "bundled").FileName);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(setup));
        check("the bundled Atom StartMenu setup is the released file",
            hash == "EA7E0511AB9BF7F37D09E9174BDC8619FAE22315533EDA3EF9C8DAEDAFF5436D", $"{setup.Length} bytes, {hash}");

        // A harmless stand-in: where.exe without arguments ends with code 2.
        var environment = new EnvironmentService(Path.Combine(root, "profile"));
        var folder = environment.IsElevated ? AdminFolder.CreateNew(root) : Directory.CreateDirectory(Path.Combine(root, "bundled")).FullName;
        var file = Path.Combine(folder, "setup.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), file);
        using var hold = AppInstallerService.HoldUnchanged(file);
        var run = await new AppInstallerService(environment).RunInteractiveInstallerAsync(file, withUserRights: true, default);
        check("a bundled setup runs from the protected folder and its result is read", run.Error == "The installer exited with code 2.", run.Error);
    }
}
