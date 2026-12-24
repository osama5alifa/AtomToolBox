using System.Windows;
using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Desktop.ViewModels.Items;

namespace Atom.Toolbox.Desktop.ViewModels.Pages;

public sealed class FixesViewModel : PageViewModel
{
    private readonly ISystemFixService _fixes;

    public FixesViewModel(ISystemFixService fixes, IEnvironmentService environment, Action<string, string?> toast)
    {
        _fixes = fixes;
        Title = "FIXES & REPAIRS";
        CountText = "(18)";
        Intro = "Advanced repairs for custom Windows builds and broken system components. Read each card before running it; some repairs restart Explorer, reset networking, remove cached data or require a reboot.";
        ShowAdminWarning = true;
        HasConsole = false;

        Sections.Add(new PageSectionViewModel
        {
            IsCard = true,
            Title = "DISPLAY & GRAPHICS",
            Items =
            [
                new ActionRowViewModel(
                    "DISPLAY REFRESH RESET",
                    "Deletes the saved monitor configuration, saves the current refresh rate of every active display again and restores the display broker. Use this when Windows keeps falling back to 60 Hz.",
                    "RUN FIX",
                    () => ConfirmThen("DISPLAY REFRESH RESET",
                        "This deletes the saved arrangement, scaling and modes of all monitors, then saves the current mode again.\nYou may have to arrange and scale your monitors again after a restart. It cannot be undone.\n\nContinue?",
                        _fixes.RepairDisplayAsync)),
                new ActionRowViewModel(
                    "NVIDIA CONTROL PANEL",
                    "Restarts NVIDIA display services and re-registers the NVIDIA Control Panel package. Useful when the panel does not open or its Store package is broken.",
                    "RUN FIX",
                    () => ConfirmThen("NVIDIA CONTROL PANEL",
                        "This restarts NVIDIA services and refreshes the Control Panel package.\n\nContinue?",
                        _fixes.RepairNvidiaAsync))
            ]
        });

        Sections.Add(new PageSectionViewModel
        {
            IsCard = true,
            Title = "CORE WINDOWS",
            Items =
            [
                new ActionRowViewModel(
                    "WINDOWS UPDATE",
                    "Full Windows Update component reset: stops the update stack, renames the SoftwareDistribution and catroot2 caches, clears the BITS queue, restores service permissions and default start types, resets the WinHTTP proxy, clears update policy blocks, re-registers the update libraries and starts a new scan.",
                    "RESET UPDATE",
                    () => ConfirmThen("WINDOWS UPDATE",
                        "This resets every Windows Update component, clears the downloaded update cache, resets the system proxy (WinHTTP) and removes update policies (including WSUS settings and update blocks you set).\nWindows Update is switched on again if it was off.\n\nContinue?",
                        _fixes.RepairWindowsUpdateAsync)),
                new ActionRowViewModel(
                    "COMPONENT STORE / SFC",
                    "Runs DISM RestoreHealth followed by System File Checker. Use this for corrupted system files, failed updates or a damaged component store. This can take 15–30 minutes.",
                    "RUN REPAIR",
                    () => ConfirmThen("COMPONENT STORE / SFC",
                        "This can take 15–30 minutes and uses significant disk and CPU time.\n\nContinue?",
                        _fixes.RepairComponentStoreAsync)),
                new ActionRowViewModel(
                    "WMI REPOSITORY",
                    "Verifies the WMI repository, salvages it if it is inconsistent, restarts the WMI service and rebuilds the performance counters. Fixes many broken Settings, Task Manager and installer errors.",
                    "RUN FIX",
                    () => ConfirmThen("WMI REPOSITORY",
                        "This checks and may salvage the WMI repository, then restarts the WMI service.\n\nContinue?",
                        _fixes.RepairWmiAsync)),
                new ActionRowViewModel(
                    "WINDOWS SECURITY",
                    "Starts Defender, Security Center and related services, removes anti-malware and real-time protection policy blocks, re-enables real-time, behaviour and download scanning, re-registers the Windows Security app and updates the definitions.",
                    "RUN FIX",
                    () => ConfirmThen("WINDOWS SECURITY",
                        "This removes Defender policies that switch protection off, and switches real-time, behaviour and download scanning on again.\n\nContinue?",
                        _fixes.RepairSecurityAsync))
            ]
        });

        Sections.Add(new PageSectionViewModel
        {
            IsCard = true,
            Title = "WINDOWS & DEVICES",
            Items =
            [
                new ActionRowViewModel(
                    "WINDOWS SEARCH",
                    "Removes search policies and blocks on the search programs, allows background apps, rebuilds the index, repairs the Search packages and restarts Windows Search and Explorer.",
                    "RUN FIX",
                    () => ConfirmThen("WINDOWS SEARCH",
                        "This deletes the search index and all Windows Search policies, allows apps to run in the background again, and restarts Explorer and Windows Search.\nThe index will rebuild in the background.\n\nContinue?",
                        _fixes.RepairSearchAsync)),
                new ActionRowViewModel(
                    "BLUETOOTH",
                    "Restores Bluetooth services and drivers, clears Bluetooth and wireless policies, re-enables Bluetooth devices and turns their USB power saving off. Restart if the adapter or radio is still missing.",
                    "RUN FIX",
                    () => ConfirmThen("BLUETOOTH",
                        "This sets the Bluetooth services and drivers to their start types again, removes Bluetooth and wireless policies, enables Bluetooth devices and other USB devices of the same chip makers, and turns their USB power saving off.\n\nContinue?",
                        _fixes.RepairBluetoothAsync)),
                new ActionRowViewModel(
                    "MICROPHONE ACCESS",
                    "Clears microphone policy blocks and opens the Windows privacy page. Turn on Microphone Access and app access there. No reboot is needed.",
                    "OPEN SETTINGS",
                    () => ConfirmThen("MICROPHONE ACCESS",
                        "This removes the policy that blocks the microphone for apps, then opens the Windows privacy page.\n\nContinue?",
                        _fixes.OpenMicrophoneAsync)),
                new ActionRowViewModel(
                    "DEVICE RESCAN",
                    "Rescans Plug and Play, re-enables every device reporting an error and starts the device installation services. Useful after driver cleanup or a stripped custom image.",
                    "RESCAN",
                    () => ConfirmThen("DEVICE RESCAN",
                        "This rescans all devices and re-enables devices marked with an error.\n\nContinue?",
                        _fixes.RepairDevicesAsync)),
                new ActionRowViewModel(
                    "TIME SYNC",
                    "Restarts Windows Time, sets reliable time servers and forces a resynchronization. If that fails it re-registers the time service and tries again. Fixes broken certificates, sign-ins and update checks caused by clock drift.",
                    "SYNC",
                    () => ConfirmThen("TIME SYNC",
                        "This sets the time servers to time.windows.com, time.cloudflare.com and pool.ntp.org instead of the ones used now, and synchronizes the clock.\nOn a company PC the clock then no longer follows the company's server.\n\nContinue?",
                        _fixes.RepairTimeAsync))
            ]
        });

        Sections.Add(new PageSectionViewModel
        {
            IsCard = true,
            Title = "APPS, SHELL & MEDIA",
            Items =
            [
                new ActionRowViewModel(
                    "MICROSOFT STORE",
                    "Restores the Store, AppX, licensing and Delivery Optimization services, removes Store block policies, clears the Store cache, re-registers the Store, purchase and App Installer packages and reinstalls the Store if it is missing. Fixes pages that will not load and downloads that never start.",
                    "RUN FIX",
                    () => ConfirmThen("MICROSOFT STORE",
                        "This refreshes the Store package, clears its cache and removes policies that block the Store. The Store may close briefly.\n\nContinue?",
                        _fixes.RepairStoreAsync)),
                new ActionRowViewModel(
                    "SHELL & ICON CACHE",
                    "Restarts Explorer, rebuilds icon and thumbnail caches, clears the font cache and re-registers the shell and Start menu packages. Fixes blank icons and a frozen taskbar.",
                    "REBUILD",
                    () => ConfirmThen("SHELL & ICON CACHE",
                        "This deletes the icon, thumbnail and font caches. Explorer restarts, open folder windows close and the desktop flashes briefly.\n\nContinue?",
                        _fixes.RepairShellAsync)),
                new ActionRowViewModel(
                    "AUDIO SERVICES",
                    "Fully restarts the Windows audio stack (audio graph, endpoint builder and audio service), restarts vendor audio services, re-enables audio devices and effects in error and rescans for missing sound hardware. Fixes no-output, crackling and missing-device problems.",
                    "RUN FIX",
                    () => ConfirmThen("AUDIO SERVICES",
                        "This restarts the Windows audio stack and re-enables audio devices.\n\nContinue?",
                        _fixes.RepairAudioAsync)),
                new ActionRowViewModel(
                    "PRINT SPOOLER",
                    "Starts the Print Spooler, clears stuck print jobs, re-enables printer devices and rescans the device tree. Fixes printers that disappear or jobs that never leave the queue.",
                    "RUN FIX",
                    () => ConfirmThen("PRINT SPOOLER",
                        "This deletes all queued print jobs, restarts the spooler and lets it start with Windows.\n\nContinue?",
                        _fixes.RepairPrintAsync)),
                new ActionRowViewModel(
                    "XBOX & GAMING SERVICES",
                    "Restores Xbox authentication, save, networking and Gaming Services packages. Use this when the Xbox app, Game Pass or game sign-in is broken on a custom build.",
                    "RUN FIX",
                    () => ConfirmThen("XBOX & GAMING SERVICES",
                        "This starts Xbox services and refreshes the Gaming Services package.\n\nContinue?",
                        _fixes.RepairGamingAsync))
            ]
        });

        Sections.Add(new PageSectionViewModel
        {
            IsCard = true,
            Title = "NETWORK & STORAGE",
            Items =
            [
                new ActionRowViewModel(
                    "NETWORK & WI-FI RESET",
                    "Enables every network adapter, turns on WLAN AutoConfig, resets Winsock, TCP/IP, the proxy and TCP auto-tuning, restores the DHCP and DNS services, deletes fixed IP addresses and DNS servers, flushes DNS and ARP caches and RESETS WINDOWS FIREWALL TO DEFAULTS (all custom firewall rules are deleted). Restart Windows afterwards.",
                    "RUN FIX",
                    () => ConfirmThen("NETWORK & WI-FI RESET",
                        "WARNING: this also resets Windows Firewall to its defaults.\n" +
                        "Every custom firewall rule, including rules added by other apps, is DELETED. AtomToolBox cannot restore them.\n\n" +
                        "It also resets the network stack: fixed IP addresses, DNS servers you entered and proxy settings are LOST. " +
                        "Write them down first. Network adapters you switched off are switched on, and VPN or security programs may need a repair.\n\n" +
                        "All connections drop for a moment. Restart Windows afterwards.\n\nContinue?",
                        _fixes.ResetNetworkAsync)),
                new ActionRowViewModel(
                    "PAGE FILE",
                    "Enables the automatic managed page file. This can stop paging-related crashes and out-of-memory failures after the next restart.",
                    "ENABLE",
                    () => ConfirmThen("PAGE FILE",
                        "This lets Windows manage the page file. Page file sizes you set yourself are no longer used.\nRestart Windows to apply it.\n\nContinue?",
                        _fixes.EnablePageFileAsync))
            ]
        });

        _ = environment;
        _ = toast;
    }

    private static async Task<ActionOutcome> ConfirmThen(string title, string message, Func<CancellationToken, Task<FixResult>> action)
    {
        var confirmation = MessageBox.Show(message, "Atom ToolBox - " + title,
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (confirmation != MessageBoxResult.Yes)
        {
            return new ActionOutcome(false, "CANCELLED");
        }

        try
        {
            var result = await RunningChanges.Run(title, () => action(CancellationToken.None));
            return new ActionOutcome(result.Ok, result.Message);
        }
        catch (Exception ex)
        {
            return new ActionOutcome(false, ex.Message);
        }
    }
}
