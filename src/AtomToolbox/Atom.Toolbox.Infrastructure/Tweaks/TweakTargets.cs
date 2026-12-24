using System.Globalization;
using System.Text.RegularExpressions;
using Atom.Toolbox.Domain.Tweaks;
using Atom.Toolbox.Infrastructure.Power;
using Atom.Toolbox.Infrastructure.Registry;
using Atom.Toolbox.Infrastructure.SystemInfo;

namespace Atom.Toolbox.Infrastructure.Tweaks;

/// <summary>
/// One setting an action touches. <see cref="Pattern"/> is a "kind|part|part" text; "*" stands for
/// "each one this PC has". <see cref="Wanted"/> is the state the action sets (null = removed) and is
/// only meaningful when <see cref="Known"/> is true.
/// </summary>
internal readonly record struct TweakTarget(string Pattern, bool Known = false, string? Wanted = null);

/// <summary>
/// Says which Windows settings a catalog action changes, from the action itself. Undo may only touch
/// what this class derives from the catalog entry, whatever an undo record says.
/// </summary>
internal static class TweakTargets
{
    private const string CurrentScheme = "SCHEME_CURRENT";

    private static readonly Dictionary<string, (string Subgroup, string Setting)> Timeouts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["disk-timeout"] = ("SUB_DISK", "DISKIDLE"),
        ["monitor-timeout"] = ("SUB_VIDEO", "VIDEOIDLE"),
        ["standby-timeout"] = ("SUB_SLEEP", "STANDBYIDLE"),
        ["hibernate-timeout"] = ("SUB_SLEEP", "HIBERNATEIDLE")
    };

    public static IReadOnlyList<TweakTarget> Of(IEnumerable<TweakAction> actions) =>
        actions.SelectMany(Of).DistinctBy(t => t.Pattern, StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>Throws for an action whose effect is unknown, so it can never run without a saved state.</summary>
    public static IReadOnlyList<TweakTarget> Of(TweakAction action)
    {
        var args = action.Arguments ?? [];
        switch (action.Kind)
        {
            case TweakActionKinds.Registry:
                return [new(Registry(action), true, SystemState.Encode(RegistryStore.Parse(action.Type ?? "string", action.Value ?? "")))];
            case TweakActionKinds.RegistryDelete when string.IsNullOrEmpty(action.Name):
                return [new($"regkey|{action.Hive}|{action.Path}")];
            case TweakActionKinds.RegistryDelete:
                return [new(Registry(action), true)];
            case TweakActionKinds.Service:
                return
                [
                    action.Startup?.ToLowerInvariant() switch
                    {
                        "disabled" => new($"svc|{action.Service}", true, "4"),
                        "manual" => new($"svc|{action.Service}", true, "3"),
                        "automatic" or "delayed" => new($"svc|{action.Service}", true, "2"),
                        _ => new TweakTarget($"svc|{action.Service}")
                    }
                ];
            case TweakActionKinds.Accent:
                // The first value is the colour itself; the others are derived from it.
                var rgb = Convert.ToInt32(action.Color, 16);
                var stored = unchecked((int)0xFF000000) | (rgb & 0xFF) << 16 | (rgb & 0xFF00) | rgb >> 16;
                return AccentService.Values.Select((v, i) => new TweakTarget($"reg|HKCU|{v.Path}|{v.Name}", i == 0,
                    i == 0 ? "DWord:" + stored.ToString(CultureInfo.InvariantCulture) : null)).ToArray();
            case TweakActionKinds.PowerScheme:
                return [new("scheme", true, args[0].ToLowerInvariant())];
            case TweakActionKinds.PowerCfg:
                return PowerCfg(args);
            case TweakActionKinds.Process:
                return Program(Path.GetFileNameWithoutExtension(action.Executable ?? "").ToLowerInvariant(), args);
            case TweakActionKinds.RestartExplorer:
                return [];
            default:
                return (action.Touches ?? throw Unknown(action.Kind)).Select(t => new TweakTarget(t)).ToArray();
        }
    }

    /// <summary>True when the state after every action is known, so no check command is needed.</summary>
    public static bool CanVerify(TweakDefinition tweak) =>
        tweak.Apply.Count > 0 &&
        tweak.Apply.All(a => a.Kind == TweakActionKinds.RestartExplorer || a.Control is not null ||
                             (a.Kind != TweakActionKinds.PowerShell && Of(a) is var targets && (targets.Count == 0 || targets.Any(t => t.Known)))) &&
        tweak.Apply.Any(a => a.Kind != TweakActionKinds.PowerShell && Of(a).Any(t => t.Known));

    private static string Registry(TweakAction action) => $"reg|{action.Hive}|{action.Path}|{action.Name}";

    private static IReadOnlyList<TweakTarget> PowerCfg(IReadOnlyList<string> args)
    {
        var verb = args.Count == 0 ? "" : args[0].TrimStart('-', '/').ToLowerInvariant();
        switch (verb)
        {
            case "h" or "hibernate" when args.Count == 2:
                return [new("hib", true, args[1].ToLowerInvariant())];
            case "setactive" when args.Count == 2:
                return args[1].Equals(CurrentScheme, StringComparison.OrdinalIgnoreCase) ? [] : [new("scheme", true, args[1].ToLowerInvariant())];
            case "setacvalueindex" or "setdcvalueindex" when args.Count == 5:
                return [new(Power(args[1], args[2], args[3], verb[3] == 'a'), true, args[4])];
            case "change" or "x" when args.Count == 3:
                var name = args[1].TrimStart('-', '/').ToLowerInvariant();
                if (name.Length > 3 && Timeouts.TryGetValue(name[..^3], out var target))
                {
                    return [new(Power(CurrentScheme, target.Subgroup, target.Setting, name.EndsWith("-ac", StringComparison.Ordinal)), true,
                        (int.Parse(args[2], CultureInfo.InvariantCulture) * 60).ToString(CultureInfo.InvariantCulture))];
                }
                break;
        }
        throw Unknown("powercfg " + string.Join(' ', args));
    }

    private static string Power(string scheme, string subgroup, string setting, bool ac) =>
        $"pwr|{scheme}|{PowerValues.Resolve(subgroup)}|{PowerValues.Resolve(setting)}|{(ac ? "ac" : "dc")}";

    private static IReadOnlyList<TweakTarget> Program(string program, IReadOnlyList<string> args)
    {
        var line = program + " " + string.Join(' ', args);
        var match = Regex.Match(line, @"^netsh int tcp set global (\w+)=(\w+)$");
        if (match.Success)
        {
            return [new("tcp|" + match.Groups[1].Value, true, match.Groups[2].Value)];
        }
        match = Regex.Match(line, @"^netsh advfirewall set allprofiles state (on|off)$");
        if (match.Success)
        {
            return SystemState.FirewallProfiles.Keys.Select(p => new TweakTarget("fw|" + p, true, match.Groups[1].Value)).ToArray();
        }
        match = Regex.Match(line, @"^netsh interface teredo set state (\w+)$");
        if (match.Success)
        {
            return [new("teredo", true, match.Groups[1].Value)];
        }
        match = Regex.Match(line, @"^bcdedit /(set|deletevalue) (\w+)(?: (\w+))?$");
        if (match.Success && SystemState.BootElements.ContainsKey(match.Groups[2].Value))
        {
            return [new("bcd|" + match.Groups[2].Value, true, match.Groups[1].Value == "deletevalue"
                ? null
                : match.Groups[3].Value is "yes" or "true" or "on" ? "yes" : "no")];
        }
        match = Regex.Match(line, @"^dism /English /Online /Set-ReservedStorageState /State:(Enabled|Disabled)$");
        if (match.Success)
        {
            return [new("reserved", true, match.Groups[1].Value.ToLowerInvariant())];
        }
        throw Unknown(line);
    }

    /// <summary>True when a concrete setting belongs to one of the catalog patterns.</summary>
    public static bool Covers(IEnumerable<TweakTarget> targets, string key, string userSid) =>
        targets.Any(t => t.Pattern.StartsWith("regkey|", StringComparison.Ordinal)
            ? key.StartsWith("reg|" + ForUser(t.Pattern["regkey|".Length..], userSid), StringComparison.OrdinalIgnoreCase)
            : t.Pattern == "dns"
                ? key.StartsWith("dns|", StringComparison.Ordinal)
                : Regex.IsMatch(key, "^" + Regex.Escape(ForUser(t.Pattern, userSid))
                        .Replace(@"\*", @"[^\\|]+")
                        .Replace(CurrentScheme, "[0-9a-f-]{36}") + "$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

    /// <summary>HKCU belongs to one Windows account, so its records carry that account's SID.</summary>
    public static string ForUser(string pattern, string userSid) =>
        Regex.Replace(pattern, @"^(reg\||)HKCU\|", m => m.Groups[1].Value + "HKCU:" + userSid + "|", RegexOptions.IgnoreCase);

    /// <summary>Tweaks that touch the same thing must not run at the same moment. Power settings share one lock.</summary>
    public static string LockName(string pattern) =>
        pattern.StartsWith("pwr|", StringComparison.Ordinal) || pattern is "scheme" or "hib" ? "power" : pattern.ToLowerInvariant();

    private static NotSupportedException Unknown(string what) => new($"The app does not know what this action changes: {what}");
}
