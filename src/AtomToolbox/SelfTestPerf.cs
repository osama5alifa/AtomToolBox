using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Atom.Toolbox.Desktop.ViewModels;
using Atom.Toolbox.Infrastructure.SystemInfo;

namespace Atom.Toolbox.Desktop;

/// <summary>
/// Measures the real app: start, close, page opening, scrolling, UI pauses, memory and idle CPU.
/// Runs only in test mode (<c>ATOM_NO_ELEVATION=1</c>) when <c>ATOM_PERF_OUT</c> names a result
/// file. The window is off-screen; pages are opened and scrolled, but nothing on them is clicked.
/// Use a disposable <c>ATOM_DATA_ROOT</c>. Extra work, all off by default:
/// <c>ATOM_PERF_SETTLE</c> (wait after the start, default 4000 ms), <c>ATOM_PERF_ROUNDS</c> (visits to all pages), <c>ATOM_PERF_IDLE</c> (seconds),
/// <c>ATOM_PERF_IDLE_PAGE</c> (the page that is open meanwhile; Monitor with its auto refresh on),
/// <c>ATOM_PERF_SCROLL=1</c>, <c>ATOM_PERF_STRESS</c> (random page switches),
/// <c>ATOM_PERF_SOFTWARE=1</c> (no GPU) and <c>ATOM_PERF_CLOSE</c> (<c>idle</c>, <c>loading</c>, <c>scan</c>).
/// </summary>
internal static class SelfTestPerf
{
    private const double BlockLimitMs = 50;

    private static readonly string[] Pages =
    [
        "dashboard", "monitor", "shortcuts", "windows", "gaming", "gpu", "power", "network", "privacy", "fixes",
        "contextmenu", "brave", "debloat", "cleaner", "powerplans", "startup", "personalize", "advpower",
        "backup", "apps", "applist", "history", "settings"
    ];

    private static readonly List<string> Blocks = [];
    private static readonly Dictionary<string, double> LongestBlock = [];
    private static readonly List<(long From, long To, string Name)> Operations = [];
    private static volatile string _phase = "start";
    private static volatile bool _stop;

    public static string? OutputFile =>
        TestMode.Variable("ATOM_NO_ELEVATION") == "1"
            ? TestMode.Variable("ATOM_PERF_OUT") is { Length: > 0 } file ? file : null
            : null;

    public static void Attach(Window window, ShellViewModel shell, string output)
    {
        if (Number("ATOM_PERF_SOFTWARE") == 1)
        {
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        }
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20000;
        window.Top = 0;
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.ContentRendered += async (_, _) =>
        {
            var lines = new List<string>();
            var handle = new WindowInteropHelper(window).Handle;
            try
            {
                lines.Add(Line("start_ms", SinceStart()));
                lines.Add(Line("start_cpu_ms", Cpu().TotalMilliseconds)); // Work done, whatever else the PC is busy with.
                // A click is handled at Input priority, so this is the first moment one would be answered.
                lines.Add(Line("start_jit_ms", System.Runtime.JitInfo.GetCompilationTime().TotalMilliseconds));
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input);
                lines.Add(Line("start_click_ms", SinceStart()));
                StartWatchdog(window, handle);
                await Task.Delay(Number("ATOM_PERF_SETTLE") is var settle and > 0 ? settle : 4000);
                AddMemory(lines, "start");

                var idle = Number("ATOM_PERF_IDLE");
                if (idle > 0)
                {
                    _phase = "idle";
                    if (TestMode.Variable("ATOM_PERF_IDLE_PAGE") is { } open)
                    {
                        await OpenAsync(window, shell, open);
                        if (shell.CurrentPage is ViewModels.Pages.MonitorViewModel monitor)
                        {
                            var refresh = monitor.Sections[0].Items.OfType<ViewModels.Items.ToggleRowViewModel>().First();
                            refresh.IsOn = true;
                            refresh.ToggleCommand.Execute(null);
                        }
                    }
                    var before = Cpu();
                    for (var part = 1; part <= 6; part++)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(idle / 6d));
                        AddMemory(lines, "idle" + part);
                    }
                    lines.Add(Line("idle_cpu_ms_per_min", (Cpu() - before).TotalMilliseconds * 60 / idle));
                }

