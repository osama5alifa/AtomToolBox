using System.Runtime.InteropServices;

namespace Atom.Toolbox.Infrastructure.Power;

/// <summary>
/// Reads power settings through powrprof.dll, so nothing depends on powercfg's translated text.
/// Virtual so tests can replace it.
/// </summary>
public class PowerValues
{
    /// <summary>The names powercfg accepts, from "powercfg /aliasesh". A self-test compares them with this PC.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["SUB_PROCESSOR"] = "54533251-82be-4824-96c1-47b60b740d00",
        ["SUB_SLEEP"] = "238c9fa8-0aad-41ed-83f4-97be242c8f20",
        ["SUB_VIDEO"] = "7516b95f-f776-4464-8c53-06167f40cc99",
        ["SUB_DISK"] = "0012ee47-9041-4b5d-9b77-535fba8b1442",
        ["SUB_BUTTONS"] = "4f971e89-eebd-4455-a8de-9e59040e7347",
        ["SUB_GRAPHICS"] = "5fb4938d-1ee8-4b0f-9a3c-5036b0ab995c",
        ["PROCTHROTTLEMAX"] = "bc5038f7-23e0-4960-96da-33abaf5935ec",
        ["PROCTHROTTLEMIN"] = "893dee8e-2bef-41e0-89c6-b55d0929964c",
        ["SYSCOOLPOL"] = "94d3a615-a899-4ac5-ae2b-e4d8f634367f",
        ["IDLEDISABLE"] = "5d76a2ca-e8c0-402f-a133-2158492d58ad",
        ["THROTTLING"] = "3b04d4fd-1cc7-4f23-ab1c-d1337819c4bb",
        ["CPMINCORES"] = "0cc5b647-c1df-4637-891a-dec35c318583",
        ["CPMAXCORES"] = "ea062031-0e34-4ff1-9b6d-eb1059334028",
        ["PERFBOOSTMODE"] = "be337238-0d82-4146-a960-4f3749d470c7",
        ["STANDBYIDLE"] = "29f6c1db-86da-48c5-9fdb-f2b67b1f44da",
        ["HIBERNATEIDLE"] = "9d7815a6-7ee4-497e-8888-515a05f02364",
        ["HYBRIDSLEEP"] = "94ac6d29-73ce-41a6-809f-6363ba21b47e",
        ["RTCWAKE"] = "bd3b718a-0680-4d9d-8ab2-e1d2b4ac806d",
        ["VIDEOIDLE"] = "3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e",
        ["ADAPTBRIGHT"] = "fbd9aa66-9553-4097-ba44-ed6e9d65eab8",
        ["DISKIDLE"] = "6738e2c4-e8a5-4a42-b16a-e040e769756e",
        ["LIDACTION"] = "5ca83367-6e45-459f-a27b-476b1d01c936",
        ["PBUTTONACTION"] = "7648efa3-dd9c-4e3e-b566-50f929386280",
        ["GPUPREFERENCEPOLICY"] = "dd848b2a-8a5d-4451-9ae2-39cd41658f6c"
    };

    internal static string Resolve(string aliasOrGuid) =>
        (Aliases.TryGetValue(aliasOrGuid, out var guid) ? guid : aliasOrGuid).ToLowerInvariant();

    public virtual string? ActiveScheme()
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out var pointer) != 0 || pointer == IntPtr.Zero)
        {
            return null;
        }
        try
        {
            return Marshal.PtrToStructure<Guid>(pointer).ToString("D");
        }
        finally
        {
            LocalFree(pointer);
        }
    }

    /// <summary>False only when Windows lists its plans and this one is not among them.</summary>
    public virtual bool Exists(string scheme) =>
        NativePowerSchemes.TryList() is not { } plans || plans.Any(p => p.Guid.Equals(scheme, StringComparison.OrdinalIgnoreCase));

    /// <summary>The name of the active plan, in the display language.</summary>
    public virtual string? ActiveSchemeName() => NativePowerSchemes.TryList()?.FirstOrDefault(p => p.IsActive)?.Name;

    /// <summary>The stored value, or null when this PC does not have the plan or the setting.</summary>
    public virtual uint? Read(string scheme, string subgroup, string setting, bool ac)
    {
        var schemeId = Guid.Parse(scheme);
        var subgroupId = Guid.Parse(subgroup);
        var settingId = Guid.Parse(setting);
        var status = ac
            ? PowerReadACValueIndex(IntPtr.Zero, ref schemeId, ref subgroupId, ref settingId, out var value)
            : PowerReadDCValueIndex(IntPtr.Zero, ref schemeId, ref subgroupId, ref settingId, out value);
        return status == 0 ? value : null;
    }

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid subgroup, ref Guid setting, out uint value);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerReadDCValueIndex(IntPtr root, ref Guid scheme, ref Guid subgroup, ref Guid setting, out uint value);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr LocalFree(IntPtr memory);
}
