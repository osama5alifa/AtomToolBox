using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Atom.Toolbox.Desktop.Ui;
using Atom.Toolbox.Desktop.ViewModels;
using Atom.Toolbox.Desktop.ViewModels.Items;
using Atom.Toolbox.Infrastructure.State;
using Atom.Toolbox.Infrastructure.SystemInfo;

namespace Atom.Toolbox.Desktop;

/// <summary>
/// The real app window, off-screen and with its data in a temp folder: every page opens, comes back
/// correct, is not kept in memory when dropped, and the app closes only after a running change.
/// Pages read the PC but nothing on them is clicked. The time limits are loose on purpose: they
/// catch a page that hangs, not a slow PC.
/// </summary>
internal static class SelfTestWindow
{
    private static readonly string[] Pages =
    [
        "dashboard", "monitor", "shortcuts", "windows", "gaming", "gpu", "power", "network", "privacy", "fixes",
        "contextmenu", "brave", "debloat", "cleaner", "powerplans", "startup", "personalize", "advpower",
        "backup", "apps", "applist", "history", "settings"
    ];

    public static void Run(Action<string, bool, string?> check, string root)
    {
        Errors(check);
        StateFiles(check, root);

        // Checked by all parts together: the same list drawn by RowPanel and by a normal StackPanel.
        OnUiThread(check, "lists built in steps", 60, () => Rows(check));

        var data = Directory.CreateDirectory(Path.Combine(root, "window")).FullName;
        var before = new[] { "ATOM_NO_ELEVATION", "ATOM_DATA_ROOT" }.ToDictionary(n => n, Environment.GetEnvironmentVariable);
        var ask = Confirm.Ask;
        try
        {
            Environment.SetEnvironmentVariable("ATOM_NO_ELEVATION", "1");
            Environment.SetEnvironmentVariable("ATOM_DATA_ROOT", data);
            OnUiThread(check, "app window", 180, () => App(check, data));
        }
        finally
        {
            Confirm.Ask = ask;
            RunningChanges.Closing = false;
            foreach (var (name, value) in before)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }

    private static void OnUiThread(Action<string, bool, string?> check, string name, int seconds, Action work)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(seconds)) || error is not null)
        {
            check(name, false, error?.ToString() ?? "timed out");
        }
    }

    private static void Errors(Action<string, bool, string?> check)
    {
        var gate = new ErrorGate();
        var now = DateTime.UtcNow;
        var burst = Enumerable.Range(0, 100).Select(i => gate.Next(now.AddMilliseconds(i * 16))).ToArray();
        var later = gate.Next(now.AddMinutes(1));
        var slow = new ErrorGate();
        var rare = Enumerable.Range(0, 300).Select(i => slow.Next(now.AddSeconds(i))).ToArray();
        check("one error box, then the log, then a clean end",
            burst[0] == ErrorGate.Answer.Show && burst.Count(a => a == ErrorGate.Answer.Show) == 1 &&
            burst.Count(a => a == ErrorGate.Answer.Log) == 19 && burst[^1] == ErrorGate.Answer.Close &&
            later == ErrorGate.Answer.Log && !rare.Contains(ErrorGate.Answer.Close) && rare.Count(a => a == ErrorGate.Answer.Show) == 1,
            $"100 errors in 1.6 s: {string.Join(", ", burst.GroupBy(a => a).Select(g => $"{g.Count()} {g.Key}"))}; 1 error a second for 5 minutes: never closes");
    }

    private static void StateFiles(Action<string, bool, string?> check, string root)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "files", "AtomToolBox")).FullName;
        var failures = new List<string>();
        void OnFailed(string path, Exception ex) => failures.Add(Path.GetFileName(path) + " " + ex.GetType().Name);
        JsonFile.Failed += OnFailed;
        try
        {
            // Another program holds the file for a moment, for longer than a moment, and while saving.
            var file = Path.Combine(folder, "locked.json");
            File.WriteAllText(file, """{"a/b":true}""");
            var hold = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
            _ = Task.Delay(120).ContinueWith(_ => hold.Dispose(), TaskScheduler.Default);
            var shortLock = JsonFile.Read<Dictionary<string, bool>>(file, []);

            Dictionary<string, bool> longLock;
            bool savedWhileLocked;
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                longLock = JsonFile.Read<Dictionary<string, bool>>(file, []);
                savedWhileLocked = JsonFile.Write(file, new Dictionary<string, bool> { ["c/d"] = true });
            }
            var untouched = File.ReadAllText(file).Contains("a/b", StringComparison.Ordinal);
            var savedLater = JsonFile.Write(file, new Dictionary<string, bool> { ["c/d"] = true });
            var kept = File.Exists(file + ".damaged") && File.ReadAllText(file + ".damaged").Contains("a/b", StringComparison.Ordinal);
            check("a locked settings file is never lost",
                shortLock.ContainsKey("a/b") && longLock.Count == 0 && !savedWhileLocked && untouched && savedLater && kept &&
                File.ReadAllText(file).Contains("c/d", StringComparison.Ordinal) && Directory.GetFiles(folder, "*.tmp").Length == 0,
                $"short lock read {shortLock.Count == 1}, save while locked {savedWhileLocked}, original kept {kept}; logged: {string.Join(", ", failures)}");

            // A save that fails (locked file, full disk) is repeated, not forgotten.
            var environment = new EnvironmentService(folder);
            using var store = new TweakStateStore(environment);
            var states = Path.Combine(environment.LocalAppDataDirectory, "tweak-state.json");
            store.Set("page", "one", true);
            store.Flush();
            using (new FileStream(states, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                store.Set("page", "two", true);
                store.Flush();
            }
            var first = File.ReadAllText(states);
            store.Flush();
            var second = File.ReadAllText(states);
            check("a failed save is tried again", !first.Contains("page/two", StringComparison.Ordinal) && second.Contains("page/two", StringComparison.Ordinal), null);
        }
        finally
        {
            JsonFile.Failed -= OnFailed;
        }
    }

    private static void Rows(Action<string, bool, string?> check)
    {
        var random = new Random(28);
        var number = 0;
        string New() => $"row {number++}" + string.Concat(Enumerable.Repeat("\nline", random.Next(3)));
        var items = new ObservableCollection<string>(Enumerable.Range(0, 60).Select(_ => New()));
        ItemsControl List(Type panel, ItemsControl list)
        {
            list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(panel));
            list.ItemsSource = items;
            return list;
        }
        var lists = new[]
        {
            List(typeof(RowPanel), new ItemsControl()), List(typeof(StackPanel), new ItemsControl()),
            List(typeof(RowPanel), new ListBox()), List(typeof(StackPanel), new ListBox())
        };
        ScrollViewer.SetCanContentScroll(lists[2], false);
        ScrollViewer.SetCanContentScroll(lists[3], false);
        var grid = new UniformGrid { Rows = 1 };
        foreach (var list in lists)
        {
            grid.Children.Add(new ScrollViewer { Content = list });
        }
        var window = OffScreen(new Window { Width = 900, Height = 500, Content = grid });
        window.Show();
        Until(() => !RowPanel.IsFilling);

        string? wrong = null;
        var changes = 0;
        for (var round = 0; round < 120 && wrong is null; round++)
        {
            for (var i = random.Next(1, 8); i > 0; i--, changes++)
            {
                var at = random.Next(items.Count + 1);
                switch (random.Next(items.Count == 0 ? 2 : 9))
                {
                    case 0 or 1: items.Insert(at, New()); break;
                    case 2: items.RemoveAt(at % items.Count); break;
                    case 3: items[at % items.Count] = New(); break;
                    case 4: items.Move(at % items.Count, random.Next(items.Count)); break;
                    case 5: items.Add(New()); break;
                    case 6 when random.Next(12) == 0: items.Clear(); break;
                    case 7: lists[0].Visibility = lists[2].Visibility = lists[0].IsVisible ? Visibility.Collapsed : Visibility.Visible; break;
                    default: Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle); break; // Changes also meet a half-built list.
                }
            }
            while (items.Count < 20 && random.Next(3) == 0) { items.Add(New()); }

            lists[0].Visibility = lists[2].Visibility = Visibility.Visible;
            Until(() => !RowPanel.IsFilling);
            window.UpdateLayout();
            for (var pair = 0; pair < 4 && wrong is null; pair += 2)
            {
                var (mine, normal) = (Drawn(lists[pair]), Drawn(lists[pair + 1]));
                if (!mine.SequenceEqual(normal))
                {
                    wrong = $"round {round}, {lists[pair].GetType().Name}: {mine.Count} rows instead of {normal.Count}, first difference at " +
                            Enumerable.Range(0, Math.Max(mine.Count, normal.Count)).First(i => mine.ElementAtOrDefault(i) != normal.ElementAtOrDefault(i));
                }
            }
        }
        window.Close();
        check("lists built in steps equal normal lists", wrong is null, wrong ?? $"{changes} random changes, 2 kinds of list, same rows at the same places");
    }

    private static List<(object Item, double Top, double Height)> Drawn(ItemsControl list)
    {
        var panel = Find<Panel>(list).First(p => p.IsItemsHost);
        return panel.Children.Cast<FrameworkElement>()
            .Select(c => (Item: list.ItemContainerGenerator.ItemFromContainer(c), Top: Math.Round(c.TranslatePoint(new Point(), panel).Y, 2), Height: Math.Round(c.ActualHeight, 2)))
            .OrderBy(r => r.Top).ToList();
    }

    private static void App(Action<string, bool, string?> check, string data)
    {
        var watch = Stopwatch.StartNew();
        var application = new AtomApplication();
        var closed = false;
        application.Configure(window =>
        {
            OffScreen(window);
            window.ContentRendered += async (_, _) =>
            {
                try
                {
                    check("start time", watch.Elapsed < TimeSpan.FromSeconds(20), $"window drawn after {watch.ElapsedMilliseconds} ms (limit 20 s)");
                    await ChecksAsync(check, application, (MainWindow)window);
                }
                catch (Exception ex)
                {
                    check("app window", false, ex.ToString());
                    RunningChanges.Closing = false;
                    Confirm.Ask = _ => true;
                    application.Shutdown(1);
                }
            };
            window.Closed += (_, _) => closed = true;
        });
        application.Run();

        var file = Directory.GetFiles(data, "tweak-state.json", SearchOption.AllDirectories).FirstOrDefault();
        var saved = file is not null && JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllText(file))!.GetValueOrDefault("windows/last-moment");
        check("closing saves the last change", closed && saved, null);
        var log = Directory.GetFiles(data, "app.log", SearchOption.AllDirectories).FirstOrDefault();
        var errors = log is null ? ["no log"] : File.ReadAllLines(log).Where(l => l.StartsWith('[') && l.EndsWith(':')).ToArray();
        check("no errors in the log", errors.Length == 0, string.Join("; ", errors));
    }

    private static async Task ChecksAsync(Action<string, bool, string?> check, AtomApplication application, MainWindow window)
    {
        var shell = application.Shell;
        var slowest = new[] { ("", 0L), ("", 0L), ("", 0L) };
        var empty = new List<string>();
        var rebuilt = new List<string>();
        var kept = new Dictionary<string, PageViewModel?>();
        var memory = new double[4];
        var handles = new int[4];
        for (var round = 0; round < 4; round++)
        {
            foreach (var page in Pages)
            {
                var watch = Stopwatch.StartNew();
                var ready = NextReady(shell);
                shell.Navigate(page);
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
                var shown = watch.ElapsedMilliseconds;
                var column = Math.Min(round, 1);
                if (shown > slowest[column].Item2)
                {
                    slowest[column] = (page, shown);
                }
                await Task.WhenAny(ready, Task.Delay(TimeSpan.FromSeconds(60)));
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
                while (RowPanel.IsFilling)
                {
                    await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                }
                if (watch.ElapsedMilliseconds > slowest[2].Item2)
                {
                    slowest[2] = (page, watch.ElapsedMilliseconds);
                }

                var view = Visible(window);
                if (!ready.IsCompleted || view is null || !ReferenceEquals(view.Content, shell.CurrentPage) ||
                    Find<TextBlock>(view).Count(t => t.IsVisible && t.ActualHeight > 0 && t.Text.Length > 0) < 2)
                {
                    empty.Add(page);
                }
                if (round == 0)
                {
                    kept[page] = shell.CurrentPage;
                }
                else if (!ReferenceEquals(kept[page], shell.CurrentPage))
                {
                    rebuilt.Add(page);
                }
            }
            Collect();
            memory[round] = GC.GetTotalMemory(true) / 1048576d;
            handles[round] = Handles();
        }
        check("all pages open with content", empty.Count == 0 && kept.Count == 23,
            $"23 pages, 4 visits each; slowest shown: {slowest[0]} ms first (limit 2000), {slowest[1]} ms later (limit 1000); slowest complete {slowest[2]} ms" +
            (empty.Count == 0 ? "" : "; EMPTY: " + string.Join(", ", empty.Distinct())));
        check("page time", slowest[0].Item2 < 2000 && slowest[1].Item2 < 1000, null);
        check("visited pages are kept", rebuilt.Count == 0 && window.Deck.Children.Count == 23, $"{window.Deck.Children.Count} views");
        check("pages do not leak", memory[3] - memory[1] < 6 && handles[3] - handles[1] < 60,
            $"after rounds 1 to 4: {string.Join(", ", memory.Select(m => $"{m:0.0}"))} MB managed, {string.Join(", ", handles)} handles");

        // A tweak that another page switched (history, startup recovery) shows its new state on return.
        const string Tweak = "last-moment";
        var tweaks = Atom.Toolbox.Infrastructure.Catalog.CatalogResources.Tweaks.GetPage("windows").Tweaks;
        var switched = tweaks[tweaks.Count / 2];
        var states = new List<bool>();
        foreach (var on in new[] { true, false })
        {
            shell.Navigate("dashboard");
            application.State!.Set("windows", switched.Id, on);
            shell.Navigate("windows");
            states.Add(shell.CurrentPage!.Sections.SelectMany(s => s.Items).OfType<ToggleRowViewModel>().Single(r => r.Name == switched.Name).IsOn);
        }
        check("a kept page shows the current state", states.SequenceEqual([true, false]), switched.Id);

        // Much faster than pages can load, with their scans running.
        var random = new Random(28);
        for (var i = 0; i < 80; i++)
        {
            shell.Navigate(Pages[random.Next(Pages.Length)]);
            await Task.Delay(random.Next(30));
        }
        var last = NextReady(shell);
        shell.Navigate("windows");
        await Task.WhenAny(last, Task.Delay(TimeSpan.FromSeconds(60)));
        var active = shell.NavGroups.SelectMany(g => g.Items).Where(i => i.IsActive).Select(i => i.Id).ToArray();
        check("fast page changes end on the right page",
            window.Deck.Children.Cast<ContentControl>().Count(v => v.Visibility == Visibility.Visible) == 1 &&
            ReferenceEquals(Visible(window)?.Content, shell.CurrentPage) && ReferenceEquals(shell.CurrentPage, kept["windows"]) &&
            shell.CurrentTitle == shell.CurrentPage!.Title && active.SequenceEqual(["windows"]), string.Join(", ", active));

        var dropped = window.Deck.Children.Cast<ContentControl>().Where(v => v.Visibility != Visibility.Visible).Select(v => new WeakReference(v)).ToArray();
        window.DropHiddenPages();
        shell.Navigate("dashboard");
        for (var i = 0; i < 20 && dropped.Any(d => d.IsAlive); i++)
        {
            await Task.Delay(100);
            Collect();
        }
        check("dropped views leave the memory", window.Deck.Children.Count == 2 && dropped.Length == 22 && dropped.All(d => !d.IsAlive),
            $"{dropped.Count(d => d.IsAlive)} of {dropped.Length} still there");

        await ScalingAsync(check, shell, window);
        await CloseAsync(check, application, window, Tweak);
    }

    /// <summary>
    /// The smallest window at 100%, 150% and 200%: nothing to click is cut off. Windows is not changed;
    /// the window gets the same message as when it moves to a monitor with another scaling.
    /// Set ATOM_SELFTEST_SHOTS to a folder to keep a picture of every page.
    /// </summary>
    private static async Task ScalingAsync(Action<string, bool, string?> check, ShellViewModel shell, MainWindow window)
    {
        var shots = Environment.GetEnvironmentVariable("ATOM_SELFTEST_SHOTS");
        var cut = new List<string>();
        var scales = new List<string>();
        foreach (var dpi in new[] { 144, 192, 96 })
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            var area = new Area { Left = -20000, Right = -20000 + 960 * dpi / 96, Bottom = 600 * dpi / 96 };
            SendMessage(handle, 0x02E0 /* WM_DPICHANGED */, dpi | (dpi << 16), ref area);
            window.Width = 960;
            window.Height = 600;
            var scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
            scales.Add($"{scale * 100:0}%");
            foreach (var page in Pages)
            {
                shell.Navigate(page);
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
                while (RowPanel.IsFilling)
                {
                    await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                }
                var view = Visible(window)!;
                foreach (var control in Find<Control>(view).Where(c => c is ButtonBase or TextBox && c.IsVisible && c.ActualWidth > 0))
                {
                    var left = control.TranslatePoint(new Point(), view).X;
                    if (LayoutInformation.GetLayoutClip(control) is not null || left < -0.5 || left + control.ActualWidth > view.ActualWidth + 0.5)
                    {
                        cut.Add($"{page} {scale:0.0}: {(control as ContentControl)?.Content ?? control.GetType().Name}");
                    }
                }
                if (!string.IsNullOrEmpty(shots))
                {
                    var picture = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(960 * scale), (int)(600 * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                    picture.Render(window);
                    var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(picture));
                    using var stream = File.Create(Path.Combine(shots, $"{page}-{scale * 100:0}.png"));
                    png.Save(stream);
                }
            }
        }
        check("nothing is cut off in the smallest window", cut.Count == 0,
            $"960x600 at {string.Join(", ", scales)}" + (cut.Count == 0 ? "" : ": " + string.Join("; ", cut.Distinct().Take(12))));
    }

    private struct Area
    {
        public int Left, Top, Right, Bottom;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, ref Area lParam);

    /// <summary>Closing during a change: ask, wait for it, and close by itself.</summary>
    private static async Task CloseAsync(Action<string, bool, string?> check, AtomApplication application, MainWindow window, string tweak)
    {
        var questions = new List<string>();
        var answers = new Queue<bool>([false, true, false]);
        Confirm.Ask = text =>
        {
            questions.Add(text);
            return answers.Dequeue();
        };
        var work = new TaskCompletionSource<bool>();
        var change = RunningChanges.Run("SELF-TEST CHANGE", () => work.Task);

        window.Close();
        var hidden = !window.IsVisible;
        await Task.Delay(1000);
        var afterNo = questions.Count == 1 && window.IsVisible && !RunningChanges.Closing;
        window.Close();
        await Task.Delay(1000);
        var afterYes = questions.Count == 2 && window.IsVisible && RunningChanges.Closing && !window.Deck.IsEnabled;
        window.Close();
        await Task.Delay(100);
        var afterThird = questions.Count == 3 && window.IsVisible;
        var refused = false;
        try
        {
            await RunningChanges.Run("SECOND", () => Task.FromResult(true));
        }
        catch (OperationCanceledException)
        {
            refused = true;
        }
        application.State!.Set("windows", tweak, true);
        check("closing waits for a running change",
            !hidden && afterNo && afterYes && afterThird && refused && questions.All(q => q.Contains("SELF-TEST CHANGE", StringComparison.Ordinal)),
            $"asked {questions.Count} times; nothing new starts while closing: {refused}");
        work.SetResult(true); // The window now closes by itself, which ends the app; Run checks that.
        await change;
    }

    private static Task NextReady(ShellViewModel shell)
    {
        var done = new TaskCompletionSource();
        void OnReady()
        {
            shell.PageReady -= OnReady;
            done.TrySetResult();
        }
        shell.PageReady += OnReady;
        return done.Task;
    }

    private static ContentControl? Visible(MainWindow window) =>
        window.Deck.Children.Cast<ContentControl>().SingleOrDefault(v => v.IsVisible);

    private static Window OffScreen(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20000;
        window.Top = 0;
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        return window;
    }

    private static IEnumerable<T> Find<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
            {
                yield return match;
            }
            foreach (var inner in Find<T>(child))
            {
                yield return inner;
            }
        }
    }

    private static void Until(Func<bool> done)
    {
        for (var watch = Stopwatch.StartNew(); watch.Elapsed < TimeSpan.FromSeconds(10);)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            if (done())
            {
                return;
            }
        }
        throw new TimeoutException("The list was never finished.");
    }

    private static int Handles()
    {
        using var self = Process.GetCurrentProcess();
        return self.HandleCount;
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
