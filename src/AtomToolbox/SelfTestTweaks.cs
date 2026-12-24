using System.Text;
using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Domain.Tweaks;
using Atom.Toolbox.Infrastructure.Processes;
using Atom.Toolbox.Infrastructure.Registry;
using Atom.Toolbox.Infrastructure.Tweaks;

namespace Atom.Toolbox.Desktop;

/// <summary>
/// Catalog-wide tweak checks that never change the real system:
/// 1. Every registry tweak runs through the real executor with its keys moved under
///    <c>HKCU\Software\AtomToolBoxSelfTest</c>: revert, verify OFF, apply, verify ON, revert,
///    verify OFF. The sandbox key is deleted afterwards.
/// 2. Every other tweak is checked statically: its PowerShell parses, its services and
///    programs exist on this PC, and it has a revert.
/// </summary>
internal static class SelfTestTweaks
{
    private const string SandboxRoot = @"Software\AtomToolBoxSelfTest";

    public static async Task RunAsync(
        Action<string, bool, string?> check,
        List<string> report,
        ITweakCatalog catalog,
        TweakExecutor executor,
        RegistryStore registry,
        IProcessRunner processes)
    {
        var tweaks = catalog.Pages.SelectMany(p => p.Tweaks).ToArray();
        await RegistrySandboxAsync(check, report, tweaks, executor, registry);
        await StaticChecksAsync(check, report, tweaks, processes, registry);
    }

    private static async Task RegistrySandboxAsync(
        Action<string, bool, string?> check,
        List<string> report,
        IReadOnlyList<TweakDefinition> tweaks,
        TweakExecutor executor,
        RegistryStore registry)
    {
        // Only tweaks whose apply AND revert are registry-only: anything else would touch the real system.
        static bool RegistryOnly(TweakAction a) => a.Kind is TweakActionKinds.Registry or TweakActionKinds.RegistryDelete;
        var registryTweaks = tweaks
            .Where(t => t.SupportsNativeVerification && t.Revert.All(RegistryOnly))
            .ToArray();
        var mixed = tweaks.Count(t => t.SupportsNativeVerification) - registryTweaks.Length;
        if (mixed > 0)
        {
            report.Add($"       [INFO] {mixed} registry tweak(s) have non-registry revert actions and are checked statically only.");
        }
        var failures = new List<string>();
        try
        {
            foreach (var tweak in registryTweaks)
            {
                registry.DeleteKeyTree("HKCU", SandboxRoot);
                var sandboxed = Sandbox(tweak);
                var problem = await CycleAsync(sandboxed, executor);
                if (problem is not null)
                {
                    failures.Add($"{tweak.Id}: {problem}");
                }
            }
        }
        finally
        {
            registry.DeleteKeyTree("HKCU", SandboxRoot);
        }

        foreach (var failure in failures)
        {
            report.Add("       " + failure);
        }
        check("tweaks: every registry tweak applies, verifies ON, reverts, verifies OFF (sandboxed)",
            failures.Count == 0,
            $"{registryTweaks.Length - failures.Count} of {registryTweaks.Length} pass");
    }

    private static async Task<string?> CycleAsync(TweakDefinition tweak, TweakExecutor executor)
    {
        // A tweak without a general undo starts with nothing set; its undo needs the saved state.
        var start = tweak.Revert.Count == 0 ? Atom.Toolbox.Domain.Common.OperationResult.Success : await executor.ApplyAsync(tweak, false);
        if (!start.Ok)
        {
            return "revert failed: " + start.Error;
        }
        if ((await executor.VerifyAsync(tweak)).Enabled)
        {
            return "reads ON right after revert (revert does not undo apply)";
        }

        var apply = await executor.ApplyAsync(tweak, true);
        if (!apply.Ok)
        {
            return "apply failed: " + apply.Error;
        }
        var on = await executor.VerifyAsync(tweak);
        if (!on.Enabled)
        {
            return "reads OFF after apply" + (on.Error is null ? "" : " — " + on.Error);
        }

        var revert = await executor.ApplyAsync(tweak, false);
        if (!revert.Ok)
        {
            return "second revert failed: " + revert.Error;
        }
        return (await executor.VerifyAsync(tweak)).Enabled ? "still reads ON after revert" : null;
    }

    /// <summary>A copy of the tweak whose registry actions all land under the sandbox key.</summary>
    private static TweakDefinition Sandbox(TweakDefinition tweak) => new()
    {
        Id = tweak.Id,
        Name = tweak.Name,
        Description = tweak.Description,
        DefaultState = tweak.DefaultState,
        RequiresAdmin = false,
        Check = tweak.Check,
        Apply = tweak.Apply.Select(SandboxAction).ToArray(),
        Revert = tweak.Revert.Select(SandboxAction).ToArray()
    };

    private static TweakAction SandboxAction(TweakAction action) =>
        action.Kind is TweakActionKinds.Registry or TweakActionKinds.RegistryDelete
            ? new TweakAction
            {
                Kind = action.Kind,
                Hive = "HKCU",
                Path = $@"{SandboxRoot}\{action.Hive}\{action.Path}",
                Name = action.Name,
                Type = action.Type,
                Value = action.Value
            }
            : action;

