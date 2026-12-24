using System.Diagnostics;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Application.Tweaks;
using Atom.Toolbox.Desktop.Ui;
using Atom.Toolbox.Desktop.ViewModels;
using Atom.Toolbox.Infrastructure.Apps;
using Atom.Toolbox.Infrastructure.Catalog;
using Atom.Toolbox.Infrastructure.ContextMenu;
using Atom.Toolbox.Infrastructure.Fixes;
using Atom.Toolbox.Infrastructure.Maintenance;
using Atom.Toolbox.Infrastructure.Power;
using Atom.Toolbox.Infrastructure.Processes;
using Atom.Toolbox.Infrastructure.Registry;
using Atom.Toolbox.Infrastructure.Security;
using Atom.Toolbox.Infrastructure.Startup;
using Atom.Toolbox.Infrastructure.State;
using Atom.Toolbox.Infrastructure.SystemInfo;
using Atom.Toolbox.Infrastructure.Tweaks;

namespace Atom.Toolbox.Desktop;

/// <summary>
/// Composition root. All dependencies are constructed explicitly — no reflection-driven
/// container — so startup cost stays predictable and the object graph is obvious.
/// </summary>
internal sealed class AtomApplication : System.Windows.Application
{
    private TimerResolutionService? _timer;
    private EventWaitHandle? _activator;
    private Thread? _activationThread;
    private readonly ErrorGate _errors = new();
    private bool _errorOpen;

    public ShellViewModel Shell { get; private set; } = null!;
    public TweakStateStore? State { get; private set; }

