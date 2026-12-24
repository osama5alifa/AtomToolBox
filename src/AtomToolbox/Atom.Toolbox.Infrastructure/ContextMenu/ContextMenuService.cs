using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Domain.Common;
using Atom.Toolbox.Domain.Maintenance;
using Atom.Toolbox.Infrastructure.Registry;

namespace Atom.Toolbox.Infrastructure.ContextMenu;

/// <summary>
/// Builds the command lines for the "add" verbs.
/// Explorer pastes the clicked path into %1/%V before it starts the process. A placeholder must
/// therefore never sit inside PowerShell code: a file name containing a quote would become code.
/// Instead, cmd stores the path in the ATOM_PATH variable, inside double quotes (a Windows file
/// name cannot contain a double quote), and PowerShell reads that variable as data.
/// </summary>
internal static class ContextMenuCommands
{
    public const string PathVariable = "ATOM_PATH";

    public const string CopyPathScript = "Set-Clipboard -Value $env:ATOM_PATH";
    public const string PowerShellHereScript = "Set-Location -LiteralPath $env:ATOM_PATH";

    /// <summary>
    /// <c>/s</c> with a leading quote makes cmd strip only the outer pair, so the inner quotes
    /// around the path survive. <c>/d</c> skips AutoRun, <c>/v:off</c> stops <c>!</c> expansion.
    /// </summary>
    public static string PowerShellWithPath(string placeholder, string script, bool hidden, bool noExit) =>
        "cmd.exe /d /v:off /s /c \"set \"" + PathVariable + "=" + placeholder + "\" && powershell.exe -NoProfile" +
        (hidden ? " -WindowStyle Hidden" : "") +
        (noExit ? " -NoExit" : "") +
        " -Command \"" + script + "\"\"";

    /// <summary>
    /// Builds the elevated cmd argument from the variable inside PowerShell. The path ends up in
    /// double quotes inside a <c>/s /c "..."</c> wrapper. Files and folders need different
    /// switches: <c>takeown /r</c> rejects a file. <paramref name="elevate"/> is false only in
    /// the self-test, which cannot answer a UAC prompt.
    /// </summary>
    public static string TakeOwnershipScript(bool folder, bool elevate) =>
        "$p=$env:ATOM_PATH; $q=[char]34; " +
        "$a='/d /v:off /s /c '+$q+'takeown /f '+$q+$p+$q+'" + (folder ? " /r /d y" : "") +
        " && icacls '+$q+$p+$q+' /grant *S-1-5-32-544:F" + (folder ? " /t" : "") + "'+$q; " +
        (elevate
            ? "Start-Process cmd.exe -Verb RunAs -ArgumentList $a"
            : "Start-Process cmd.exe -ArgumentList $a -Wait -WindowStyle Hidden");
}

/// <summary>
/// All context-menu entries are written directly to the registry. The "add" verbs live in HKCU;
/// the "remove" entries use the HKLM shell-extension block list. No helper process is spawned.
/// </summary>
public sealed class ContextMenuService(RegistryStore registry) : IContextMenuService
{
    private const string BlockedKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked";
    private const string ExplorerAdvanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    internal static readonly string CopyPathCommand =
        ContextMenuCommands.PowerShellWithPath("%1", ContextMenuCommands.CopyPathScript, hidden: true, noExit: false);

    // Not injectable: with /s, cmd keeps the quotes because the command does not start with one.
    private const string CmdHereCommand = "cmd.exe /s /k pushd \"%V\"";

    internal static readonly string PowerShellHereCommand =
        ContextMenuCommands.PowerShellWithPath("%V", ContextMenuCommands.PowerShellHereScript, hidden: false, noExit: true);

    private const string NotepadCommand = "notepad.exe \"%1\"";

    internal static readonly string TakeOwnershipFileCommand = ContextMenuCommands.PowerShellWithPath(
        "%1", ContextMenuCommands.TakeOwnershipScript(folder: false, elevate: true), hidden: true, noExit: false);

    internal static readonly string TakeOwnershipFolderCommand = ContextMenuCommands.PowerShellWithPath(
        "%1", ContextMenuCommands.TakeOwnershipScript(folder: true, elevate: true), hidden: true, noExit: false);

