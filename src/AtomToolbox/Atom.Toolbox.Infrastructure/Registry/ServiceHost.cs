using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Atom.Toolbox.Infrastructure.Registry;

/// <summary>
/// Service control through advapi32 rather than shelling out to sc.exe. This is the same
/// API Task Manager and services.msc use, so changes apply without a console round trip.
/// </summary>
public class ServiceHost
{
    public virtual void SetStartup(string serviceName, string startup)
    {
        using var handle = OpenService(serviceName, ServiceAccess.ChangeConfig);
        var startType = startup.ToLowerInvariant() switch
        {
            "disabled" => 4u,
            "manual" => 3u,
            "automatic" => 2u,
            "delayed" => 2u,
            "automatic-now" => 2u,
            _ => throw new ArgumentOutOfRangeException(nameof(startup), startup, "Unsupported service start mode.")
        };

        if (!ChangeServiceConfig(handle.DangerousGetHandle(), 0xFFFFFFFF, startType, 0xFFFFFFFF,
                null, null, IntPtr.Zero, null, null, null, null))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"Could not set the startup mode of '{serviceName}'.");
        }

        // "automatic" deliberately leaves the delayed-start flag as it is. Several Windows services
        // (for example WSearch) are "Automatic (Delayed)" by default, and reverting a tweak to
        // "automatic" must return them to that default rather than clear the flag.
        // "automatic-now" clears it: used only to put back a saved state that had no delay.
        if (startup.ToLowerInvariant() is "delayed" or "automatic-now")
        {
            var delayed = new ServiceDelayedAutoStart { Delayed = startup.Equals("delayed", StringComparison.OrdinalIgnoreCase) };
            if (!ChangeServiceConfig2(handle.DangerousGetHandle(), 3, ref delayed))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"Could not set delayed start for '{serviceName}'.");
            }
        }
    }

    /// <summary>Current SERVICE_STATUS state: 1 stopped, 2 start pending, 3 stop pending, 4 running.</summary>
    public virtual uint GetState(string serviceName)
    {
        using var handle = OpenService(serviceName, ServiceAccess.QueryStatus);
        if (!QueryServiceStatus(handle.DangerousGetHandle(), out var status))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"Could not query service '{serviceName}'.");
        }
        return status.CurrentState;
    }

    private const uint ServiceStopped = 1;
    private const uint ServiceRunning = 4;
    private const int ErrorServiceNotActive = 1062;
    private const int ErrorServiceAlreadyRunning = 1056;
    private static readonly TimeSpan StateTimeout = TimeSpan.FromSeconds(20);

    /// <summary>Sends SERVICE_CONTROL_STOP and waits up to 20 s for STOPPED. Already stopped is success.</summary>
    public virtual void Stop(string serviceName)
    {
        using var handle = OpenService(serviceName, ServiceAccess.Stop | ServiceAccess.QueryStatus);
        if (!ControlService(handle.DangerousGetHandle(), 1, out _))
        {
            var error = Marshal.GetLastWin32Error();
            if (error == ErrorServiceNotActive)
            {
                return;
            }
            throw new Win32Exception(error, $"Could not stop service '{serviceName}'.");
        }

        // Unchanged from 0.2.6: a slow stop is not reported as a failure.
        WaitForState(handle, serviceName, ServiceStopped, failOnTimeout: false);
    }

    /// <summary>
    /// Starts the service with StartService and waits up to 20 s for RUNNING. Already running is
    /// success. A service that stops again, or is still starting after 20 s, is reported as a
    /// failure. (0.2.6 sent ControlService with code 0, which Windows rejects, so start always failed.)
    /// </summary>
    public virtual void Start(string serviceName)
    {
        using var handle = OpenService(serviceName, ServiceAccess.Start | ServiceAccess.QueryStatus);
        if (!StartService(handle.DangerousGetHandle(), 0, null))
        {
            var error = Marshal.GetLastWin32Error();
            if (error == ErrorServiceAlreadyRunning)
            {
                return;
            }
            throw new Win32Exception(error, $"Could not start service '{serviceName}'.");
        }

        WaitForState(handle, serviceName, ServiceRunning, failOnTimeout: true);
    }

    private static void WaitForState(SafeServiceHandle handle, string serviceName, uint target, bool failOnTimeout)
    {
        var deadline = DateTime.UtcNow + StateTimeout;
        uint state = 0;
        while (DateTime.UtcNow < deadline)
        {
            if (!QueryServiceStatus(handle.DangerousGetHandle(), out var status))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"Could not query service '{serviceName}'.");
            }

            state = status.CurrentState;
            if (state == target)
            {
                return;
            }

            if (target == ServiceRunning && state == ServiceStopped)
            {
                throw new InvalidOperationException(
                    $"Service '{serviceName}' stopped right after starting (exit code {status.Win32ExitCode}).");
            }

            Thread.Sleep(150);
        }

        if (failOnTimeout)
        {
            throw new TimeoutException(
                $"Service '{serviceName}' did not reach the expected state within {StateTimeout.TotalSeconds:0} s (state {state}).");
        }
    }

    private static SafeServiceHandle OpenService(string name, ServiceAccess access)
    {
        var manager = OpenSCManager(null, null, 0x0001);
        if (manager.IsInvalid)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not open the service control manager.");
        }

        try
        {
            var service = OpenService(manager, name, access);
            if (service.IsInvalid)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"Could not open service '{name}'.");
            }
            return service;
        }
        finally
        {
            manager.Dispose();
        }
    }

    [Flags]
    private enum ServiceAccess : uint
    {
        QueryStatus = 0x0004,
        Stop = 0x0020,
        Start = 0x0010,
        ChangeConfig = 0x0002
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceDelayedAutoStart
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool Delayed;
    }

    private sealed class SafeServiceHandle : SafeHandle
    {
        public SafeServiceHandle() : base(IntPtr.Zero, true) { }
        public override bool IsInvalid => handle == IntPtr.Zero;
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeServiceHandle OpenSCManager(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "OpenServiceW")]
    private static extern SafeServiceHandle OpenService(SafeServiceHandle manager, string name, ServiceAccess access);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfig(
        IntPtr service, uint serviceType, uint startType, uint errorControl,
        string? binaryPath, string? loadOrderGroup, IntPtr tagId,
        string? dependencies, string? account, string? password, string? displayName);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfig2(IntPtr service, uint infoLevel, ref ServiceDelayedAutoStart info);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "StartServiceW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartService(IntPtr service, int argc, string[]? argv);

    [DllImport("advapi32.dll", SetLastError = true, EntryPoint = "ControlService")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ControlService(IntPtr service, uint control, out ServiceStatus status);

    [DllImport("advapi32.dll", SetLastError = true, EntryPoint = "QueryServiceStatus")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatus(IntPtr service, out ServiceStatus status);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);
}
