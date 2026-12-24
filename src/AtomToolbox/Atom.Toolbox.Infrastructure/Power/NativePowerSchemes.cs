using System.Runtime.InteropServices;
using Atom.Toolbox.Domain.Power;

namespace Atom.Toolbox.Infrastructure.Power;

/// <summary>
/// Lists power schemes through powrprof.dll. Names come back as UTF-16 in the display
/// language, so they are correct on every Windows language (powercfg's redirected console
/// output is not). Returns null when the API is unavailable, and the caller falls back to powercfg.
/// </summary>
internal static class NativePowerSchemes
{
    private const uint AccessScheme = 16;
    private const uint ErrorNoMoreItems = 259;

    public static IReadOnlyList<PowerPlan>? TryList()
    {
        try
        {
            string? active = null;
            if (PowerGetActiveScheme(IntPtr.Zero, out var activePtr) == 0 && activePtr != IntPtr.Zero)
            {
                active = Marshal.PtrToStructure<Guid>(activePtr).ToString("D");
                LocalFree(activePtr);
            }

            var plans = new List<PowerPlan>();
            for (uint index = 0; index < 256; index++)
            {
                var guid = Guid.Empty;
                var size = (uint)Marshal.SizeOf<Guid>();
                var status = PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, AccessScheme, index, ref guid, ref size);
                if (status == ErrorNoMoreItems)
                {
                    break;
                }
                if (status != 0)
                {
                    return null;
                }

                var id = guid.ToString("D");
                plans.Add(new PowerPlan(id, ReadName(guid) ?? id, string.Equals(id, active, StringComparison.OrdinalIgnoreCase)));
            }
            return plans;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return null;
        }
    }

    private static string? ReadName(Guid scheme)
    {
        uint size = 0;
        if (PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, null, ref size) != 0 || size == 0)
        {
            return null;
        }
        var buffer = new byte[size];
        if (PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, buffer, ref size) != 0)
        {
            return null;
        }
        var name = System.Text.Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0').Trim();
        return name.Length == 0 ? null : name;
    }

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerEnumerate(
        IntPtr rootPowerKey, IntPtr schemeGuid, IntPtr subGroupOfPowerSettingsGuid,
        uint accessFlags, uint index, ref Guid buffer, ref uint bufferSize);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerReadFriendlyName(
        IntPtr rootPowerKey, ref Guid schemeGuid, IntPtr subGroupOfPowerSettingsGuid, IntPtr powerSettingGuid,
        byte[]? buffer, ref uint bufferSize);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr LocalFree(IntPtr memory);
}