    /// <summary>
    /// Exact command lines written by 0.2.6 and earlier, with the safe commands each may become.
    /// They put the path inside single-quoted PowerShell and are replaced by
    /// <see cref="MigrateLegacyCommands"/>. Only these exact values are rewritten, so a command
    /// the user changed by hand is left alone. 0.2.6 used one take-ownership command for files
    /// and folders; each verb key gets its own replacement.
    /// </summary>
    private static readonly Dictionary<string, string[]> LegacyCommands = new(StringComparer.Ordinal)
    {
        ["powershell.exe -NoProfile -WindowStyle Hidden -Command \"Set-Clipboard -Value '%1'\""] = [CopyPathCommand],
        ["powershell.exe -NoProfile -NoExit -Command \"Set-Location -LiteralPath '%V'\""] = [PowerShellHereCommand],
        ["powershell.exe -NoProfile -WindowStyle Hidden -Command \"Start-Process cmd -Verb RunAs -ArgumentList '/c takeown /f \\\"%1\\\" /r /d y && icacls \\\"%1\\\" /grant *S-1-5-32-544:F /t'\""] =
            [TakeOwnershipFileCommand, TakeOwnershipFolderCommand]
    };

    /// <summary>The 0.2.6 command lines that <see cref="MigrateLegacyCommands"/> replaces. Used by the self-test.</summary>
    internal static IReadOnlyCollection<string> LegacyCommandLines => LegacyCommands.Keys;

    public IReadOnlyList<ContextMenuDefinition> Entries { get; } = BuildEntries();

