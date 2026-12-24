using System.ComponentModel;
using System.Runtime.InteropServices;
using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Infrastructure.Processes;
using Atom.Toolbox.Infrastructure.Registry;

namespace Atom.Toolbox.Infrastructure.Fixes;

/// <summary>
/// Repairs for Windows subsystems that fail outside the normal tweak catalog.
/// Each operation is explicit, bounded by a timeout, and reports a short result
/// the UI can show without hiding the underlying error text in logs.
/// </summary>
public sealed class SystemFixService(
    RegistryStore registry,
    ServiceHost services,
    IProcessRunner processes,
    IEnvironmentService environment) : ISystemFixService
{
    private const string GraphicsPath = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";

    public async Task<FixResult> RepairDisplayAsync(CancellationToken cancellationToken = default)
    {
        var notes = new List<string>();
        foreach (var key in new[] { "Configuration", "Connectivity", "ScaleFactors" })
        {
            try
            {
                registry.DeleteKeyTree("HKLM", GraphicsPath + @"\" + key);
            }
            catch (Exception ex)
            {
                notes.Add(key + ": " + ex.Message);
            }
        }

        try
        {
            // 0.2.7 and older wrote this value here without a way back. Windows itself never has it here.
            registry.DeleteValue("HKLM", GraphicsPath, "DisableDynamicPstate");
        }
        catch (Exception ex)
        {
            notes.Add("Graphics setting: " + ex.Message);
        }

        try
        {
            // Start waits up to 20 s for the service; keep that off the UI thread.
            await Task.Run(() =>
            {
                services.SetStartup("DispBrokerDesktopSvc", "automatic");
                services.Start("DispBrokerDesktopSvc");
            }, cancellationToken).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            notes.Add("Display broker: " + ex.Message);
        }

        var (saved, total) = PersistCurrentDisplayModes();
        return DisplayResult(saved, total, notes);
    }

    internal static FixResult DisplayResult(int saved, int total, List<string> notes)
    {
        if (saved < total || total == 0)
        {
            notes.Insert(0, total == 0
                ? "Could not read an active display mode"
                : $"Windows saved the current mode for only {saved} of {total} displays");
        }
        return notes.Count == 0
            ? FixResult.Success($"Saved the current mode for {saved} display{(saved == 1 ? "" : "s")}. Restart if Windows still drops to 60 Hz.")
            : FixResult.Fail(string.Join(". ", notes));
    }

    /// <summary>The final PowerShell for every script-based repair. The self-test parses each one.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Scripts = new Dictionary<string, string>
    {
        ["search"] = WithChecks(SearchScript, running: ["WSearch"]),
        ["bluetooth"] = WithChecks(BluetoothScript, running: ["bthserv"]),
        ["nvidia"] = WithChecks(NvidiaScript, running: ["NVDisplay.ContainerLocalSystem"],
            extra: "if (-not (Get-Service -Name '*NVDisplay*' -ErrorAction SilentlyContinue)) { $problems += 'No NVIDIA display service was found' }"),
        ["network"] = WithChecks(NetworkScript, running: ["Dhcp", "Dnscache"],
            extra: "if ($winsock -ne 0) { $problems += 'Winsock was not reset' }; if ($firewall -ne 0) { $problems += 'the firewall was not reset' }"),
        ["pagefile"] = PageFileScript,
        ["windowsupdate"] = WithChecks(WindowsUpdateScript, notDisabled: ["wuauserv", "bits", "cryptsvc", "UsoSvc"]),
        ["wmi"] = WithChecks(WmiScript, running: ["Winmgmt"],
            extra: "& winmgmt.exe /verifyrepository | Out-Null; if ($LASTEXITCODE -ne 0) { $problems += 'the WMI repository is still inconsistent' }"),
        ["store"] = WithChecks(StoreScript, notDisabled: ["AppXSvc", "ClipSVC", "InstallService", "dosvc"]),
        ["audio"] = WithChecks(AudioScript, running: ["AudioEndpointBuilder", "Audiosrv"]),
        ["print"] = WithChecks(PrintScript, running: ["Spooler"]),
        ["shell"] = WithChecks(ShellScript, running: ["FontCache"]),
        ["security"] = WithChecks(SecurityScript, running: ["wscsvc"],
            extra: "$mpState = Get-MpComputerStatus -ErrorAction SilentlyContinue; if (-not $mpState.RealTimeProtectionEnabled) { $problems += 'Defender real-time protection is still off (normal when another antivirus is active)' }"),
        ["time"] = WithChecks(TimeScript, running: ["W32Time"]),
        ["devices"] = WithChecks(DevicesScript, running: ["PlugPlay"],
            extra: "$left = @(Get-PnpDevice -PresentOnly -Status Error -ErrorAction SilentlyContinue).Count; if ($left -gt 0) { $problems += \"$left device(s) still report an error; they may need a driver\" }"),
        ["gaming"] = WithChecks(GamingScript, notDisabled: ["XblAuthManager", "XblGameSave", "XboxNetApiSvc", "GamingServices"])
    };

    public async Task<FixResult> RepairSearchAsync(CancellationToken cancellationToken = default)
    {
        await DeleteUserCachesAsync(["SearchHost", "SearchApp", "SearchUI"],
            (@"Packages\MicrosoftWindows.Client.CBS_cw5n1h2txyewy\LocalState\Search", "*"),
            (@"Packages\Microsoft.Windows.Search_cw5n1h2txyewy\LocalState", "*")).ConfigureAwait(false);
        return await RunScriptAsync(Scripts["search"], "Windows Search is running again. The index rebuilds in the background.", cancellationToken, restartExplorer: true)
            .ConfigureAwait(false);
    }

    public Task<FixResult> RepairBluetoothAsync(CancellationToken cancellationToken = default) =>
        RunScriptAsync(Scripts["bluetooth"], "The Bluetooth service is running. Restart if the radio is still missing.", cancellationToken);

    public Task<FixResult> RepairNvidiaAsync(CancellationToken cancellationToken = default) =>
        RunScriptAsync(Scripts["nvidia"], "The NVIDIA display service is running. Open the NVIDIA Control Panel to check it.", cancellationToken);

    public Task<FixResult> ResetNetworkAsync(CancellationToken cancellationToken = default) =>
        RunScriptAsync(Scripts["network"], "Network and firewall reset. Restart Windows. Enter your own fixed IP address or DNS servers again if you used them.", cancellationToken);

    public Task<FixResult> EnablePageFileAsync(CancellationToken cancellationToken = default) =>
        RunScriptAsync(Scripts["pagefile"], "Automatic managed page file enabled. Restart Windows.", cancellationToken);

    public Task<FixResult> OpenMicrophoneAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            registry.DeleteValue("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessMicrophone");
            registry.DeleteValue("HKCU", @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessMicrophone");
            environment.OpenShortcut("ms-settings:privacy-microphone");
            return Task.FromResult(FixResult.Success("Microphone policy cleared. Turn on access in the Settings page that opened."));
        }
        catch (Exception ex)
        {
            return Task.FromResult(FixResult.Fail(ex.Message));
        }
    }

    public Task<FixResult> RepairWindowsUpdateAsync(CancellationToken cancellationToken = default) =>
        RunScriptAsync(Scripts["windowsupdate"], "Windows Update was reset and its services are enabled. Check for updates again.", cancellationToken);

    public Task<FixResult> RepairWmiAsync(CancellationToken cancellationToken = default) =>
        RunScriptAsync(Scripts["wmi"], "The WMI repository is consistent and its service is running.", cancellationToken);

    public async Task<FixResult> RepairStoreAsync(CancellationToken cancellationToken = default)
    {
        await DeleteUserCachesAsync(["WinStore.App"],
            (@"Packages\Microsoft.WindowsStore_8wekyb3d8bbwe\LocalCache", "*"),
            (@"Packages\Microsoft.WindowsStore_8wekyb3d8bbwe\AC\INetCache", "*")).ConfigureAwait(false);
        var result = await RunScriptAsync(Scripts["store"], "The Store services are enabled and its cache is cleared. Open the Store to check it.", cancellationToken)
            .ConfigureAwait(false);
        if (result.Ok)
        {
            environment.OpenPath(Path.Combine(Environment.SystemDirectory, "WSReset.exe"));
        }
        return result;
    }

    public Task<FixResult> RepairAudioAsync(CancellationToken cancellationToken = default) =>
        RunScriptAsync(Scripts["audio"], "The Windows audio services were restarted and are running.", cancellationToken);

    public Task<FixResult> RepairPrintAsync(CancellationToken cancellationToken = default) =>
        RunScriptAsync(Scripts["print"], "The Print Spooler is running and the waiting print jobs were cleared.", cancellationToken);

    public async Task<FixResult> RepairShellAsync(CancellationToken cancellationToken = default)
    {
        await DeleteUserCachesAsync(["explorer"],
            (@"Microsoft\Windows\Explorer", "iconcache*"),
            (@"Microsoft\Windows\Explorer", "thumbcache*")).ConfigureAwait(false);
        return await RunScriptAsync(Scripts["shell"], "Explorer was restarted. Windows builds the icon and thumbnail caches again as you browse.", cancellationToken, restartExplorer: true)
            .ConfigureAwait(false);
    }

    public async Task<FixResult> RepairSecurityAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunScriptAsync(Scripts["security"], "Security Center is running and Defender real-time protection is on.", cancellationToken)
            .ConfigureAwait(false);
        environment.OpenShortcut("windowsdefender://");
        return result;
    }

    public Task<FixResult> RepairTimeAsync(CancellationToken cancellationToken = default) =>
        RunScriptAsync(Scripts["time"], "The clock was synchronized with a time server.", cancellationToken);

    public Task<FixResult> RepairDevicesAsync(CancellationToken cancellationToken = default) =>
        RunScriptAsync(Scripts["devices"], "Devices were scanned again. No connected device reports an error.", cancellationToken);

    public Task<FixResult> RepairGamingAsync(CancellationToken cancellationToken = default) =>
        RunScriptAsync(Scripts["gaming"], "The Xbox services are enabled again. Restart if a game still cannot sign in.", cancellationToken);

    /// <summary>
    /// Caches below %LOCALAPPDATA%, deleted with the user's own rights. Any program can turn a folder
    /// there into a link; the scripts of 0.2.7 would have deleted the link's target as administrator.
    /// Files in use are skipped.
    /// </summary>
    private Task DeleteUserCachesAsync(string[] end, params (string Folder, string Pattern)[] caches) => Task.Run(() =>
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        try
        {
            UserRights.Run(environment.IsElevated, () =>
            {
                foreach (var process in end.SelectMany(System.Diagnostics.Process.GetProcessesByName))
                {
                    using (process)
                    {
                        try
                        {
                            process.Kill();
                            process.WaitForExit(2000);
                        }
                        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                        {
                            // Already closed, or not the user's own.
                        }
                    }
                }
                foreach (var (folder, pattern) in caches)
                {
                    // Only whole cache folders are emptied with their subfolders.
                    Maintenance.CleanerService.DeleteContents(Path.Combine(local, folder), recursive: pattern == "*", pattern);
                }
                if (end.Contains("explorer"))
                {
                    File.Delete(Path.Combine(local, "IconCache.db")); // The icon cache of older Windows versions.
                }
            });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // The caches are only one part of the repair.
        }
    });

    /// <summary>
    /// Replaces the script's final <c>exit 0</c> with a check, so a repair reports failure when its
    /// main service is still not running or still disabled. A service that does not exist (custom
    /// Windows builds) is skipped, not counted as a failure. A service that is still starting gets
    /// 5 seconds.
    /// </summary>
    internal static string WithChecks(string script, string[]? running = null, string[]? notDisabled = null, string? extra = null)
    {
        var body = script.TrimEnd();
        if (body.EndsWith("exit 0", StringComparison.Ordinal))
        {
            body = body[..^"exit 0".Length].TrimEnd();
        }

        static string List(string[]? names) =>
            string.Join(",", (names ?? []).Select(n => "'" + n.Replace("'", "''") + "'"));

        return body + "\n" +
               "$problems = @()\n" +
               "foreach ($n in @(" + List(running) + ")) {\n" +
               "    $s = Get-Service -Name $n -ErrorAction SilentlyContinue\n" +
               "    if ($s) {\n" +
               "        for ($i = 0; $i -lt 10 -and $s.Status -ne 'Running'; $i++) { Start-Sleep -Milliseconds 500; $s.Refresh() }\n" +
               "        if ($s.Status -ne 'Running') { $problems += \"$n is $($s.Status)\" }\n" +
               "    }\n" +
               "}\n" +
               "foreach ($n in @(" + List(notDisabled) + ")) {\n" +
               "    $s = Get-Service -Name $n -ErrorAction SilentlyContinue\n" +
               "    if ($s -and $s.StartType -eq 'Disabled') { $problems += \"$n is disabled\" }\n" +
               "}\n" +
               (extra is null ? "" : extra + "\n") +
               "if ($problems.Count -gt 0) { Write-Output ('Not fixed: ' + ($problems -join '; ')); exit 1 }\n" +
               "exit 0\n";
    }

    public async Task<FixResult> RepairComponentStoreAsync(CancellationToken cancellationToken = default)
    {
        var dism = await processes.RunAsync(new ProcessRequest(
            "dism.exe",
            new[] { "/Online", "/Cleanup-Image", "/RestoreHealth", "/NoRestart" },
            Timeout: TimeSpan.FromMinutes(25)), cancellationToken).ConfigureAwait(false);
        if (dism.TimedOut)
        {
            return FixResult.Fail("DISM timed out. Restart Windows and run the component repair again.");
        }
        if (!dism.Ok && dism.ExitCode != 3010)
        {
            return FixResult.Fail(Clip("DISM failed: " + dism.Combined));
        }

        var sfc = await processes.RunAsync(new ProcessRequest(
            "sfc.exe",
            new[] { "/scannow" },
            Timeout: TimeSpan.FromMinutes(20)), cancellationToken).ConfigureAwait(false);
        if (sfc.TimedOut)
        {
            return FixResult.Fail("DISM completed but SFC timed out. Restart and run SFC again.");
        }
        if (!sfc.Ok)
        {
            return FixResult.Fail(Clip("SFC failed: " + sfc.Combined));
        }

        return FixResult.Success("DISM and SFC finished without an error code. Restart Windows. Details: C:\\Windows\\Logs\\CBS\\CBS.log");
    }

    private async Task<FixResult> RunScriptAsync(string script, string success, CancellationToken cancellationToken, bool restartExplorer = false)
    {
        var result = await processes.RunAsync(
            PowerShell.Command(script, TimeSpan.FromMinutes(5)), cancellationToken).ConfigureAwait(false);
        if (restartExplorer)
        {
            // Not from the script: Explorer would inherit the script's fixed variables and pass them to every program.
            environment.RestartExplorer();
        }

        if (result.TimedOut)
        {
            return FixResult.Fail("The repair timed out. Restart Windows and try again.");
        }

        if (!result.Ok)
        {
            var detail = result.Combined;
            if (detail.Length > 220)
            {
                detail = detail[..220] + "...";
            }
            return FixResult.Fail(detail.Length == 0 ? "The repair command failed." : detail);
        }

        return FixResult.Success(success);
    }

    private static string Clip(string text)
    {
        text = text.Trim();
        return text.Length <= 220 ? text : text[..220] + "...";
    }

    private static (int Saved, int Total) PersistCurrentDisplayModes()
    {
        var saved = 0;
        var total = 0;
        for (uint index = 0; ; index++)
        {
            var device = new DisplayDevice { cb = Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevices(null, index, ref device, 0))
            {
                break;
            }

            if ((device.StateFlags & 0x1) == 0)
            {
                continue;
            }

            var mode = new DevMode { dmSize = (short)Marshal.SizeOf<DevMode>() };
            total++;
            if (!EnumDisplaySettings(device.DeviceName, -1, ref mode))
            {
                continue;
            }

            // Passing the current mode back with CDS_UPDATEREGISTRY persists the
            // refresh rate Windows is using instead of hard-coding a monitor mode.
            // 0 = saved, 1 = saved and Windows wants a restart.
            if (ChangeDisplaySettingsEx(device.DeviceName, ref mode, IntPtr.Zero, 0x1, IntPtr.Zero) is 0 or 1)
            {
                saved++;
            }
        }

        return (saved, total);
    }

    // The Microsoft "reset Windows Update components" procedure: stop the stack and wait for it,
    // rename (not delete) the caches so locked files cannot stop the reset, clear the BITS queue,
    // restore the default service permissions and start types, reset the WinHTTP proxy, re-enable
    // the update tasks and trigger a new scan.
    private const string WindowsUpdateScript = """
        $ErrorActionPreference = 'SilentlyContinue'
        $stack = @('wuauserv','bits','cryptsvc','msiserver','UsoSvc','dosvc','TrustedInstaller')
        foreach ($name in $stack) { Stop-Service -Name $name -Force -NoWait }
        foreach ($name in $stack) {
            $s = Get-Service -Name $name
            for ($i = 0; $s -and $i -lt 40 -and $s.Status -ne 'Stopped'; $i++) { Start-Sleep -Milliseconds 500; $s.Refresh() }
        }
        Get-Process -Name wuauclt,usoclient,MoUsoCoreWorker -ErrorAction SilentlyContinue | Stop-Process -Force
        foreach ($dir in @("$env:windir\SoftwareDistribution", "$env:windir\System32\catroot2")) {
            if (Test-Path -LiteralPath "$dir.atom.bak") { Remove-Item -LiteralPath "$dir.atom.bak" -Recurse -Force }
            if (Test-Path -LiteralPath $dir) {
                Rename-Item -LiteralPath $dir -NewName ((Split-Path $dir -Leaf) + '.atom.bak') -Force
                if (Test-Path -LiteralPath $dir) { Remove-Item -Path "$dir\*" -Recurse -Force }
            }
        }
        Remove-Item -Path "$env:ALLUSERSPROFILE\Application Data\Microsoft\Network\Downloader\qmgr*.dat" -Force
        Remove-Item -Path "$env:ALLUSERSPROFILE\Microsoft\Network\Downloader\qmgr*.dat" -Force
        & sc.exe sdset bits 'D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;AU)(A;;CCLCSWRPWPDTLOCRRC;;;PU)' | Out-Null
        & sc.exe sdset wuauserv 'D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;AU)(A;;CCLCSWRPWPDTLOCRRC;;;PU)' | Out-Null
        Remove-Item -LiteralPath 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate' -Recurse -Force
        Remove-Item -LiteralPath 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization' -Recurse -Force
        # Windows defaults: 2 = automatic, 3 = manual. Written to the registry because some of these
        # services refuse Set-Service even for administrators.
        $defaults = @{ wuauserv = 3; bits = 3; cryptsvc = 2; msiserver = 3; UsoSvc = 2; dosvc = 2; WaaSMedicSvc = 3; TrustedInstaller = 3 }
        foreach ($name in $defaults.Keys) {
            $key = 'HKLM:\SYSTEM\CurrentControlSet\Services\' + $name
            if (Test-Path -LiteralPath $key) { Set-ItemProperty -LiteralPath $key -Name Start -Value $defaults[$name] -Type DWord }
        }
        & netsh.exe winhttp reset proxy | Out-Null
        foreach ($dll in @('atl.dll','urlmon.dll','mshtml.dll','jscript.dll','vbscript.dll','msxml3.dll','msxml6.dll','wuapi.dll','wuaueng.dll','wups.dll','wups2.dll','qmgr.dll','qmgrprxy.dll','wucltux.dll','wuwebv.dll')) {
            $path = Join-Path "$env:windir\System32" $dll
            if (Test-Path -LiteralPath $path) { & regsvr32.exe /s $path }
        }
        Get-ScheduledTask -TaskPath '\Microsoft\Windows\WindowsUpdate\' -ErrorAction SilentlyContinue | Enable-ScheduledTask | Out-Null
        Get-ScheduledTask -TaskPath '\Microsoft\Windows\UpdateOrchestrator\' -ErrorAction SilentlyContinue | Enable-ScheduledTask | Out-Null
        foreach ($name in @('cryptsvc','bits','wuauserv','UsoSvc','dosvc')) { Start-Service -Name $name }
        if (Test-Path -LiteralPath "$env:windir\System32\UsoClient.exe") { Start-Process -FilePath "$env:windir\System32\UsoClient.exe" -ArgumentList 'StartScan' -WindowStyle Hidden }
        else { & wuauclt.exe /resetauthorization /detectnow }
        exit 0
        """;

    private const string WmiScript = """
        $ErrorActionPreference = 'SilentlyContinue'
        & winmgmt.exe /verifyrepository | Out-Null
        if ($LASTEXITCODE -ne 0) {
            & winmgmt.exe /salvagerepository | Out-Null
        }
        Set-Service -Name Winmgmt -StartupType Automatic
        Restart-Service -Name Winmgmt -Force
        & winmgmt.exe /resyncperf | Out-Null
        & lodctr.exe /R | Out-Null
        exit 0
        """;

    // Store downloads need Delivery Optimization, BITS and Windows Update as well as the AppX
    // services; debloat scripts often disable those, so they are restored to their defaults.
    private const string StoreScript = """
        $ErrorActionPreference = 'SilentlyContinue'
        $defaults = @{ AppXSvc = 3; ClipSVC = 3; InstallService = 3; LicenseManager = 3; TokenBroker = 3; dosvc = 2; bits = 3; wuauserv = 3; StorSvc = 3 }
        foreach ($name in $defaults.Keys) {
            $key = 'HKLM:\SYSTEM\CurrentControlSet\Services\' + $name
            if ((Test-Path -LiteralPath $key) -and (Get-ItemProperty -LiteralPath $key).Start -eq 4) {
                Set-ItemProperty -LiteralPath $key -Name Start -Value $defaults[$name] -Type DWord
            }
        }
        foreach ($name in @('AppXSvc','ClipSVC','InstallService','LicenseManager','TokenBroker','dosvc','bits')) { Start-Service -Name $name }
        foreach ($name in @('RemoveWindowsStore','DisableStoreApps','RequirePrivateStoreOnly','AutoDownload')) {
            Remove-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Policies\Microsoft\WindowsStore' -Name $name -Force
            Remove-ItemProperty -LiteralPath 'HKCU:\SOFTWARE\Policies\Microsoft\WindowsStore' -Name $name -Force
        }
        foreach ($pkg in @('Microsoft.WindowsStore','Microsoft.StorePurchaseApp','Microsoft.DesktopAppInstaller','Microsoft.Services.Store.Engagement')) {
            Get-AppxPackage -AllUsers -Name $pkg | ForEach-Object {
                Add-AppxPackage -DisableDevelopmentMode -Register (Join-Path $_.InstallLocation 'AppXManifest.xml') -ErrorAction SilentlyContinue
            }
        }
        if (Get-Command Reset-AppxPackage -ErrorAction SilentlyContinue) {
            Get-AppxPackage -Name Microsoft.WindowsStore | Reset-AppxPackage
        }
        # -i reinstalls the Store when it is missing (Windows 11). The app starts plain wsreset, which clears the
        # cache, through Explorer: it looks up what to open in the user's part of the registry.
        if (-not (Get-AppxPackage -AllUsers -Name Microsoft.WindowsStore)) { Start-Process wsreset.exe -ArgumentList '-i' }
        exit 0
        """;

    // A stuck audio graph needs a real restart (Audiosrv depends on AudioEndpointBuilder), not
    // only a start. Vendor services are restarted after the Windows ones.
    private const string AudioScript = """
        $ErrorActionPreference = 'SilentlyContinue'
        foreach ($name in @('AudioEndpointBuilder','Audiosrv','MMCSS')) {
            $key = 'HKLM:\SYSTEM\CurrentControlSet\Services\' + $name
            if (Test-Path -LiteralPath $key) { Set-ItemProperty -LiteralPath $key -Name Start -Value 2 -Type DWord }
        }
        Get-Process -Name audiodg -ErrorAction SilentlyContinue | Stop-Process -Force
        Stop-Service -Name Audiosrv -Force
        Restart-Service -Name AudioEndpointBuilder -Force
        Start-Service -Name AudioEndpointBuilder
        Start-Service -Name Audiosrv
        Get-PnpDevice -Class AudioEndpoint -Status Error | Enable-PnpDevice -Confirm:$false
        Get-PnpDevice -Class Media -Status Error | Enable-PnpDevice -Confirm:$false
        Get-PnpDevice -Class AudioProcessingObject -Status Error | Enable-PnpDevice -Confirm:$false
        Get-Service -Name RtkAudUService,RTKAudioService,'Realtek Audio Universal Service',NahimicService,WavesSysSvc,'Dolby DAX API Service' -ErrorAction SilentlyContinue |
            Where-Object { $_.StartType -ne 'Disabled' } | Restart-Service -Force
        & pnputil.exe /scan-devices | Out-Null
        exit 0
        """;

    private const string PrintScript = """
        $ErrorActionPreference = 'SilentlyContinue'
        Set-Service -Name Spooler -StartupType Automatic
        Start-Service -Name Spooler
        Stop-Service -Name Spooler -Force
        Remove-Item -Path "$env:windir\System32\spool\PRINTERS\*" -Recurse -Force
        Start-Service -Name Spooler
        Get-PnpDevice -Class Printer -Status Error | Enable-PnpDevice -Confirm:$false
        & pnputil.exe /scan-devices | Out-Null
        exit 0
        """;

    private const string ShellScript = """
        $ErrorActionPreference = 'SilentlyContinue'
        Stop-Service -Name FontCache -Force
        Remove-Item -Path "$env:windir\ServiceProfiles\LocalService\AppData\Local\FontCache\*" -Recurse -Force
        Start-Service -Name FontCache
        foreach ($pkg in @('Microsoft.Windows.ShellExperienceHost','Microsoft.Windows.StartMenuExperienceHost')) {
            Get-AppxPackage -AllUsers -Name $pkg | ForEach-Object {
                Add-AppxPackage -DisableDevelopmentMode -Register (Join-Path $_.InstallLocation 'AppXManifest.xml') -ErrorAction SilentlyContinue
            }
        }
        & ie4uinit.exe -show
        exit 0
        """;

    private const string SecurityScript = """
        $ErrorActionPreference = 'SilentlyContinue'
        foreach ($name in @('WinDefend','SecurityHealthService','wscsvc','MDCoreSvc')) {
            Set-Service -Name $name -StartupType Automatic
            Start-Service -Name $name
        }
        $policy = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows Defender'
        foreach ($name in @('DisableAntiSpyware','DisableAntiVirus','DisableRoutinelyTakingAction','ServiceKeepAlive')) {
            Remove-ItemProperty -LiteralPath $policy -Name $name -Force
        }
        foreach ($name in @('DisableRealtimeMonitoring','DisableBehaviorMonitoring','DisableOnAccessProtection','DisableScanOnRealtimeEnable','DisableIOAVProtection')) {
            Remove-ItemProperty -LiteralPath "$policy\Real-Time Protection" -Name $name -Force
        }
        Remove-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Policies\Microsoft\Windows Defender Security Center\Systray' -Name HideSystray -Force
        Set-MpPreference -DisableRealtimeMonitoring $false -DisableBehaviorMonitoring $false -DisableIOAVProtection $false
        # The Security app is Microsoft.Windows.SecHealthUI on Windows 10/11 (0.2.7 looked for the wrong name).
        Get-AppxPackage -AllUsers | Where-Object { $_.Name -in @('Microsoft.Windows.SecHealthUI','Microsoft.SecHealthUI') } | ForEach-Object {
            Add-AppxPackage -DisableDevelopmentMode -Register (Join-Path $_.InstallLocation 'AppXManifest.xml') -ErrorAction SilentlyContinue
        }
        $mp = "$env:ProgramFiles\Windows Defender\MpCmdRun.exe"
        if (Test-Path -LiteralPath $mp) { Start-Process -FilePath $mp -ArgumentList '-SignatureUpdate' -WindowStyle Hidden }
        exit 0
        """;

    private const string TimeScript = """
        $ErrorActionPreference = 'SilentlyContinue'
        $peers = 'time.windows.com,0x9 time.cloudflare.com,0x9 pool.ntp.org,0x9'
        Set-Service -Name W32Time -StartupType Automatic
        Start-Service -Name W32Time
        & w32tm.exe /config /manualpeerlist:$peers /syncfromflags:manual /reliable:no /update | Out-Null
        & w32tm.exe /resync /force | Out-Null
        if ($LASTEXITCODE -ne 0) {
            # A broken W32Time configuration: re-register the service and try again.
            Stop-Service -Name W32Time -Force
            & w32tm.exe /unregister | Out-Null
            & w32tm.exe /register | Out-Null
            Set-Service -Name W32Time -StartupType Automatic
            Start-Service -Name W32Time
            & w32tm.exe /config /manualpeerlist:$peers /syncfromflags:manual /reliable:no /update | Out-Null
            Start-Sleep -Seconds 2
            & w32tm.exe /resync /force | Out-Null
            if ($LASTEXITCODE -ne 0) { Write-Output 'The clock could not reach a time server. Check the network and try again.'; exit 1 }
        }
        exit 0
        """;

    private const string DevicesScript = """
        $ErrorActionPreference = 'SilentlyContinue'
        & pnputil.exe /scan-devices | Out-Null
        Get-PnpDevice -PresentOnly -Status Error | Enable-PnpDevice -Confirm:$false
        foreach ($name in @('DeviceInstall','PlugPlay','DsmSvc','DeviceAssociationService')) {
            Set-Service -Name $name -StartupType Manual
            Start-Service -Name $name
        }
        exit 0
        """;

    private const string GamingScript = """
        $ErrorActionPreference = 'SilentlyContinue'
        foreach ($name in @('XblAuthManager','XblGameSave','XboxNetApiSvc','XboxGipSvc','GamingServices')) {
            Set-Service -Name $name -StartupType Manual
            Start-Service -Name $name
        }
        Get-AppxPackage -AllUsers Microsoft.GamingServices | ForEach-Object {
            Add-AppxPackage -DisableDevelopmentMode -Register (Join-Path $_.InstallLocation 'AppXManifest.xml') -ErrorAction SilentlyContinue
        }
        if (Get-Command Reset-AppxPackage -ErrorAction SilentlyContinue) {
            Get-AppxPackage Microsoft.GamingServices | Reset-AppxPackage
        }
        exit 0
        """;

    private const string SearchScript = """
        $ErrorActionPreference = 'SilentlyContinue'
        Remove-Item -LiteralPath 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Windows Search' -Recurse -Force
        Remove-Item -LiteralPath 'HKCU:\SOFTWARE\Policies\Microsoft\Windows\Windows Search' -Recurse -Force
        Set-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows Search' -Name 'SetupCompletedSuccessfully' -Value 0 -Type DWord
        Set-ItemProperty -LiteralPath 'HKCU:\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications' -Name 'GlobalUserDisabled' -Value 0 -Type DWord
        Remove-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\AppPrivacy' -Name 'LetAppsRunInBackground' -Force
        foreach ($exe in @('SearchHost.exe','SearchApp.exe','SearchUI.exe','SearchIndexer.exe','SearchProtocolHost.exe','SearchFilterHost.exe')) {
            Remove-Item -LiteralPath ('HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\' + $exe) -Recurse -Force
        }
        & sc.exe config WSearch start= delayed-auto | Out-Null
        Set-Service -Name CDPSvc -StartupType Automatic
        Enable-ScheduledTask -TaskName 'Windows Search' -TaskPath '\Microsoft\Windows\Windows Search\' | Out-Null
        Enable-ScheduledTask -TaskName 'MsCtfMonitor' -TaskPath '\Microsoft\Windows\TextServicesFramework\' | Out-Null
        Stop-Service -Name WSearch -Force
        Get-Process SearchHost,SearchApp,SearchUI,SearchIndexer -ErrorAction SilentlyContinue | Stop-Process -Force
        Remove-Item -LiteralPath "$env:ProgramData\Microsoft\Search\Data\Applications\Windows\Windows.edb" -Force
        Remove-Item -LiteralPath "$env:ProgramData\Microsoft\Search\Data\Applications\Windows\Windows.db" -Force
        icacls "$env:ProgramData\Microsoft\Search" /reset /T /C /Q | Out-Null
        foreach ($pkg in @('Microsoft.Windows.Search','MicrosoftWindows.Client.CBS','Microsoft.Windows.ShellExperienceHost')) {
            Get-AppxPackage -AllUsers -Name $pkg | ForEach-Object {
                Add-AppxPackage -DisableDevelopmentMode -Register (Join-Path $_.InstallLocation 'AppXManifest.xml') -ErrorAction SilentlyContinue
            }
        }
        Start-Service -Name CDPSvc
        Start-Service -Name WSearch
        exit 0
        """;

    private const string BluetoothScript = """
        $ErrorActionPreference = 'SilentlyContinue'
        # SENS, EventSystem and RpcSs are core services that run Automatic by default; this repair
        # no longer changes them (0.2.6 set SENS and EventSystem to Manual).
        $demand = @('bthserv','BthAvctpSvc','BTAGService','BluetoothUserService','DeviceAssociationService','DeviceInstall','DsmSvc','PlugPlay','RmSvc','NcbService','hidserv')
        foreach ($name in $demand) {
            Set-ItemProperty -LiteralPath ('HKLM:\SYSTEM\CurrentControlSet\Services\' + $name) -Name Start -Value 3 -Type DWord
            & sc.exe config $name start= demand | Out-Null
        }
        $automatic = @('bthserv','DeviceAssociationService','PlugPlay','RmSvc')
        foreach ($name in $automatic) {
            Set-ItemProperty -LiteralPath ('HKLM:\SYSTEM\CurrentControlSet\Services\' + $name) -Name Start -Value 2 -Type DWord
            & sc.exe config $name start= auto | Out-Null
        }
        $drivers = @('BTHPORT','BTHUSB','BthEnum','BthLEEnum','BthA2dp','BthHFEnum','BthMini','BthModem','BthPan','BthHFAud','RFCOMM','HidBth','Microsoft_Bluetooth_AvrcpTransport','ibtusb','rtkbtfilter','mtkbtfilter','bcbtums')
        foreach ($name in $drivers) {
            Set-ItemProperty -LiteralPath ('HKLM:\SYSTEM\CurrentControlSet\Services\' + $name) -Name Start -Value 3 -Type DWord
            & sc.exe config $name start= demand | Out-Null
        }
        Remove-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\System' -Name AllowBluetooth -Force
        Remove-Item -LiteralPath 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Wireless' -Recurse -Force
        Set-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters' -Name SystemRemoteAccessEnabled -Value 1 -Type DWord
        Set-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\RadioManagement\SystemRadioState' -Name '(default)' -Value 0 -Type DWord
        Set-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Services\BluetoothUserService' -Name Type -Value 96 -Type DWord
        Set-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Services\BluetoothUserService' -Name UserServiceFlags -Value 3 -Type DWord
        $patterns = @('*BTH*','*BLUETOOTH*','*VID_8087*','*VID_0BDA*','*VID_0CF3*','*VID_0A5C*','*VID_0E8D*','*VID_0A12*','*VID_13D3*','*VID_0489*')
        Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue | Where-Object {
            $dev = $_
            $dev.Class -eq 'Bluetooth' -or $dev.FriendlyName -like '*Bluetooth*' -or ($patterns | Where-Object { $dev.InstanceId -like $_ })
        } | ForEach-Object {
            & pnputil.exe /enable-device $_.InstanceId | Out-Null
            $path = 'HKLM:\SYSTEM\CurrentControlSet\Enum\' + $_.InstanceId + '\Device Parameters'
            if (Test-Path -LiteralPath $path) {
                Set-ItemProperty -LiteralPath $path -Name DeviceSelectiveSuspended -Value 0 -Type DWord
                Set-ItemProperty -LiteralPath $path -Name SelectiveSuspendEnabled -Value 0 -Type DWord
                Set-ItemProperty -LiteralPath $path -Name EnhancedPowerManagementEnabled -Value 0 -Type DWord
            }
        }
        & pnputil.exe /scan-devices | Out-Null
        Get-NetAdapter -IncludeHidden | Where-Object { $_.InterfaceDescription -like '*Bluetooth*' -or $_.Name -like '*Bluetooth*' } | Enable-NetAdapter -Confirm:$false | Out-Null
        foreach ($name in @('PlugPlay','DsmSvc','DeviceInstall','DeviceAssociationService','RmSvc','bthserv','BthAvctpSvc','BTAGService','hidserv')) {
            Start-Service -Name $name
        }
        Get-Service 'BluetoothUserService*' | Set-Service -StartupType Manual
        Get-Service 'BluetoothUserService*' | Start-Service
        exit 0
        """;

    private const string NvidiaScript = """
        $ErrorActionPreference = 'SilentlyContinue'
        $svc = Get-Service -Name 'NVDisplay.ContainerLocalSystem'
        if ($null -eq $svc) {
            $svc = Get-Service | Where-Object { $_.Name -like '*NVDisplay*' -or $_.DisplayName -like '*NVIDIA Display*' } | Select-Object -First 1
        }
        if ($null -ne $svc) {
            Set-Service -Name $svc.Name -StartupType Automatic
            Restart-Service -Name $svc.Name -Force
        }
        if (Get-Command Reset-AppxPackage -ErrorAction SilentlyContinue) {
            Get-AppxPackage *NVIDIACorp.NVIDIAControlPanel* | Reset-AppxPackage
        } else {
            Get-AppxPackage *NVIDIACorp.NVIDIAControlPanel* | ForEach-Object {
                Add-AppxPackage -DisableDevelopmentMode -Register (Join-Path $_.InstallLocation 'AppXManifest.xml') -ErrorAction SilentlyContinue
            }
        }
        $control = "$env:ProgramFiles\NVIDIA Corporation\Control Panel Client\nvcplui.exe"
        if (Test-Path -LiteralPath $control) {
            Start-Process -FilePath $control
        } else {
            $pkg = Get-AppxPackage *NVIDIACorp.NVIDIAControlPanel* | Select-Object -First 1
            if ($null -ne $pkg) {
                $exe = Join-Path $pkg.InstallLocation 'nvcplui.exe'
                if (Test-Path -LiteralPath $exe) { Start-Process -FilePath $exe }
            }
        }
        exit 0
        """;

    private const string NetworkScript = """
        $ErrorActionPreference = 'SilentlyContinue'
        Get-NetAdapter -IncludeHidden | Enable-NetAdapter -Confirm:$false | Out-Null
        Set-Service -Name WlanSvc -StartupType Automatic
        Start-Service -Name WlanSvc
        netsh wlan set autoconfig enabled=yes interface=* | Out-Null
        netsh winsock reset | Out-Null
        $winsock = $LASTEXITCODE
        netsh int ip reset | Out-Null
        netsh interface ipv4 reset | Out-Null
        netsh interface ipv6 reset | Out-Null
        netsh winhttp reset proxy | Out-Null
        netsh int tcp set global autotuninglevel=normal | Out-Null
        netsh int tcp set heuristics disabled | Out-Null
        Set-ItemProperty -LiteralPath 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings' -Name ProxyEnable -Value 0 -Type DWord
        foreach ($name in @('Dhcp','Dnscache','NlaSvc','netprofm','nsi')) {
            $key = 'HKLM:\SYSTEM\CurrentControlSet\Services\' + $name
            if ((Test-Path -LiteralPath $key) -and (Get-ItemProperty -LiteralPath $key).Start -eq 4) {
                Set-ItemProperty -LiteralPath $key -Name Start -Value 2 -Type DWord
            }
        }
        ipconfig /flushdns | Out-Null
        ipconfig /registerdns | Out-Null
        arp -d * 2>$null | Out-Null
        nbtstat -R 2>$null | Out-Null
        netsh advfirewall reset | Out-Null
        $firewall = $LASTEXITCODE
        Get-Service Dhcp,Dnscache,NlaSvc | Restart-Service -Force
        exit 0
        """;

    private const string PageFileScript = """
        $ErrorActionPreference = 'Stop'
        try {
            $computer = Get-CimInstance -ClassName Win32_ComputerSystem
            if (-not $computer.AutomaticManagedPagefile) {
                Set-CimInstance -InputObject $computer -Property @{ AutomaticManagedPagefile = $true }
            }
            if (-not (Get-CimInstance -ClassName Win32_ComputerSystem).AutomaticManagedPagefile) { throw 'Windows did not accept the setting.' }
            exit 0
        } catch {
            Write-Error $_
            exit 1
        }
        """;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice displayDevice, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DevMode devMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string? deviceName, ref DevMode devMode, IntPtr hwnd, uint flags, IntPtr lParam);
}
