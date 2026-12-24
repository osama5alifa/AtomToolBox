using System.Diagnostics;
using System.Text.Json;
using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Domain.Common;
using Atom.Toolbox.Infrastructure.Registry;
using Atom.Toolbox.Infrastructure.State;

namespace Atom.Toolbox.Infrastructure.Maintenance;

/// <summary>
/// Process monitor and reversible application blocking through Image File Execution Options.
/// The previous Debugger value is preserved so UNBLOCK always restores the machine exactly.
/// </summary>
public sealed class MonitorService(RegistryStore registry, IEnvironmentService environment) : IMonitorService
{
    internal const string IfeoRoot = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";

    /// <summary>Written by 0.2.7 and older. Windows never reads it, so those blocks did nothing.</summary>
    private const string LegacyIfeoRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Image File Execution Options";

    /// <summary>
    /// Can be killed but never blocked: without these the user cannot sign in, use the desktop,
    /// approve a UAC prompt or open this app again to undo the block.
    /// </summary>
    private static readonly HashSet<string> NeverBlock = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "userinit", "logonui", "sihost", "taskhostw", "runtimebroker", "ctfmon", "consent", "conhost",
        "dllhost", "rundll32", "lsaiso", "spoolsv", "wmiprvse", "trustedinstaller", "tiworker", "msiexec",
        "msmpeng", "nissrv", "mpdefendercoreservice", "securityhealthservice", "securityhealthsystray",
        "startmenuexperiencehost", "shellexperiencehost", "searchhost", "searchapp", "applicationframehost",
        "systemsettings", "textinputhost", "backgroundtaskhost", "dashost", "wlanext", "werfault",
        "cmd", "powershell", "taskmgr", "regedit", "reg", "mmc", "where", "dotnet", "atomtoolbox"
    };

    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "idle", "registry", "memory compression", "secure system", "smss", "csrss",
        "wininit", "winlogon", "services", "lsass", "fontdrvhost", "dwm", "svchost", "audiodg", "wudfhost"
    };

    /// <summary>
    /// The saved Debugger value is a command Windows later runs with any rights, so the record must
    /// sit where normal programs cannot change it.
    /// </summary>
    private string StorePath => Path.Combine(environment.ProtectedDirectory, "blocked.json");

    /// <summary>Records of 0.2.7 and older, in the user's profile. Still shown and unblocked, but never written back.</summary>
    private readonly string _oldStorePath = Path.Combine(environment.AppDataDirectory, "blocked.json");
    private readonly object _gate = new();

    public Task<IReadOnlyList<MonitorProcess>> ListProcessesAsync(CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<MonitorProcess>>(() =>
        {
            var list = new List<MonitorProcess>(256);
            foreach (var process in Process.GetProcesses())
            {
                using (process)
                {
                    try
                    {
                        list.Add(new MonitorProcess(process.Id, process.ProcessName + ".exe", process.WorkingSet64 / 1024 / 1024));
                    }
                    catch (Exception)
                    {
                        // Exited while enumerating.
                    }
                }
            }

            return list.OrderByDescending(p => p.MemoryMb).Take(40).ToArray();
        }, cancellationToken);

    public Task<OperationResult> KillAsync(int pid, string name, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            if (pid <= 4)
            {
                return OperationResult.Fail("Invalid process id.");
            }

            var bare = Path.GetFileNameWithoutExtension(name);
            if (Protected.Contains(bare))
            {
                return OperationResult.Fail($"\"{bare}\" is a protected system process.");
            }

            try
            {
                using var process = Process.GetProcessById(pid);
                if (!string.Equals(process.ProcessName, bare, StringComparison.OrdinalIgnoreCase))
                {
                    return OperationResult.Fail("The process list is stale. Refresh and try again.");
                }

                process.Kill();
                return OperationResult.Success;
            }
            catch (ArgumentException)
            {
                return OperationResult.Fail("The process has already exited.");
            }
            catch (Exception ex)
            {
                return OperationResult.Fail(ex.Message);
            }
        }, cancellationToken);

    /// <summary>Registry writes and process kills run on a pool thread so the window stays responsive.</summary>
    public Task<OperationResult> BlockAsync(string executable, CancellationToken cancellationToken = default) =>
        Task.Run(() => Block(executable), cancellationToken);

    private OperationResult Block(string executable)
    {
        if (!environment.IsElevated)
        {
            return OperationResult.Fail("Administrator rights are required to block applications.");
        }

        var exe = Normalize(executable);
        if (exe is null)
        {
            return OperationResult.Fail("Invalid executable name.");
        }

        if (!CanBlock(exe))
        {
            return OperationResult.Fail($"\"{exe}\" is needed by Windows or AtomToolBox and cannot be blocked.");
        }

        var store = Load();
        lock (_gate)
        {
            if (IsActive(exe))
            {
                return OperationResult.Fail("This application is already blocked.");
            }
        }

        RemoveLegacyBlock(exe);
        var keyPath = IfeoRoot + "\\" + exe;
        var previous = registry.TryRead("HKLM", keyPath, "Debugger", out var value) ? value.AsText() : string.Empty;
        var where = BlockCommand;
        // Saved first: a crash after the registry write must still be undoable.
        store[exe] = new BlockRecord(previous, DateTimeOffset.Now);
        try
        {
            JsonFile.WriteOrThrow(StorePath, store);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Fail("Not blocked: the earlier setting could not be saved. " + ex.Message);
        }
        registry.SetString("HKLM", keyPath, "Debugger", where, expand: false);

        if (!registry.TryRead("HKLM", keyPath, "Debugger", out var check) ||
            !string.Equals(check.AsText(), where, StringComparison.OrdinalIgnoreCase))
        {
            return OperationResult.Fail("The block could not be verified.");
        }

        RemoveOld(exe);

        try
        {
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
            {
                using (process)
                {
                    process.Kill();
                }
            }
        }
        catch (Exception)
        {
            // The block applies to the next launch regardless.
        }

        return OperationResult.Success;
    }

    public Task<OperationResult> UnblockAsync(string executable, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            var exe = Normalize(executable);
            if (exe is null)
            {
                return OperationResult.Fail("Invalid executable name.");
            }

            var store = Load();
            BlockRecord? record;
            var fromOldFile = false;
            lock (_gate)
            {
                if (!store.TryGetValue(exe, out record) && !(fromOldFile = LoadOld().TryGetValue(exe, out record)))
                {
                    return OperationResult.Fail("This application is not in the block list.");
                }
            }

            // Only undo our own value. A block saved by 0.2.7 or older was never written to the key
            // Windows uses, so a Debugger value found there belongs to someone else.
            if (IsActive(exe))
            {
                var keyPath = IfeoRoot + "\\" + exe;
                if (!fromOldFile && !string.IsNullOrWhiteSpace(record!.PreviousDebugger))
                {
                    registry.SetString("HKLM", keyPath, "Debugger", record.PreviousDebugger, expand: false);
                }
                else
                {
                    registry.DeleteValue("HKLM", keyPath, "Debugger");
                }
            }
            RemoveLegacyBlock(exe);

            lock (_gate)
            {
                store.Remove(exe);
            }
            JsonFile.Write(StorePath, store);
            RemoveOld(exe);
            return OperationResult.Success;
        }, cancellationToken);

    public Task<IReadOnlyList<BlockedApplication>> ListBlockedAsync(CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<BlockedApplication>>(() =>
            LoadOld().Where(old => !Load().ContainsKey(old.Key)).Concat(Load()).Select(kv => new BlockedApplication(kv.Key, kv.Value.BlockedAt, kv.Value.PreviousDebugger.Length > 0, IsActive(kv.Key)))
                .OrderByDescending(b => b.BlockedAt)
                .ToArray(), cancellationToken);

    internal static bool CanBlock(string exe) => !NeverBlock.Contains(Path.GetFileNameWithoutExtension(exe));

    private static string BlockCommand => Path.Combine(Environment.SystemDirectory, "where.exe");

    private bool IsActive(string exe) =>
        registry.TryRead("HKLM", IfeoRoot + "\\" + exe, "Debugger", out var value) &&
        string.Equals(value.AsText(), BlockCommand, StringComparison.OrdinalIgnoreCase);

    private void RemoveLegacyBlock(string exe)
    {
        var keyPath = LegacyIfeoRoot + "\\" + exe;
        if (registry.TryRead("HKLM", keyPath, "Debugger", out var value) &&
            string.Equals(value.AsText(), BlockCommand, StringComparison.OrdinalIgnoreCase))
        {
            registry.DeleteValue("HKLM", keyPath, "Debugger");
        }
    }

    private Dictionary<string, BlockRecord> Load() => JsonFile.Read<Dictionary<string, BlockRecord>>(StorePath, []);

    private Dictionary<string, BlockRecord> LoadOld() => JsonFile.Read<Dictionary<string, BlockRecord>>(_oldStorePath, []);

    private void RemoveOld(string exe)
    {
        var old = LoadOld();
        if (old.Remove(exe))
        {
            JsonFile.Write(_oldStorePath, old);
        }
    }

    private static string? Normalize(string executable)
    {
        var name = (executable ?? string.Empty).Trim().ToLowerInvariant();
        if (!name.EndsWith(".exe", StringComparison.Ordinal))
        {
            name += ".exe";
        }

        foreach (var c in name)
        {
            if (!char.IsLetterOrDigit(c) && c is not ('.' or '_' or '-' or ' '))
            {
                return null;
            }
        }

        var bare = Path.GetFileNameWithoutExtension(name);
        return name.Length is > 4 and < 70 && !Protected.Contains(bare) ? name : null;
    }

    public sealed record BlockRecord(string PreviousDebugger, DateTimeOffset BlockedAt);
}
