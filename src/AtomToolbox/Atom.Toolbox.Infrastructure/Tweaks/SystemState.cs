using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Infrastructure.Power;
using Atom.Toolbox.Infrastructure.Processes;
using Atom.Toolbox.Infrastructure.Registry;

namespace Atom.Toolbox.Infrastructure.Tweaks;

/// <summary>
/// Reads one Windows setting as text and puts such a text back. null means "does not exist".
/// Nothing here reads translated program output.
/// </summary>
internal sealed class SystemState(
    RegistryStore registry, ServiceHost services, IProcessRunner processes, PowerValues power, string userSid)
{
    private const string PowerKey = @"SYSTEM\CurrentControlSet\Control\Power";
    private const string FirewallKey = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\";
    private const string DisplayClass = "{4d36e968-e325-11ce-bfc1-08002be10318}";
    private const string NetworkClass = "{4d36e972-e325-11ce-bfc1-08002be10318}";

    /// <summary>netsh word → registry key.</summary>
    internal static readonly IReadOnlyDictionary<string, string> FirewallProfiles = new Dictionary<string, string>
    {
        ["domain"] = "DomainProfile",
        ["private"] = "StandardProfile",
        ["public"] = "PublicProfile"
    };

    /// <summary>Boot options → element ids. Read back from a temporary boot store on Windows 10 19045.</summary>
    internal static readonly IReadOnlyDictionary<string, string> BootElements = new Dictionary<string, string>
    {
        ["useplatformclock"] = "260000a2",
        ["useplatformtick"] = "260000a4",
        ["disabledynamictick"] = "260000a5"
    };

    private string? _bootEntry;

    /// <summary>The concrete settings behind a catalog pattern on this PC.</summary>
    public IReadOnlyList<string> Expand(string pattern)
    {
        var parts = pattern.Split('|');
        switch (parts[0])
        {
            case "svc":
                return registry.KeyExists("HKLM", ServiceKey(parts[1])) ? [pattern] : [];
            case "pwr":
                return [pattern.Replace("SCHEME_CURRENT", ActiveScheme(), StringComparison.OrdinalIgnoreCase)];
            case "dns":
                return registry.SubKeys("HKLM", DnsKey("Tcpip", "")).Where(n => n.StartsWith('{')).Select(n => "dns|" + n).ToArray();
            case "reg" when parts[2].Contains('*'):
                return Paths(parts[1], parts[2]).Select(p => $"reg|{parts[1]}|{p}|{parts[3]}").ToArray();
            default:
                return [TweakTargets.ForUser(pattern, userSid)];
        }
    }

    /// <summary>Existing keys for a path with "*" parts. Device keys count only for display and network devices.</summary>
    internal IEnumerable<string> Paths(string hive, string path)
    {
        var star = path.IndexOf('*');
        if (star < 0)
        {
            return registry.KeyExists(hive, path) && IsWantedDevice(hive, path) ? [path] : [];
        }
        var parent = path[..star].TrimEnd('\\');
        return registry.SubKeys(hive, parent).SelectMany(name => Paths(hive, parent + "\\" + name + path[(star + 1)..]));
    }

    private bool IsWantedDevice(string hive, string path)
    {
        var device = Regex.Match(path, @"^SYSTEM\\CurrentControlSet\\Enum\\[^\\]+\\[^\\]+\\[^\\]+", RegexOptions.IgnoreCase);
        return !device.Success ||
               (registry.TryRead(hive, device.Value, "ClassGUID", out var type) &&
                (type.AsText().Equals(DisplayClass, StringComparison.OrdinalIgnoreCase) ||
                 type.AsText().Equals(NetworkClass, StringComparison.OrdinalIgnoreCase)));
    }

    public async Task<string?> ReadAsync(string key, CancellationToken cancellationToken)
    {
        var parts = key.Split('|');
        switch (parts[0])
        {
            case "reg":
                return registry.TryRead(Hive(parts[1]), parts[2], parts[3], out var value) ? Encode(value) : null;
            case "svc":
                var start = Number("HKLM", ServiceKey(parts[1]), "Start")
                            ?? throw new InvalidOperationException($"The start type of service {parts[1]} could not be read.");
                return $"{start},{(Number("HKLM", ServiceKey(parts[1]), "DelayedAutostart") == 1 ? 1 : 0)},{(IsRunning(parts[1]) ? 1 : 0)}";
            case "pwr":
                return power.Read(parts[1], parts[2], parts[3], parts[4] == "ac")?.ToString(CultureInfo.InvariantCulture)
                       ?? throw new InvalidOperationException("This PC does not have this power setting.");
            case "scheme":
                return ActiveScheme();
            case "hib":
                return (Number("HKLM", PowerKey, "HibernateEnabled") ?? Number("HKLM", PowerKey, "HibernateEnabledDefault") ?? 1) == 0 ? "off" : "on";
            case "fw":
                return Number("HKLM", FirewallKey + FirewallProfiles[parts[1]], "EnableFirewall") == 0 ? "off" : "on";
            case "bcd":
                var element = $@"BCD00000000\Objects\{await BootEntryAsync(cancellationToken).ConfigureAwait(false)}\Elements\{BootElements[parts[1]]}";
                return registry.TryRead("HKLM", element, "Element", out var data)
                    ? data.Data is byte[] { Length: > 0 } bytes && bytes[0] != 0 ? "yes" : "no"
                    : null;
            case "tcp":
                return Find(await RunAsync("netsh.exe", ["int", "tcp", "dump"], cancellationToken).ConfigureAwait(false), $@"\b{parts[1]}=(\w+)")
                       ?? throw new InvalidOperationException($"Windows did not report the network setting '{parts[1]}'.");
            case "teredo":
                return Find(await RunAsync("netsh.exe", ["interface", "teredo", "dump"], cancellationToken).ConfigureAwait(false), @"\btype=(\w+)") ?? "default";
            case "reserved":
                var reserved = await processes.RunAsync(new ProcessRequest("dism.exe", ["/English", "/Online", "/Get-ReservedStorageState"],
                    Timeout: TimeSpan.FromSeconds(90)), cancellationToken).ConfigureAwait(false);
                return (reserved.Ok ? Find(reserved.StandardOutput, @"\b(enabled|disabled)\b")?.ToLowerInvariant() : null)
                       ?? throw new InvalidOperationException(ReservedStorageUnknown);
            case "dns":
                return DnsText("Tcpip", parts[1]) + "|" + DnsText("Tcpip6", parts[1]);
            default:
                throw new NotSupportedException("Unknown setting: " + key);
        }
    }

    /// <summary>The service or power plan behind a saved state was removed since, so nothing is left to give back.</summary>
    public bool IsGone(string key, string? before)
    {
        var parts = key.Split('|');
        return parts[0] switch
        {
            "svc" => !registry.KeyExists("HKLM", ServiceKey(parts[1])),
            "pwr" => !power.Exists(parts[1]),
            "scheme" => before is not null && !power.Exists(before),
            _ => false
        };
    }

    internal const string ReservedStorageUnknown = "Windows did not report the reserved storage state.";

    /// <summary>Puts a saved state back. Returns a note when the setting is back but something else needs a mention.</summary>
    public async Task<string?> RestoreAsync(string key, string? state, CancellationToken cancellationToken)
    {
        var parts = key.Split('|');
        switch (parts[0])
        {
            case "reg" when state is null:
                registry.DeleteValue(Hive(parts[1]), parts[2], parts[3]);
                return null;
            case "reg":
                registry.Write(Hive(parts[1]), parts[2], parts[3], Decode(state));
                return null;
            case "svc":
                return RestoreService(parts[1], state!.Split(','));
            case "pwr":
                await RunAsync("powercfg.exe", [parts[4] == "ac" ? "/setacvalueindex" : "/setdcvalueindex", parts[1], parts[2], parts[3], state!], cancellationToken).ConfigureAwait(false);
                if (parts[1].Equals(ActiveScheme(), StringComparison.OrdinalIgnoreCase))
                {
                    await RunAsync("powercfg.exe", ["/setactive", parts[1]], cancellationToken).ConfigureAwait(false);
                }
                return null;
            case "scheme":
                await RunAsync("powercfg.exe", ["/setactive", state!], cancellationToken).ConfigureAwait(false);
                return null;
            case "hib":
                await RunAsync("powercfg.exe", ["/h", state!], cancellationToken).ConfigureAwait(false);
                return null;
            case "fw":
                await RunAsync("netsh.exe", ["advfirewall", "set", parts[1] + "profile", "state", state!], cancellationToken).ConfigureAwait(false);
                return null;
            case "bcd" when state is null:
                await RunAsync("bcdedit.exe", ["/deletevalue", parts[1]], cancellationToken).ConfigureAwait(false);
                return null;
            case "bcd":
                await RunAsync("bcdedit.exe", ["/set", parts[1], state], cancellationToken).ConfigureAwait(false);
                return null;
            case "tcp":
                await RunAsync("netsh.exe", ["int", "tcp", "set", "global", parts[1] + "=" + state], cancellationToken).ConfigureAwait(false);
                return null;
            case "teredo":
                await RunAsync("netsh.exe", ["interface", "teredo", "set", "state", state!], cancellationToken).ConfigureAwait(false);
                return null;
            case "reserved":
                await RunAsync("dism.exe", ["/English", "/Online", "/Set-ReservedStorageState", "/State:" + (state == "enabled" ? "Enabled" : "Disabled")], cancellationToken).ConfigureAwait(false);
                return null;
            case "dns":
                await RestoreDnsAsync(parts[1], state!.Split('|'), cancellationToken).ConfigureAwait(false);
                return null;
            default:
                throw new NotSupportedException("Unknown setting: " + key);
        }
    }

    /// <summary>
    /// Same setting? Whether a service happens to run right now is left out: Windows starts and
    /// stops many of them by itself.
    /// </summary>
    public static bool Same(string key, string? a, string? b)
    {
        if (key.StartsWith("svc|", StringComparison.Ordinal) && a is not null && b is not null)
        {
            return a[..a.LastIndexOf(',')] == b[..b.LastIndexOf(',')];
        }
        return string.Equals(a, b, StringComparison.Ordinal);
    }

    /// <summary>Parent keys of a registry value that do not exist yet, outermost first.</summary>
    public IEnumerable<string> MissingKeys(string key)
    {
        var parts = key.Split('|');
        if (parts[0] != "reg")
        {
            yield break;
        }
        for (var at = parts[2].IndexOf('\\'); ; at = parts[2].IndexOf('\\', at + 1))
        {
            var path = at < 0 ? parts[2] : parts[2][..at];
            if (!registry.KeyExists(Hive(parts[1]), path))
            {
                yield return parts[1] + "|" + path;
            }
            if (at < 0)
            {
                yield break;
            }
        }
    }

    /// <summary>Removes the now empty parent keys of a value, but only those a tweak created.</summary>
    public IReadOnlyList<string> RemoveCreatedKeys(string key, IReadOnlySet<string> created)
    {
        var parts = key.Split('|');
        var removed = new List<string>();
        if (parts[0] != "reg")
        {
            return removed;
        }
        for (var path = parts[2]; path.Length > 0; path = path.Contains('\\') ? path[..path.LastIndexOf('\\')] : "")
        {
            var name = parts[1] + "|" + path;
            if (!created.Contains(name) || !registry.DeleteEmptyKey(Hive(parts[1]), path))
            {
                break;
            }
            removed.Add(name);
        }
        return removed;
    }

    private string? RestoreService(string name, string[] state)
    {
        var mode = (state[0], state[1]) switch
        {
            ("4", _) => "disabled",
            ("3", _) => "manual",
            ("2", "1") => "delayed",
            ("2", _) => "automatic-now",
            _ => throw new InvalidOperationException($"Service {name} had a start type this app does not set.")
        };
        var start = state[2] == "1" && !IsRunning(name);
        if (start && mode == "disabled")
        {
            services.SetStartup(name, "manual"); // A disabled service cannot be started.
        }
        else
        {
            services.SetStartup(name, mode);
        }
        if (!start)
        {
            return null;
        }
        try
        {
            services.Start(name);
            return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or TimeoutException or InvalidOperationException)
        {
            return $"{name} has its old start type again but did not start now: {ex.Message}";
        }
        finally
        {
            if (mode == "disabled")
            {
                services.SetStartup(name, mode);
            }
        }
    }

    private async Task RestoreDnsAsync(string adapter, string[] state, CancellationToken cancellationToken)
    {
        var set = string.Concat(state
            .Select(list => list.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(a => IPAddress.TryParse(a, out _)).ToArray())
            .Where(list => list.Length > 0)
            .Select(list => $" Set-DnsClientServerAddress -InterfaceIndex $a.ifIndex -ServerAddresses @({string.Join(',', list.Select(a => $"'{a}'"))}) -ErrorAction Stop;"));
        var result = await processes.RunAsync(PowerShell.Command(
            $"$a = Get-NetAdapter -IncludeHidden -ErrorAction SilentlyContinue | Where-Object {{ $_.InterfaceGuid -eq '{Guid.Parse(adapter):B}' }}; " +
            "if (-not $a) { exit 3 }; " +
            "try { Set-DnsClientServerAddress -InterfaceIndex $a.ifIndex -ResetServerAddresses -ErrorAction Stop;" + set +
            " } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }",
            TimeSpan.FromSeconds(60)), cancellationToken).ConfigureAwait(false);
        if (result.ExitCode == 3)
        {
            // The adapter is unplugged. Windows reads these values when it comes back.
            registry.SetString("HKLM", DnsKey("Tcpip", adapter), "NameServer", state[0], expand: false);
            if (registry.KeyExists("HKLM", DnsKey("Tcpip6", adapter)))
            {
                registry.SetString("HKLM", DnsKey("Tcpip6", adapter), "NameServer", state[1], expand: false);
            }
        }
        else if (!result.Ok)
        {
            throw new InvalidOperationException("The DNS servers could not be set: " + result.Combined);
        }
    }

    internal static string? Encode(RegistryValue? value) => value is null
        ? null
        : value.Type + ":" + (value.Data is string[] lines ? JsonSerializer.Serialize(lines) : value.AsText());

    internal static RegistryValue Decode(string state)
    {
        var type = Enum.Parse<RegistryValueType>(state[..state.IndexOf(':')]);
        var text = state[(state.IndexOf(':') + 1)..];
        return new RegistryValue(type, type switch
        {
            RegistryValueType.DWord => int.Parse(text, CultureInfo.InvariantCulture),
            RegistryValueType.QWord => long.Parse(text, CultureInfo.InvariantCulture),
            RegistryValueType.MultiString => JsonSerializer.Deserialize<string[]>(text)!,
            RegistryValueType.Binary or RegistryValueType.None => Convert.FromHexString(text),
            _ => text
        });
    }

    private async Task<string> BootEntryAsync(CancellationToken cancellationToken) =>
        _bootEntry ??= Regex.Match(await RunAsync("bcdedit.exe", ["/enum", "{current}", "/v"], cancellationToken).ConfigureAwait(false),
            @"\{[0-9a-fA-F-]{36}\}") is { Success: true } match
            ? match.Value
            : throw new InvalidOperationException("The current Windows boot entry could not be read.");

    private async Task<string> RunAsync(string program, string[] arguments, CancellationToken cancellationToken)
    {
        var result = await processes.RunAsync(new ProcessRequest(program, arguments, Timeout: TimeSpan.FromSeconds(90)), cancellationToken).ConfigureAwait(false);
        return result.Ok
            ? result.StandardOutput
            : throw new InvalidOperationException($"{program} failed: " +
                (result.TimedOut ? "it did not answer in time" : result.Combined.Length > 0 ? result.Combined : "code " + result.ExitCode));
    }

    private string ActiveScheme() =>
        power.ActiveScheme()?.ToLowerInvariant() ?? throw new InvalidOperationException("The active power plan could not be read.");

    private bool IsRunning(string service) => services.GetState(service) is not (1 or 3);

    private long? Number(string hive, string path, string name) =>
        registry.TryRead(hive, path, name, out var value) && value.Data is int or long
            ? Convert.ToInt64(value.Data, CultureInfo.InvariantCulture)
            : null;

    private string DnsText(string stack, string adapter) =>
        registry.TryRead("HKLM", DnsKey(stack, adapter), "NameServer", out var value)
            ? string.Join(',', value.AsText().Split([',', ' '], StringSplitOptions.RemoveEmptyEntries))
            : "";

    private static string? Find(string text, string pattern) =>
        Regex.Match(text, pattern, RegexOptions.IgnoreCase) is { Success: true } match ? match.Groups[1].Value : null;

    private static string DnsKey(string stack, string adapter) => $@"SYSTEM\CurrentControlSet\Services\{stack}\Parameters\Interfaces\{adapter}".TrimEnd('\\');
    private static string ServiceKey(string service) => @"SYSTEM\CurrentControlSet\Services\" + service;
    private static string Hive(string hive) => hive.Split(':')[0];
}