    /// <param name="beforeShow">For tests: runs just before the window opens.</param>
    public void Configure(Action<Window>? beforeShow = null)
    {
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        JsonFile.Failed += (path, ex) => AppLog.Error("state-file " + Path.GetFileName(path), ex);

        var environment = new EnvironmentService();
        var registry = new RegistryStore();
        var processes = ProcessRunner.Shared;
        var serviceHost = new ServiceHost();
        var systemFixes = new SystemFixService(registry, serviceHost, processes, environment);

        var catalog = CatalogResources.Tweaks;
        var settings = new SettingsStore(environment);
        var state = new TweakStateStore(environment);
        State = state;
        var license = new LicenseService(environment);
        var integrity = new IntegrityService();

        ThemeManager.Initialize(settings.Current.Theme);
        SmoothScroll.Enable(() => settings.Current.SmoothScrolling && Motion.Allowed);

        var powerPlans = new PowerPlanService(processes, new PowerPlanCatalog(), environment, registry);
        _timer = new TimerResolutionService();
        var accents = new AccentService(registry, environment);
        var executor = new TweakExecutor(registry, serviceHost, processes, environment, powerPlans, accents);

        var startup = new StartupService(registry);
        var contextMenu = new ContextMenuService(registry);
        var history = new HistoryService(new HistoryStore(environment), catalog, executor, state, startup, contextMenu);
        var tweaks = new TweakService(executor, state, history, license, catalog);
        executor.ActiveTweaks = () => catalog.Pages.SelectMany(p => p.Tweaks.Where(t => state.IsOn(p.Id, t.Id)));

        // Verbs added by 0.2.6 and earlier can run code from a crafted file name. Rewrite them
        // at start, off the UI thread, even if the Context Menu page is never opened.
        _ = Task.Run(() =>
        {
            try
            {
                foreach (var name in tweaks.RecoverUnfinished())
                {
                    AppLog.Info($"tweaks: '{name}' stopped half-way last time; it is shown as ON so it can be switched off");
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("tweaks-recover", ex);
            }

            try
            {
                CleanStart.RemoveOldTempFiles();
            }
            catch (Exception ex)
            {
                AppLog.Error("temp-cleanup", ex);
            }

            try
            {
                var migrated = contextMenu.MigrateLegacyCommands();
                if (migrated > 0)
                {
                    AppLog.Info($"contextmenu: replaced {migrated} legacy verb command(s)");
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("contextmenu-migrate", ex);
            }
        });
        var cleaner = new CleanerService(processes, environment, serviceHost);
        var monitor = new MonitorService(registry, environment);
        var debloat = new DebloatService(processes, new DebloatCatalog(), environment);
        var installedApps = new InstalledAppService(processes, environment);
        var installer = new AppInstallerService(environment);
        var backup = new BackupService(processes, environment, registry);
        var audit = new AuditService(catalog, executor, environment);
        var probe = new SystemProbe(environment);

        var pages = new PageFactory(
            catalog,
            tweaks,
            probe,
            environment,
            contextMenu,
            history,
            startup,
            new CleanerCatalog(),
            cleaner,
            monitor,
            new ShortcutCatalog(),
            debloat,
            new AppCatalog(),
            installer,
            installedApps,
            powerPlans,
            new PowerPlanCatalog(),
            backup,
            settings,
            state,
            audit,
            systemFixes);

        Shell = new ShellViewModel(
            catalog,
            probe,
            settings,
            integrity,
            environment,
            pages,
            theme =>
            {
                (MainWindow as MainWindow)?.DropHiddenPages();
                ThemeManager.Apply(theme);
                Shell.RefreshThemeDependentState();
                UiTransitions.ThemePulse(MainWindow);
                return Task.CompletedTask;
            });

        var window = new MainWindow(Shell);
        MainWindow = window;
        if (SelfTestPerf.OutputFile is { } perfOutput)
        {
            SelfTestPerf.Attach(window, Shell, perfOutput);
        }
        beforeShow?.Invoke(window);
        window.Show();
        StartActivationListener();
    }

    private void StartActivationListener()
    {
        try
        {
            _activator = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\AtomToolBox.Activate");
            _activationThread = new Thread(() =>
            {
                while (_activator is not null)
                {
                    try
                    {
                        _activator.WaitOne();
                        Dispatcher.Invoke(() =>
                        {
                            if (MainWindow is not Window window)
                            {
                                return;
                            }

                            if (window.WindowState == WindowState.Minimized)
                            {
                                window.WindowState = WindowState.Normal;
                            }
                            window.Show();
                            window.Activate();
                            window.Topmost = true;
                            window.Topmost = false;
                            window.Focus();
                        });
                    }
                    catch (ObjectDisposedException)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        AppLog.Error("activation", ex);
                    }
                }
            })
            {
                IsBackground = true,
                Name = "AtomToolBox.SingleInstance"
            };
            _activationThread.Start();
        }
        catch (Exception ex)
        {
            AppLog.Error("activation-init", ex);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        var answer = _errors.Next(DateTime.UtcNow);
        if (answer != ErrorGate.Answer.Ignore)
        {
            AppLog.Error("dispatcher", e.Exception);
        }
        if (answer == ErrorGate.Answer.Show)
        {
            ShowError("AtomToolBox hit an unexpected error. Details were written to the log.");
        }
        else if (answer == ErrorGate.Answer.Close)
        {
            GiveUp();
        }
    }

    private void ShowError(string text)
    {
        _errorOpen = true;
        MessageBox.Show(text, "Atom ToolBox", MessageBoxButton.OK, MessageBoxImage.Error);
        _errorOpen = false;
    }

    /// <summary>
    /// The same error keeps coming back, so the window is of no use any more. A change that runs is
    /// still finished first.
    /// </summary>
    private async void GiveUp()
    {
        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        DispatcherUnhandledException += (_, e) => e.Handled = true;
        SaveState();
        AppLog.Error("give-up", new InvalidOperationException("The same error came back without end; the app closes."));
        RunningChanges.Closing = true;
        MainWindow?.Hide();
        if (!_errorOpen)
        {
            ShowError("AtomToolBox has to close because the same error keeps coming back. Your settings are saved, and details are in the log.");
        }
        await RunningChanges.Finished(TimeSpan.FromMinutes(30));
        new Thread(() =>
        {
            Thread.Sleep(5000); // In case the broken window cannot even close.
            Environment.Exit(1);
        }) { IsBackground = true }.Start();
        Shutdown(1);
    }

    /// <summary>Also called when the app crashes.</summary>
    public void SaveState()
    {
        State?.Flush(); // Any toggle change made in the last 700 ms.
        AppLog.Flush();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        SaveState();
        e.Cancel = RunningChanges.Any; // Windows then names this app and lets the user wait or go on.
    }

    protected override void OnExit(ExitEventArgs e)
    {
        var activator = _activator;
        _activator = null;
        activator?.Dispose(); // From here on a new start waits for this one to end.
        ProcessRunner.StopAll(); // Only reading can still run here, see MainWindow.OnClosing.
        _timer?.Dispose();
        SaveState();
        State?.Dispose();
        base.OnExit(e);
    }
}

internal static class Program
{
    private const string MutexName = @"Local\AtomToolBox.SingleInstance";
    private const string ActivatorName = @"Local\AtomToolBox.Activate";

    [STAThread]
    private static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows())
        {
            return 1;
        }

        if (args.Any(a => a.Equals("--self-test", StringComparison.OrdinalIgnoreCase)))
        {
            return SelfTest.RunAsync(args.FirstOrDefault(a => a.StartsWith("--only=", StringComparison.OrdinalIgnoreCase))?[7..]).GetAwaiter().GetResult();
        }

        var skipElevation = TestMode.Variable("ATOM_NO_ELEVATION") == "1";
        if (!skipElevation && !IsElevated())
        {
            if (!RelaunchElevated())
            {
                MessageBox.Show(
                    "AtomToolBox must run as administrator. The elevated launch was cancelled or blocked by Windows.",
                    "Administrator rights required",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            return 0;
        }

        using var mutex = new Mutex(initiallyOwned: false, MutexName);
        if (!Own(mutex, TimeSpan.Zero))
        {
            // Show the open window. If that app is just closing, wait for it and start normally.
            SignalExistingInstance();
            if (!Own(mutex, TimeSpan.FromSeconds(2)))
            {
                return 0;
            }
        }

        try
        {
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                if (e.ExceptionObject is Exception exception)
                {
                    AppLog.Error("domain", exception);
                }
                (System.Windows.Application.Current as AtomApplication)?.SaveState();
            };
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                AppLog.Error("task", e.Exception);
                e.SetObserved();
            };

            Warmup.Start();
            var application = new AtomApplication();
            application.Configure();
            return application.Run();
        }
        catch (Exception ex)
        {
            AppLog.Error("fatal", ex);
            MessageBox.Show(
                "AtomToolBox could not start. Details were written to %LOCALAPPDATA%\\AtomToolBox\\logs.",
                "Atom ToolBox",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return 1;
        }
        finally
        {
            try
            {
                mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // The mutex was never owned (secondary instance path).
            }
        }
    }

    private static bool Own(Mutex mutex, TimeSpan wait)
    {
        try
        {
            return mutex.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            return true; // The other one crashed; Windows gave the mutex to us.
        }
    }

    private static bool IsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool RelaunchElevated()
    {
        try
        {
            var executable = Environment.ProcessPath;
            if (string.IsNullOrEmpty(executable) ||
                Path.GetFileName(executable).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                executable = Path.ChangeExtension(typeof(Program).Assembly.Location, ".exe");
            }

            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppContext.BaseDirectory
            };
            Process.Start(startInfo);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void SignalExistingInstance()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(ActivatorName, out var handle))
            {
                using (handle)
                {
                    handle.Set();
                }
            }
        }
        catch (Exception)
        {
            // The existing instance may be shutting down.
        }
    }
}