                for (var round = 1; round <= Number("ATOM_PERF_ROUNDS"); round++)
                {
                    foreach (var page in Pages)
                    {
                        _phase = "page:" + page;
                        var (paint, ready) = await OpenAsync(window, shell, page);
                        lines.Add(Line($"r{round}_{page}_paint_ms", paint));
                        lines.Add(Line($"r{round}_{page}_ready_ms", ready));
                    }
                    _phase = "between";
                    shell.Navigate("dashboard");
                    await Task.Delay(1500);
                    Collect();
                    AddMemory(lines, "round" + round);
                }

                if (Number("ATOM_PERF_SCROLL") == 1)
                {
                    foreach (var page in new[] { "windows", "applist", "debloat" })
                    {
                        await ScrollAsync(window, shell, page, lines);
                    }
                }

                await StressAsync(window, shell, Number("ATOM_PERF_STRESS"), lines);
            }
            catch (Exception ex)
            {
                lines.Add("error=" + ex.GetType().Name + " " + ex.Message);
            }

            switch (TestMode.Variable("ATOM_PERF_CLOSE"))
            {
                case "loading":
                    shell.Navigate("windows");
                    break;
                case "scan":
                    shell.Navigate("applist");
                    for (var wait = 0; wait < 600 && Children() == 0; wait++)
                    {
                        await Task.Delay(5); // Until the scan's PowerShell runs.
                    }
                    lines.Add(Line("close_children", Children()));
                    break;
            }

            _stop = true;
            lock (Blocks)
            {
                lines.AddRange(LongestBlock.Select(b => Line($"block_{b.Key}_ms", b.Value)));
                lines.AddRange(Blocks);
            }
            Close(shell, handle, output, lines);
        };
    }

    /// <summary>Presses the window's own close button and notes when the window is gone.</summary>
    private static void Close(ShellViewModel shell, IntPtr handle, string output, List<string> lines)
    {
        var clicked = DateTime.UtcNow;
        lines.Add("close_utc_ticks=" + clicked.Ticks.ToString(CultureInfo.InvariantCulture));
        File.WriteAllLines(output, lines);
        clicked = DateTime.UtcNow;
        new Thread(() =>
        {
            while (IsWindowVisible(handle))
            {
                Thread.Sleep(1);
            }
            File.AppendAllText(output, Line("window_gone_ms", (DateTime.UtcNow - clicked).TotalMilliseconds) + Environment.NewLine);
        }) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
        shell.CloseCommand.Execute(null);
    }

    /// <summary>Paint: the page is laid out and drawn. Ready: its data is loaded and its last row is built.</summary>
    private static async Task<(double Paint, double Ready)> OpenAsync(Window window, ShellViewModel shell, string page)
    {
        var loaded = new TaskCompletionSource();
        void OnReady() => loaded.TrySetResult();
        shell.PageReady += OnReady;
        try
        {
            var watch = Stopwatch.StartNew();
            shell.Navigate(page);
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            var paint = watch.Elapsed.TotalMilliseconds;
            await Task.WhenAny(loaded.Task, Task.Delay(TimeSpan.FromSeconds(60)));
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            while (RowPanel.IsFilling)
            {
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            }
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            return (paint, watch.Elapsed.TotalMilliseconds);
        }
        finally
        {
            shell.PageReady -= OnReady;
        }
    }

    /// <summary>Four seconds of mouse wheel, down and up again; the time between two frames is noted.</summary>
    private static async Task ScrollAsync(Window window, ShellViewModel shell, string page, List<string> lines)
    {
        _phase = "open:" + page;
        await OpenAsync(window, shell, page);
        await Task.Delay(1000);
        if (LongestList(window) is not { } viewer)
        {
            lines.Add($"scroll_{page}=nothing to scroll");
            return;
        }

        _phase = "scroll:" + page;
        var frames = new List<double>();
        var last = TimeSpan.MinValue;
        void OnFrame(object? sender, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            if (last != TimeSpan.MinValue && now != last)
            {
                frames.Add((now - last).TotalMilliseconds);
            }
            last = now;
        }
        CompositionTarget.Rendering += OnFrame;
        var cpu = Cpu();
        var delta = -120;
        for (var watch = Stopwatch.StartNew(); watch.Elapsed < TimeSpan.FromSeconds(4);)
        {
            if (viewer.VerticalOffset >= viewer.ScrollableHeight - 1) { delta = 120; }
            if (viewer.VerticalOffset <= 0) { delta = -120; }
            Wheel(viewer, delta);
            await Task.Delay(40);
        }
        CompositionTarget.Rendering -= OnFrame;
        lines.Add(Line($"scroll_{page}_cpu_ms", (Cpu() - cpu).TotalMilliseconds));

        frames.Sort();
        if (frames.Count > 0)
        {
            lines.Add(Line($"scroll_{page}_p50_ms", frames[frames.Count / 2]));
            lines.Add(Line($"scroll_{page}_p95_ms", frames[(int)(frames.Count * 0.95)]));
            lines.Add(Line($"scroll_{page}_max_ms", frames[^1]));
            lines.Add(Line($"scroll_{page}_frames", frames.Count));
        }
    }

    /// <summary>Random page switches, many faster than a page can load, then 200 fast scrolls.</summary>
    private static async Task StressAsync(Window window, ShellViewModel shell, int switches, List<string> lines)
    {
        if (switches == 0)
        {
            return;
        }

        _phase = "stress";
        var random = new Random(28);
        var children = 0;
        for (var i = 1; i <= switches; i++)
        {
            shell.Navigate(Pages[random.Next(Pages.Length)]);
            await Task.Delay(random.Next(4) == 0 ? 400 : random.Next(60));
            if (i % 10 == 0)
            {
                children = Math.Max(children, Children());
            }
            if (i % 100 == 0)
            {
                shell.Navigate("dashboard");
                await Task.Delay(2500);
                Collect();
                AddMemory(lines, "stress" + i);
            }
        }
        lines.Add(Line("stress_children_max", children));

        await OpenAsync(window, shell, "windows");
        await Task.Delay(1000);
        if (LongestList(window) is { } viewer)
        {
            for (var i = 0; i < 200; i++)
            {
                Wheel(viewer, i / 20 % 2 == 0 ? -1200 : 1200);
                await Task.Delay(15);
            }
        }
        shell.Navigate("dashboard");
        await Task.Delay(2500);
        Collect();
        AddMemory(lines, "stress_end");
        lines.Add("stress_done=1");
    }

    private static void Wheel(ScrollViewer viewer, int delta) =>
        ((UIElement)(viewer.Content as UIElement ?? viewer)).RaiseEvent(
            new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = UIElement.PreviewMouseWheelEvent });

    /// <summary>The page's main scroll area: the one with the most hidden height, in pixels or rows.</summary>
    private static ScrollViewer? LongestList(DependencyObject root)
    {
        ScrollViewer? best = null;
        void Search(DependencyObject parent)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is ScrollViewer { IsVisible: true, ScrollableHeight: > 0 } viewer && viewer.ActualWidth > 400 &&
                    (best is null || viewer.ActualHeight > best.ActualHeight))
                {
                    best = viewer;
                }
                Search(child);
            }
        }
        Search(root);
        return best;
    }

    /// <summary>
    /// Sends an empty message to the window every few milliseconds. The time until it is answered is
    /// how long the window was frozen; the dispatcher's own work list then shows what it was doing.
    /// </summary>
    private static void StartWatchdog(Window window, IntPtr handle)
    {
        var started = new Stack<long>();
        window.Dispatcher.Hooks.OperationStarted += (_, _) => started.Push(Stopwatch.GetTimestamp());
        window.Dispatcher.Hooks.OperationCompleted += (_, e) =>
        {
            if (started.TryPop(out var from) && Stopwatch.GetElapsedTime(from).TotalMilliseconds >= 15)
            {
                var name = NameOf(e.Operation);
                lock (Blocks)
                {
                    Operations.Add((from, Stopwatch.GetTimestamp(), name));
                }
            }
        };

        new Thread(() =>
        {
            while (!_stop)
            {
                var phase = _phase;
                var from = Stopwatch.GetTimestamp();
                SendMessageTimeout(handle, 0, IntPtr.Zero, IntPtr.Zero, 0, 60000, out _);
                var ms = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
                if (ms > BlockLimitMs)
                {
                    Thread.Sleep(30); // Lets the operation that caused it finish and be listed.
                    var to = Stopwatch.GetTimestamp();
                    lock (Blocks)
                    {
                        var causes = Operations.Where(o => o.To > from && o.From < to)
                            .OrderByDescending(o => o.To - o.From).Take(3)
                            .Select(o => $"{o.Name} {Stopwatch.GetElapsedTime(o.From, o.To).TotalMilliseconds:0}ms");
                        Blocks.Add($"block={phase} {ms.ToString("0", CultureInfo.InvariantCulture)}ms at {SinceStart():0}: {string.Join(" + ", causes)}");
                        var key = phase.Split(':')[0];
                        LongestBlock[key] = Math.Max(LongestBlock.GetValueOrDefault(key), ms);
                    }
                }
                Thread.Sleep(5);
            }
        }) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
    }

    private static string NameOf(DispatcherOperation operation)
    {
        object? Field(string name) => typeof(DispatcherOperation).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(operation);
        var method = (Field("_method") as Delegate)?.Method;
        var state = (Field("_args") as Delegate)?.Target?.GetType();
        return $"[{operation.Priority}] {method?.DeclaringType?.Name}.{method?.Name}" +
               (state is null ? "" : "<" + string.Join(",", state.GetGenericArguments().Select(a => a.DeclaringType?.Name + a.Name).DefaultIfEmpty(state.Name)) + ">");
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private static void AddMemory(List<string> lines, string name)
    {
        using var self = Process.GetCurrentProcess();
        lines.Add(Line(name + "_private_mb", self.PrivateMemorySize64 / 1048576d));
        lines.Add(Line(name + "_workingset_mb", self.WorkingSet64 / 1048576d));
        lines.Add(Line(name + "_managed_mb", GC.GetTotalMemory(false) / 1048576d));
        lines.Add(Line(name + "_threads", self.Threads.Count));
        lines.Add(Line(name + "_handles", self.HandleCount));
        lines.Add(Line(name + "_gdi", GetGuiResources(self.Handle, 0)));
        lines.Add(Line(name + "_user", GetGuiResources(self.Handle, 1)));
        lines.Add(Line(name + "_children", Children()));
    }

    /// <summary>Programs this process started that are still running.</summary>
    private static int Children()
    {
        var snapshot = CreateToolhelp32Snapshot(2, 0);
        var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
        var count = 0;
        for (var more = Process32First(snapshot, ref entry); more; more = Process32Next(snapshot, ref entry))
        {
            // conhost.exe belongs to the console program beside it.
            if (entry.Parent == Environment.ProcessId && !entry.File.Equals("conhost.exe", StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
        }
        CloseHandle(snapshot);
        return count;
    }

    private static double SinceStart()
    {
        using var self = Process.GetCurrentProcess();
        return (DateTime.Now - self.StartTime).TotalMilliseconds;
    }

    private static TimeSpan Cpu()
    {
        using var self = Process.GetCurrentProcess();
        return self.TotalProcessorTime;
    }

    private static int Number(string variable) =>
        int.TryParse(TestMode.Variable(variable), out var value) ? value : 0;

    private static string Line(string name, double value) =>
        name + "=" + value.ToString("0.0", CultureInfo.InvariantCulture);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size;
        public uint Usage;
        public uint Id;
        public IntPtr Heap;
        public uint Module;
        public uint Threads;
        public uint Parent;
        public int Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string File;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(IntPtr process, uint kind);

    [DllImport("kernel32.dll")]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint process);

    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32First(IntPtr snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry entry);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
