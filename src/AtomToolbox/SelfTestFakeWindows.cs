using System.Globalization;
using System.Text.RegularExpressions;
using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Domain.Common;
using Atom.Toolbox.Domain.Power;
using Atom.Toolbox.Infrastructure.Power;
using Atom.Toolbox.Infrastructure.Registry;
using Atom.Toolbox.Infrastructure.SystemInfo;
using Atom.Toolbox.Infrastructure.Tweaks;

namespace Atom.Toolbox.Desktop;

/// <summary>
/// An in-memory Windows for the undo tests: registry, services, power values, netsh, bcdedit, dism
/// and DNS. Nothing here reaches the real PC. Every change counts as one step, so a test can make
/// step N fail or "crash" the app there.
/// </summary>
internal sealed class FakeWindows
{
    public const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
    public const string BootEntry = "{11111111-2222-3333-4444-555555555555}";
    public const string Wifi = "{aaaaaaaa-0000-0000-0000-000000000001}";

    public sealed class CrashException : Exception;

    public SortedDictionary<string, SortedDictionary<string, RegistryValue>> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);
    public SortedDictionary<string, bool> Running { get; } = new(StringComparer.OrdinalIgnoreCase);
    public SortedDictionary<string, uint> Power { get; } = new(StringComparer.OrdinalIgnoreCase);
    public SortedDictionary<string, string> Tcp { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string Scheme { get; set; } = Balanced;
    public string? DeletedScheme { get; set; }
    public string Teredo { get; set; } = "client";
    public string Reserved { get; set; } = "enabled";
    public List<string> Unknown { get; } = [];

    public int Steps { get; private set; }
    public int FailAt { get; set; }
    public int CrashAt { get; set; }
    private bool _dead;

    public FakeRegistry Registry { get; }
    public FakeServices Services { get; }
    public FakeRunner Processes { get; }
    public FakeEnvironment Environment { get; } = new();
    public FakePlans Plans { get; }
    public FakeAccent Accent { get; }
    public FakePower PowerReader { get; }
    public MemoryLedger Ledger { get; }

    public FakeWindows()
    {
        Registry = new FakeRegistry(this);
        Services = new FakeServices(this);
        Processes = new FakeRunner(this);
        Plans = new FakePlans(this);
        Accent = new FakeAccent(this);
        PowerReader = new FakePower(this);
        Ledger = new MemoryLedger(this);
        Keys["HKCU"] = new(StringComparer.OrdinalIgnoreCase);
        Keys["HKLM"] = new(StringComparer.OrdinalIgnoreCase);
    }

    public void ResetSteps()
    {
        Steps = 0;
        FailAt = 0;
        CrashAt = 0;
        _dead = false;
    }

    /// <summary>One change to the system is about to happen.</summary>
    public void Step()
    {
        if (_dead)
        {
            throw new CrashException();
        }
        Steps++;
        if (Steps == CrashAt + 1 && CrashAt > 0)
        {
            _dead = true;
            throw new CrashException();
        }
        if (Steps == FailAt)
        {
            throw new InvalidOperationException("simulated failure");
        }
    }

    public SortedDictionary<string, string> Snapshot()
    {
        var all = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, values) in Keys)
        {
            all["key " + key] = "";
            foreach (var (name, value) in values)
            {
                all[$"value {key} -> {name}"] = value.Type + ":" + value.AsText();
            }
        }
        foreach (var (name, running) in Running)
        {
            all["running " + name] = running.ToString();
        }
        foreach (var (name, value) in Power)
        {
            all["power " + name] = value.ToString(CultureInfo.InvariantCulture);
        }
        foreach (var (name, value) in Tcp)
        {
            all["tcp " + name] = value;
        }
        all["scheme"] = Scheme;
        all["teredo"] = Teredo;
        all["reserved"] = Reserved;
        return all;
    }

    /// <param name="ignoreRunning">A service that refuses to start is reported in the log; its start type must still be right.</param>
    public static string? Difference(SortedDictionary<string, string> before, SortedDictionary<string, string> after, bool ignoreRunning = false)
    {
        foreach (var key in before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase).Where(k => !ignoreRunning || !k.StartsWith("running ", StringComparison.Ordinal)))
        {
            var had = before.TryGetValue(key, out var old);
            var has = after.TryGetValue(key, out var now);
            if (had != has || old != now)
            {
                return $"{key}: was {(had ? $"'{old}'" : "absent")}, is {(has ? $"'{now}'" : "absent")}";
            }
        }
        return null;
    }

    private static string Join(string hive, string path) => hive.ToUpperInvariant() + "\\" + path.Trim('\\');

    public void Put(string hive, string path, string name, RegistryValue value)
    {
        Create(hive, path);
        Keys[Join(hive, path)][name] = value;
    }

    public void Create(string hive, string path)
    {
        var full = Join(hive, path);
        for (var at = full.IndexOf('\\'); at > 0; at = full.IndexOf('\\', at + 1))
        {
            Keys.TryAdd(full[..at], new(StringComparer.OrdinalIgnoreCase));
        }
        Keys.TryAdd(full, new(StringComparer.OrdinalIgnoreCase));
    }

    internal sealed class FakeRegistry(FakeWindows windows) : RegistryStore
    {
        public override bool TryRead(string hive, string path, string name, out RegistryValue value)
        {
            value = null!;
            return windows.Keys.TryGetValue(Join(hive, path), out var key) && key.TryGetValue(name, out value!);
        }

        public override bool ValueExists(string hive, string path, string name) => TryRead(hive, path, name, out _);
        public override bool KeyExists(string hive, string path) => windows.Keys.ContainsKey(Join(hive, path));

        public override IReadOnlyList<string> SubKeys(string hive, string path)
        {
            var prefix = Join(hive, path) + "\\";
            return windows.Keys.Keys
                .Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && k.IndexOf('\\', prefix.Length) < 0)
                .Select(k => k[prefix.Length..]).ToArray();
        }

        public override IReadOnlyList<string> ValueNames(string hive, string path) =>
            windows.Keys.TryGetValue(Join(hive, path), out var key) ? key.Keys.ToArray() : [];

        public override void Write(string hive, string path, string name, RegistryValue value)
        {
            windows.Step();
            windows.Put(hive, path, name, value);
        }

        public override void DeleteValue(string hive, string path, string name)
        {
            windows.Step();
            if (windows.Keys.TryGetValue(Join(hive, path), out var key))
            {
                key.Remove(name);
            }
        }

        public override void DeleteKeyTree(string hive, string path)
        {
            windows.Step();
            var full = Join(hive, path);
            foreach (var key in windows.Keys.Keys.Where(k =>
                         k.Equals(full, StringComparison.OrdinalIgnoreCase) ||
                         k.StartsWith(full + "\\", StringComparison.OrdinalIgnoreCase)).ToArray())
            {
                windows.Keys.Remove(key);
            }
        }

        public override bool DeleteEmptyKey(string hive, string path)
        {
            windows.Step();
            if (!KeyExists(hive, path))
            {
                return true;
            }
            if (ValueNames(hive, path).Count > 0 || SubKeys(hive, path).Count > 0)
            {
                return false;
            }
            windows.Keys.Remove(Join(hive, path));
            return true;
        }

        public override void EnsureKey(string hive, string path)
        {
            windows.Step();
            windows.Create(hive, path);
        }
    }

    /// <summary>Keeps start type and delayed flag in the fake registry, where the real service manager stores them.</summary>
    internal sealed class FakeServices(FakeWindows windows) : ServiceHost
    {
        private static string Key(string name) => @"SYSTEM\CurrentControlSet\Services\" + name;

        public override void SetStartup(string serviceName, string startup)
        {
            windows.Step();
            var start = startup switch { "disabled" => 4, "manual" => 3, _ => 2 };
            windows.Put("HKLM", Key(serviceName), "Start", new RegistryValue(RegistryValueType.DWord, start));
            if (startup is "delayed")
            {
                windows.Put("HKLM", Key(serviceName), "DelayedAutostart", new RegistryValue(RegistryValueType.DWord, 1));
            }
            else if (startup is "automatic-now" && windows.Registry.ValueExists("HKLM", Key(serviceName), "DelayedAutostart"))
            {
                windows.Put("HKLM", Key(serviceName), "DelayedAutostart", new RegistryValue(RegistryValueType.DWord, 0));
            }
        }

        public override uint GetState(string serviceName) => windows.Running.GetValueOrDefault(serviceName) ? 4u : 1u;

        public override void Stop(string serviceName)
        {
            windows.Step();
            windows.Running[serviceName] = false;
        }

        public override void Start(string serviceName)
        {
            windows.Step();
            windows.Running[serviceName] = true;
        }
    }

    internal sealed class FakeAccent(FakeWindows windows) : AccentService(windows.Registry, windows.Environment)
    {
        public override void Refresh()
        {
        }
    }

    internal sealed class FakePower(FakeWindows windows) : PowerValues
    {
        public override string? ActiveScheme() => windows.Scheme;
        public override string? ActiveSchemeName() => null;
        public override bool Exists(string scheme) => scheme != windows.DeletedScheme;
        public override uint? Read(string scheme, string subgroup, string setting, bool ac) =>
            Exists(scheme) && windows.Power.TryGetValue(FakePowerKey(scheme, subgroup, setting, ac), out var value) ? value : null;
    }

    /// <summary>The undo record in memory. Saving is a step too, so a test can fail or crash there. No window = a plain store.</summary>
    internal sealed class MemoryLedger(FakeWindows? windows = null) : UndoLedger(() => throw new NotSupportedException())
    {
        public string? Text { get; set; }
        public int Saves { get; private set; }
        protected override string? LoadText() => Text;
        protected override IDisposable? Exclusive() => null;
        protected override void Save(string text)
        {
            try
            {
                windows?.Step();
            }
            catch (InvalidOperationException ex)
            {
                throw new IOException("the disk is full (simulated)", ex);
            }
            Saves++;
            Text = text;
        }
    }

    internal sealed class FakePlans(FakeWindows windows) : IPowerPlanService
    {
        public Task<OperationResult<string?>> EnsureSchemeAsync(string templateGuid, string friendlyName, CancellationToken cancellationToken = default)
        {
            windows.Step();
            windows.Scheme = templateGuid;
            return Task.FromResult(OperationResult<string?>.Success(templateGuid));
        }

        public Task<IReadOnlyList<PowerPlan>> ListAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperationResult> ActivateAsync(string guid, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperationResult<string?>> ImportAsync(string file, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperationResult<PowerPlan>> ApplyBundledAsync(string planId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperationResult> DeleteAsync(string guid, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperationResult> RenameAsync(string guid, string name, string? description, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperationResult<PowerPlan>> DuplicateAsync(string guid, string name, string? description, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperationResult<long>> ExportAsync(string guid, string file, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OperationResult<PowerSchemeDetails>> ReadSchemeAsync(string guid, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PowerChangeResult> SetValueAsync(string guid, string subgroup, string setting, int ac, int dc, int? min, int? max, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <param name="root">A test folder for the data files. Without it the protected folder must not be used.</param>
    internal sealed class FakeEnvironment(string? root = null) : IEnvironmentService
    {
        public bool IsElevated => true;
        public string AppDataDirectory => root is null ? Path.GetTempPath() : Directory.CreateDirectory(Path.Combine(root, "AtomToolBox")).FullName;
        public string LocalAppDataDirectory => Path.GetTempPath();
        public string DownloadsDirectory => Path.GetTempPath();
        public string ProtectedDirectory => root is null
            ? throw new NotSupportedException("A test must not use the real undo folder.")
            : Directory.CreateDirectory(Path.Combine(root, "protected")).FullName;
        public void OpenUrl(string url) => throw new NotSupportedException();
        public void OpenShortcut(string command) => throw new NotSupportedException();
        public void OpenPath(string path) => throw new NotSupportedException();
        public void RestartExplorer()
        {
        }
    }

    /// <summary>Understands exactly the commands the catalog and the undo code use. Anything else is listed in <see cref="Unknown"/>.</summary>
    internal sealed class FakeRunner(FakeWindows windows) : IProcessRunner
    {
        private static readonly Dictionary<string, (string Sub, string Setting)> Timeouts = new(StringComparer.OrdinalIgnoreCase)
        {
            ["disk-timeout"] = ("SUB_DISK", "DISKIDLE"),
            ["monitor-timeout"] = ("SUB_VIDEO", "VIDEOIDLE"),
            ["standby-timeout"] = ("SUB_SLEEP", "STANDBYIDLE"),
            ["hibernate-timeout"] = ("SUB_SLEEP", "HIBERNATEIDLE")
        };

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var program = Path.GetFileNameWithoutExtension(request.Executable).ToLowerInvariant();
            var args = request.Arguments;
            var line = program + " " + string.Join(' ', args);
            string output;
            try
            {
                output = program switch
                {
                    "powercfg" => PowerCfg(args),
                    "netsh" => Netsh(line),
                    "bcdedit" => BcdEdit(args),
                    "dism" => Dism(line),
                    "powershell" => Script(args[^1]),
                    _ => Unsupported(line)
                };
            }
            catch (InvalidOperationException ex)
            {
                return Task.FromResult(new ProcessResult(1, "", ex.Message, false, TimeSpan.Zero));
            }
            return Task.FromResult(new ProcessResult(0, output, "", false, TimeSpan.Zero));
        }

        private string Unsupported(string line)
        {
            windows.Unknown.Add(line);
            throw new InvalidOperationException("unsupported in the fake: " + line);
        }

        private string PowerCfg(IReadOnlyList<string> args)
        {
            var verb = args[0].TrimStart('-', '/').ToLowerInvariant();
            string Resolve(string scheme) => scheme.Equals("SCHEME_CURRENT", StringComparison.OrdinalIgnoreCase) ? windows.Scheme : scheme;
            switch (verb)
            {
                case "setactive":
                    windows.Step();
                    windows.Scheme = Resolve(args[1]);
                    return "";
                case "setacvalueindex" or "setdcvalueindex":
                    windows.Step();
                    windows.Power[FakePowerKey(Resolve(args[1]), args[2], args[3], verb[3] == 'a')] =
                        uint.Parse(args[4], CultureInfo.InvariantCulture);
                    return "";
                case "h" or "hibernate":
                    windows.Step();
                    windows.Put("HKLM", @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled",
                        new RegistryValue(RegistryValueType.DWord, args[1] == "on" ? 1 : 0));
                    return "";
                case "change" or "x":
                    var name = args[1].TrimStart('-', '/');
                    if (!Timeouts.TryGetValue(name[..^3], out var target))
                    {
                        return Unsupported("powercfg change " + name);
                    }
                    windows.Step();
                    windows.Power[FakePowerKey(windows.Scheme, target.Sub, target.Setting, name.EndsWith("-ac", StringComparison.Ordinal))] =
                        uint.Parse(args[2], CultureInfo.InvariantCulture) * 60;
                    return "";
                default:
                    return Unsupported("powercfg " + string.Join(' ', args));
            }
        }

        private string Netsh(string line)
        {
            if (line.EndsWith("int tcp dump", StringComparison.Ordinal))
            {
                return "pushd interface tcp\nreset\nset global " + string.Join(' ', windows.Tcp.Select(kv => kv.Key + "=" + kv.Value)) + "\npopd";
            }
            if (line.EndsWith("interface teredo dump", StringComparison.Ordinal))
            {
                return "pushd interface teredo\nset state type=" + windows.Teredo + " servername=win1910.ipv6.microsoft.com\npopd";
            }
            windows.Step();
            var tcp = Regex.Match(line, @"int tcp set global (\w+)=(\w+)$");
            if (tcp.Success)
            {
                windows.Tcp[tcp.Groups[1].Value] = tcp.Groups[2].Value;
                return "";
            }
            var teredo = Regex.Match(line, @"teredo set state (?:type=)?(\w+)$");
            if (teredo.Success)
            {
                windows.Teredo = teredo.Groups[1].Value == "default" ? "client" : teredo.Groups[1].Value;
                return "";
            }
            var firewall = Regex.Match(line, @"advfirewall set (all|domain|private|public)profiles? state (on|off)$");
            if (firewall.Success)
            {
                foreach (var (word, key) in new[] { ("domain", "DomainProfile"), ("private", "StandardProfile"), ("public", "PublicProfile") })
                {
                    if (firewall.Groups[1].Value == "all" || firewall.Groups[1].Value == word)
                    {
                        windows.Put("HKLM", @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\" + key, "EnableFirewall",
                            new RegistryValue(RegistryValueType.DWord, firewall.Groups[2].Value == "on" ? 1 : 0));
                    }
                }
                return "";
            }
            return Unsupported(line);
        }

        private static readonly Dictionary<string, string> BootElements = new()
        {
            ["useplatformclock"] = "260000a2",
            ["useplatformtick"] = "260000a4",
            ["disabledynamictick"] = "260000a5"
        };

        private string BcdEdit(IReadOnlyList<string> args)
        {
            if (args[0] == "/enum")
            {
                return "Windows Boot Loader\n-------------------\nidentifier              " + BootEntry + "\ndevice partition=C:";
            }
            var key = $@"BCD00000000\Objects\{BootEntry}\Elements\{BootElements[args[1]]}";
            windows.Step();
            if (args[0] == "/deletevalue")
            {
                if (!windows.Registry.KeyExists("HKLM", key))
                {
                    throw new InvalidOperationException("element not found");
                }
                windows.Keys.Remove("HKLM\\" + key);
                return "";
            }
            windows.Put("HKLM", key, "Element",
                new RegistryValue(RegistryValueType.Binary, new[] { (byte)(args[2] is "yes" or "true" or "on" ? 1 : 0) }));
            return "";
        }

        private string Dism(string line)
        {
            if (line.Contains("/Get-ReservedStorageState", StringComparison.Ordinal))
            {
                return $"Reserved storage is {windows.Reserved}.";
            }
            windows.Step();
            windows.Reserved = line.EndsWith("/State:Enabled", StringComparison.Ordinal) ? "enabled" : "disabled";
            return "";
        }

        /// <summary>DNS is the only script that changes a tracked setting; app removals change nothing the snapshot holds.</summary>
        private string Script(string script)
        {
            if (script.Contains("SvcHostSplitThresholdInKB", StringComparison.Ordinal))
            {
                windows.Step();
                windows.Put("HKLM", @"SYSTEM\CurrentControlSet\Control", "SvcHostSplitThresholdInKB",
                    new RegistryValue(RegistryValueType.DWord, script.Contains("Win32_PhysicalMemory", StringComparison.Ordinal) ? 16777216 : 3670016));
                return "";
            }
            if (!script.Contains("Set-DnsClientServerAddress", StringComparison.Ordinal))
            {
                return "";
            }
            if (script.Contains("$six", StringComparison.Ordinal))
            {
                // The catalog undo: only adapters that still use Cloudflare, and only their IPv4 list.
                if (windows.Registry.TryRead("HKLM", @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + Wifi, "NameServer", out var now) &&
                    now.AsText() == "1.1.1.1,1.0.0.1")
                {
                    windows.Step();
                    SetDns(Wifi, "Tcpip", "");
                }
                return "";
            }
            var adapters = Regex.Matches(script, @"\{[0-9a-fA-F-]{36}\}").Select(m => m.Value).DefaultIfEmpty(Wifi).Distinct().ToArray();
            foreach (var adapter in adapters)
            {
                windows.Step();
                if (script.Contains("-ResetServerAddresses", StringComparison.Ordinal))
                {
                    SetDns(adapter, "Tcpip", "");
                    SetDns(adapter, "Tcpip6", "");
                }
                foreach (Match set in Regex.Matches(script, @"-ServerAddresses\s*@?\((?<list>[^)]*)\)"))
                {
                    var list = Regex.Matches(set.Groups["list"].Value, "'([^']+)'").Select(m => m.Groups[1].Value).ToArray();
                    SetDns(adapter, list[0].Contains(':') ? "Tcpip6" : "Tcpip", string.Join(',', list));
                }
            }
            return "";
        }

        private void SetDns(string adapter, string stack, string value)
        {
            var key = $@"SYSTEM\CurrentControlSet\Services\{stack}\Parameters\Interfaces\{adapter}";
            if (value.Length > 0 || windows.Registry.ValueExists("HKLM", key, "NameServer"))
            {
                windows.Put("HKLM", key, "NameServer", new RegistryValue(RegistryValueType.String, value));
            }
        }
    }

    /// <summary>Alias or GUID, one spelling for both, so powercfg text and GUID access meet in the same place.</summary>
    public static string FakePowerKey(string scheme, string sub, string setting, bool ac) =>
        $"{scheme}/{Alias(sub)}/{Alias(setting)}/{(ac ? "ac" : "dc")}".ToLowerInvariant();

    private static string Alias(string value) => PowerValues.Resolve(value);
}