    private static async Task StaticChecksAsync(
        Action<string, bool, string?> check,
        List<string> report,
        IReadOnlyList<TweakDefinition> tweaks,
        IProcessRunner processes,
        RegistryStore registry)
    {
        var commandTweaks = tweaks.Where(t => !t.SupportsNativeVerification).ToArray();
        var problems = new List<string>();
        var info = new List<string>();

        // Scripts to parse: PowerShell actions and the PowerShell bodies of check commands.
        var root = Path.Combine(Path.GetTempPath(), "atom-selftest-tweaks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var index = 0;
            foreach (var tweak in tweaks)
            {
                foreach (var action in tweak.Apply.Concat(tweak.Revert).Where(a => a.Kind == TweakActionKinds.PowerShell))
                {
                    await File.WriteAllTextAsync(Path.Combine(root, $"{tweak.Id}__action{index++}.ps1"), action.Script ?? "", new UTF8Encoding(true));
                }
                var body = CheckBody(tweak.Check);
                if (body is not null)
                {
                    await File.WriteAllTextAsync(Path.Combine(root, $"{tweak.Id}__check.ps1"), body, new UTF8Encoding(true));
                }
            }

            var parser = Path.Combine(root, "_parse.ps1");
            await File.WriteAllTextAsync(parser, """
                $bad = @()
                $count = 0
                foreach ($f in Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.ps1' | Where-Object Name -ne '_parse.ps1') {
                    $count++
                    $errors = $null
                    [void][System.Management.Automation.Language.Parser]::ParseFile($f.FullName, [ref]$null, [ref]$errors)
                    if ($errors) { $bad += $f.BaseName + ': ' + $errors[0].Message }
                }
                "COUNT $count"
                $bad | ForEach-Object { "BAD $_" }
                """, new UTF8Encoding(true));
            var parsed = await processes.RunAsync(PowerShell.File(parser, [], TimeSpan.FromSeconds(120)));
            var bad = parsed.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Where(l => l.StartsWith("BAD ", StringComparison.Ordinal)).Select(l => l[4..].Trim()).ToArray();
            var count = parsed.StandardOutput.Split('\n').FirstOrDefault(l => l.StartsWith("COUNT ", StringComparison.Ordinal))?.Trim();
            foreach (var line in bad)
            {
                report.Add("       " + line);
            }
            check("tweaks: every PowerShell action and check parses", parsed.Ok && bad.Length == 0 && count is not null,
                $"{count?[6..] ?? "?"} scripts" + (bad.Length > 0 ? $", {bad.Length} with syntax errors" : ""));
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (Exception)
            {
                // Temp cleanup is best effort.
            }
        }

        foreach (var tweak in commandTweaks)
        {
            if (tweak.Revert.Count == 0)
            {
                info.Add($"{tweak.Id}: one-way change (no revert; switching it off reports that)");
            }
            foreach (var action in tweak.Apply.Concat(tweak.Revert))
            {
                switch (action.Kind)
                {
                    case TweakActionKinds.Service when !registry.KeyExists("HKLM", @"SYSTEM\CurrentControlSet\Services\" + action.Service):
                        info.Add($"{tweak.Id}: service {action.Service} is not installed on this PC");
                        break;
                    case TweakActionKinds.Process when !ProgramExists(action.Executable):
                        problems.Add($"{tweak.Id}: program {action.Executable} not found");
                        break;
                    case TweakActionKinds.Registry when action.Type is "none":
                        problems.Add($"{tweak.Id}: registry value with type 'none' writes nothing");
                        break;
                }
            }
            if (string.IsNullOrWhiteSpace(tweak.Check) && !TweakTargets.CanVerify(tweak))
            {
                problems.Add($"{tweak.Id}: no check command");
            }
        }

        foreach (var line in problems)
        {
            report.Add("       " + line);
        }
        foreach (var line in info.Distinct())
        {
            report.Add("       [INFO] " + line);
        }
        check("tweaks: command tweaks have a revert, a check and existing programs", problems.Count == 0,
            $"{commandTweaks.Length} command tweaks" + (problems.Count > 0 ? $", {problems.Count} problem(s)" : "") +
            (info.Count > 0 ? $"; {info.Distinct().Count()} note(s): one-way removals and services this PC does not have (skipped at run time)" : ""));
    }

    private static string? CheckBody(string? check)
    {
        if (string.IsNullOrWhiteSpace(check))
        {
            return null;
        }
        var match = System.Text.RegularExpressions.Regex.Match(check.Trim(),
            @"^powershell(?:\.exe)?\s+.*?-Command\s+(?<body>.+)$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);
        if (!match.Success)
        {
            return null;
        }
        var body = match.Groups["body"].Value.Trim();
        return body.StartsWith('"') && body.EndsWith('"') && body.Length > 1 ? body[1..^1] : body;
    }

    private static bool ProgramExists(string? executable)
    {
        if (string.IsNullOrWhiteSpace(executable))
        {
            return false;
        }
        var expanded = Environment.ExpandEnvironmentVariables(executable);
        if (Path.IsPathRooted(expanded))
        {
            return File.Exists(expanded);
        }
        var candidates = new[] { expanded, expanded + ".exe" };
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Prepend(Environment.SystemDirectory);
        return dirs.Any(d => candidates.Any(c =>
        {
            try
            {
                return File.Exists(Path.Combine(d.Trim(), c));
            }
            catch (ArgumentException)
            {
                return false;
            }
        }));
    }
}