    public Task<IReadOnlyDictionary<string, bool>> GetStateAsync(CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyDictionary<string, bool>>(() =>
        {
            try
            {
                MigrateLegacyCommands();
            }
            catch (Exception)
            {
                // Reading the state must still work; the migration runs again next time.
            }
            return ReadState();
        }, cancellationToken);

    /// <summary>Live on/off state of every entry. Changes nothing (the self-test uses this).</summary>
    internal IReadOnlyDictionary<string, bool> ReadState() =>
        Entries.ToDictionary(e => e.Id, IsEnabled, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Rewrites verbs that still hold a 0.2.6 command line with the safe version.
    /// Returns the number of command values changed.
    /// </summary>
    public int MigrateLegacyCommands()
    {
        // Test mode opens the app on a real PC and must not change it.
        if (Atom.Toolbox.Infrastructure.SystemInfo.TestMode.Variable("ATOM_NO_ELEVATION") == "1")
        {
            return 0;
        }

        var changed = 0;
        foreach (var definition in Entries.Where(e => e.Kind == ContextMenuKind.AddVerb))
        {
            foreach (var verb in definition.VerbKeys)
            {
                if (UpgradeCommand(registry, "HKCU", verb.Key, verb.Command))
                {
                    changed++;
                }
            }
        }
        return changed;
    }

    /// <summary>Replaces <paramref name="verbKey"/>\command when it holds the legacy form of <paramref name="safeCommand"/>.</summary>
    internal static bool UpgradeCommand(RegistryStore registry, string hive, string verbKey, string safeCommand)
    {
        var commandKey = verbKey + @"\command";
        if (!registry.TryRead(hive, commandKey, string.Empty, out var current) ||
            !LegacyCommands.TryGetValue(current.AsText(), out var replacements) ||
            !replacements.Contains(safeCommand, StringComparer.Ordinal))
        {
            return false;
        }

        registry.SetString(hive, commandKey, string.Empty, safeCommand, expand: false);
        return true;
    }

    public Task<OperationResult> SetAsync(ContextMenuDefinition definition, bool enabled, CancellationToken cancellationToken = default) =>
        Task.Run(() => Set(definition, enabled), cancellationToken);

    private OperationResult Set(ContextMenuDefinition definition, bool enabled) =>
        definition.Kind switch
        {
            ContextMenuKind.Block => SetBlock(definition, enabled),
            ContextMenuKind.Key => SetKey(definition, enabled),
            ContextMenuKind.DWord => SetDWord(definition, enabled),
            ContextMenuKind.AddVerb => SetVerb(definition, enabled),
            _ => OperationResult.Fail("Unsupported context-menu entry.")
        };

    private OperationResult SetBlock(ContextMenuDefinition definition, bool enabled)
    {
        if (enabled)
        {
            registry.SetString("HKLM", BlockedKey, definition.ValueName!, string.Empty, expand: false);
        }
        else
        {
            registry.DeleteValue("HKLM", BlockedKey, definition.ValueName!);
        }

        var present = registry.ValueExists("HKLM", BlockedKey, definition.ValueName!);
        return present == enabled
            ? OperationResult.Success
            : OperationResult.Fail("The shell extension block list could not be verified.");
    }

    private OperationResult SetKey(ContextMenuDefinition definition, bool enabled)
    {
        if (enabled)
        {
            registry.EnsureKey("HKCU", definition.Key!);
        }
        else
        {
            registry.DeleteKeyTree("HKCU", definition.RemoveKey ?? definition.Key!);
        }

        var exists = registry.KeyExists("HKCU", definition.Key!);
        return exists == enabled
            ? OperationResult.Success
            : OperationResult.Fail("The context-menu key could not be verified.");
    }

    private OperationResult SetDWord(ContextMenuDefinition definition, bool enabled)
    {
        if (enabled)
        {
            registry.SetDWord("HKCU", definition.Key!, definition.ValueName!, 1);
        }
        else
        {
            registry.DeleteValue("HKCU", definition.Key!, definition.ValueName!);
        }

        var present = registry.ValueExists("HKCU", definition.Key!, definition.ValueName!);
        return present == enabled
            ? OperationResult.Success
            : OperationResult.Fail("The context-menu value could not be verified.");
    }

    private OperationResult SetVerb(ContextMenuDefinition definition, bool enabled)
    {
        if (!enabled)
        {
            foreach (var key in definition.VerbKeys)
            {
                registry.DeleteKeyTree("HKCU", key.Key);
            }

            var remaining = definition.VerbKeys.Where(k => registry.KeyExists("HKCU", k.Key)).ToArray();
            return remaining.Length == 0
                ? OperationResult.Success
                : OperationResult.Fail($"Could not remove {remaining.Length} context-menu key(s).");
        }

        foreach (var key in definition.VerbKeys)
        {
            registry.EnsureKey("HKCU", key.Key);
            foreach (var (name, value) in key.Values)
            {
                registry.SetString("HKCU", key.Key, name, value, expand: false);
            }
            registry.SetString("HKCU", key.Key + @"\command", string.Empty, key.Command, expand: false);
        }

        foreach (var key in definition.VerbKeys)
        {
            if (!registry.TryRead("HKCU", key.Key + @"\command", string.Empty, out var command) ||
                !string.Equals(command.AsText(), key.Command, StringComparison.Ordinal))
            {
                return OperationResult.Fail("The new context-menu command could not be verified.");
            }
        }

        return OperationResult.Success;
    }

    private bool IsEnabled(ContextMenuDefinition definition) => definition.Kind switch
    {
        ContextMenuKind.Block => registry.ValueExists("HKLM", BlockedKey, definition.ValueName!),
        ContextMenuKind.Key => registry.KeyExists("HKCU", definition.Key!),
        ContextMenuKind.DWord => registry.ValueExists("HKCU", definition.Key!, definition.ValueName!),
        ContextMenuKind.AddVerb => definition.VerbKeys.All(k => registry.KeyExists("HKCU", k.Key)),
        _ => false
    };

    private static IReadOnlyList<ContextMenuDefinition> BuildEntries() =>
    [
        new()
        {
            Id = "show_more_options",
            Name = "RESTORE OLD CONTEXT MENU",
            Description = "Bypasses the Windows 11 condensed menu and restores the classic right-click menu.",
            Kind = ContextMenuKind.Key,
            Key = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32",
            RemoveKey = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}"
        },
        Block("give_access_to", "REMOVE \"GIVE ACCESS TO\"", "Removes \"Give access to\" from the context menu.", "{f81e9010-6ea4-11ce-a7ff-00aa003ca9f6}"),
        Block("share", "REMOVE \"SHARE\"", "Removes the Share option from the context menu.", "{e2bf9676-5f8f-435c-97eb-11607a5bedf7}"),
        Block("cast_to_device", "REMOVE \"CAST TO DEVICE\"", "Removes \"Cast to Device\" from the context menu.", "{7AD84985-87B4-4a16-BE58-8B72A5B390F7}"),
        Block("scan_defender", "REMOVE \"SCAN WITH DEFENDER\"", "Removes \"Scan with Microsoft Defender\" from the context menu.", "{09A47860-11B0-4DA5-AFA5-26D86198A780}"),
        Block("pin_start", "REMOVE \"PIN TO START\"", "Removes \"Pin to Start\" from the context menu.", "{470C0EBD-5D73-4d58-9CED-E91E22E23282}"),
        Block("pin_taskbar", "REMOVE \"PIN TO TASKBAR\"", "Removes \"Pin to taskbar\" from the context menu.", "{90AA3A4E-1CBA-4233-B8BB-535773D48449}"),
        Block("previous_versions", "REMOVE \"PREVIOUS VERSIONS\"", "Removes \"Previous Versions\" from the context menu.", "{596AB062-B4D2-4215-9F74-E9109B0A8153}"),
        Block("print", "REMOVE \"PRINT\"", "Blocks an id that current Windows versions do not use, so Print normally stays in the menu.", "{b1eb6d45-4f1b-11ce-abe1-00aa00b9e6ba}"),
        Block("send_to", "REMOVE \"SEND TO\"", "Removes \"Send to\" from the context menu.", "{7BA4C740-9E81-11CF-99D3-00AA004AE837}"),
        Block("copy_to_folder", "REMOVE \"COPY TO FOLDER\"", "Removes \"Copy to folder\" from the context menu.", "{C2FBB630-2971-11d1-A18C-00C04FD75D13}"),
        Block("move_to_folder", "REMOVE \"MOVE TO FOLDER\"", "Removes \"Move to folder\" from the context menu.", "{C2FBB631-2971-11d1-A18C-00C04FD75D13}"),
        new()
        {
            Id = "new_bing_search",
            Name = "REMOVE \"BING SEARCH\"",
            Description = "Sets the Explorer value DisableSearchBoxSuggestions. Windows documents this name only as a policy in another place, so it may change nothing.",
            Kind = ContextMenuKind.DWord,
            Key = ExplorerAdvanced,
            ValueName = "DisableSearchBoxSuggestions"
        },
        Verb("copy_path", "ADD \"COPY AS PATH\"",
            "Adds a working \"Copy as path\" entry to files and folders (HKCU, no admin needed).",
            new ContextMenuVerbKey(
                @"Software\Classes\AllFilesystemObjects\shell\AtomCopyPath",
                new Dictionary<string, string>
                {
                    ["MUIVerb"] = "Copy as path",
                    ["Icon"] = "imageres.dll,-5302",
                    ["Position"] = "Top"
                },
                CopyPathCommand)),
        Verb("cmd_here", "ADD \"OPEN CMD HERE\"",
            "Adds \"Open Command Prompt here\" to folder and folder-background menus.",
            new ContextMenuVerbKey(
                @"Software\Classes\Directory\shell\AtomCmdHere",
                new Dictionary<string, string> { ["MUIVerb"] = "Open Command Prompt here", ["Icon"] = "cmd.exe" },
                CmdHereCommand),
            new ContextMenuVerbKey(
                @"Software\Classes\Directory\Background\shell\AtomCmdHere",
                new Dictionary<string, string> { ["MUIVerb"] = "Open Command Prompt here", ["Icon"] = "cmd.exe" },
                CmdHereCommand)),
        Verb("powershell_here", "ADD \"OPEN POWERSHELL HERE\"",
            "Adds \"Open PowerShell here\" to folder and folder-background menus.",
            new ContextMenuVerbKey(
                @"Software\Classes\Directory\shell\AtomPwshHere",
                new Dictionary<string, string> { ["MUIVerb"] = "Open PowerShell here", ["Icon"] = "powershell.exe" },
                PowerShellHereCommand),
            new ContextMenuVerbKey(
                @"Software\Classes\Directory\Background\shell\AtomPwshHere",
                new Dictionary<string, string> { ["MUIVerb"] = "Open PowerShell here", ["Icon"] = "powershell.exe" },
                PowerShellHereCommand)),
        Verb("notepad", "ADD \"OPEN WITH NOTEPAD\"",
            "Adds \"Open with Notepad\" to the right-click menu of every file.",
            new ContextMenuVerbKey(
                @"Software\Classes\*\shell\AtomOpenNotepad",
                new Dictionary<string, string> { ["MUIVerb"] = "Open with Notepad", ["Icon"] = "notepad.exe" },
                NotepadCommand)),
        Verb("take_ownership", "ADD \"TAKE OWNERSHIP\"",
            "Adds a working Take Ownership entry (UAC prompt on click; grants Administrators full control).",
            new ContextMenuVerbKey(
                @"Software\Classes\*\shell\TakeOwnership",
                new Dictionary<string, string>
                {
                    ["MUIVerb"] = "Take Ownership",
                    ["Icon"] = "takeown.exe",
                    ["HasLUAShield"] = ""
                },
                TakeOwnershipFileCommand),
            new ContextMenuVerbKey(
                @"Software\Classes\Directory\shell\TakeOwnership",
                new Dictionary<string, string>
                {
                    ["MUIVerb"] = "Take Ownership",
                    ["Icon"] = "takeown.exe",
                    ["HasLUAShield"] = ""
                },
                TakeOwnershipFolderCommand))
    ];

    private static ContextMenuDefinition Block(string id, string name, string description, string clsid) => new()
    {
        Id = id,
        Name = name,
        Description = description,
        Kind = ContextMenuKind.Block,
        Key = BlockedKey,
        ValueName = clsid,
        WritesMachineState = true
    };

    private static ContextMenuDefinition Verb(string id, string name, string description, params ContextMenuVerbKey[] keys) => new()
    {
        Id = id,
        Name = name,
        Description = description,
        Kind = ContextMenuKind.AddVerb,
        VerbKeys = keys
    };
}
