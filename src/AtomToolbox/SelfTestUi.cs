using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Atom.Toolbox.Application.Abstractions;
using Atom.Toolbox.Desktop.Ui;
using Atom.Toolbox.Desktop.ViewModels;
using Atom.Toolbox.Desktop.ViewModels.Items;
using Atom.Toolbox.Desktop.ViewModels.Pages;
using Atom.Toolbox.Domain.Maintenance;

namespace Atom.Toolbox.Desktop;

/// <summary>
/// UI checks on an own STA thread: logo size, search highlight, Debloat ticks, Monitor
/// rows and the log limit. Debloat uses a fake service, so no app is scanned or removed.
/// </summary>
internal static class SelfTestUi
{
    public static void Run(Action<string, bool, string?> check, IEnvironmentService environment)
    {
        LogLimit(check);

        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                _ = System.IO.Packaging.PackUriHelper.UriSchemePack; // Registers pack:// without an Application.
                Logo(check);
                SearchHighlight(check);
                MonitorRows(check);
                DebloatTicks(check, environment);
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(60)) || error is not null)
        {
            check("UI checks", false, error?.ToString() ?? "timed out");
        }
    }

    private static void Logo(Action<string, bool, string?> check)
    {
        var sizes = new[] { "dark", "light" }
            .Select(t => ShellViewModel.LoadLogo($"pack://application:,,,/AtomToolbox;component/Assets/Logos/small/logo-{t}.png"))
            .Select(i => (i.PixelWidth, i.PixelHeight)).ToArray();
        check("logo is decoded small", sizes.All(s => s.PixelHeight == 126), string.Join(", ", sizes.Select(s => $"{s.PixelWidth}x{s.PixelHeight}")));
    }

    private static void SearchHighlight(Action<string, bool, string?> check)
    {
        var list = new ListBox { ItemsSource = new[] { "one", "two", "three" } };
        foreach (var file in new[] { "Theme.Dark", "Styles" })
        {
            list.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/AtomToolbox;component/Ui/Design/{file}.xaml", UriKind.Absolute)
            });
        }
        list.ItemContainerStyle = (Style)list.FindResource("SearchResultItem");
        var window = new Window
        {
            Content = list, Width = 200, Height = 200, Left = -20000, Top = -20000,
            ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None
        };
        window.Show();
        try
        {
            list.SelectedIndex = 1;
            window.UpdateLayout();
            Brush Background(int index)
            {
                var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(index);
                return ((Border)item.Template.FindName("Row", item)).Background;
            }
            check("selected search result is marked", !Equals(Background(1).ToString(), Background(0).ToString()),
                $"selected {Background(1)}, other {Background(0)}");
        }
        finally
        {
            window.Close();
        }
    }

    private static void MonitorRows(Action<string, bool, string?> check)
    {
        var created = 0;
        ProcessRowViewModel Create(MonitorProcess p)
        {
            created++;
            return new ProcessRowViewModel(p.Pid, p.Name, "", false,
                () => Task.FromResult(new ActionOutcome(true, "")), () => Task.FromResult(new ActionOutcome(true, "")));
        }
        var rows = new ObservableCollection<object> { "toggle" };
        MonitorViewModel.UpdateRows(rows, 1, [new(1, "a.exe", 30), new(2, "b.exe", 20), new(3, "c.exe", 10)], Create);
        var second = rows[2];
        MonitorViewModel.UpdateRows(rows, 1, [new(2, "b.exe", 50), new(1, "a.exe", 30), new(4, "d.exe", 5)], Create);
        var pids = rows.OfType<ProcessRowViewModel>().Select(r => r.Pid).ToArray();
        check("monitor refresh reuses its rows",
            pids.SequenceEqual([2, 1, 4]) && ReferenceEquals(rows[1], second) && created == 4 && Equals(rows[0], "toggle") &&
            ((ProcessRowViewModel)rows[1]).Memory.Contains("50 MB", StringComparison.Ordinal),
            $"order {string.Join(",", pids)}; {created} rows created for 6 entries");
    }

    private static void DebloatTicks(Action<string, bool, string?> check, IEnvironmentService environment)
    {
        var page = new DebloatViewModel(new FakeDebloat(), environment, (_, _) => { });
        _ = page.LoadAsync();
        Pump(100);
        IEnumerable<DebloatRowViewModel> Rows() => page.Groups.SelectMany(g => g.Rows);
        Rows().Single(r => r.Name == "Alpha").IsSelected = true;
        page.FilterText = "beta";
        Pump(400);
        var filtered = Rows().Select(r => r.Name).ToArray();
        var whileHidden = page.SelectedCount;
        page.FilterText = "";
        Pump(400);
        var kept = Rows().Single(r => r.Name == "Alpha").IsSelected;
        page.ClearCommand.Execute(null);
        check("debloat keeps ticked apps while filtering",
            filtered.SequenceEqual(["Beta"]) && whileHidden == 1 && kept && page.SelectedCount == 0,
            $"filter shows {string.Join(",", filtered)}; ticked while hidden {whileHidden}, after {kept}, after clear {page.SelectedCount}");
    }

    private static void LogLimit(Action<string, bool, string?> check)
    {
        var folder = Path.Combine(Path.GetTempPath(), "atom-selftest-log-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var file = Path.Combine(folder, "app.log");
            for (var i = 0; i < 50; i++)
            {
                AppLog.Append(file, new string('x', 100), maxBytes: 1000);
            }
            var files = Directory.GetFiles(folder);
            check("log file has a size limit", files.Length == 2 && files.All(f => new FileInfo(f).Length <= 1100),
                string.Join(", ", files.Select(f => $"{Path.GetFileName(f)} {new FileInfo(f).Length}")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Lets the dispatcher work for a moment (timers, awaits).</summary>
    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private sealed class FakeDebloat : IDebloatService
    {
        public Task<DebloatScanResult> ScanAsync(bool force = false, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DebloatScanResult(
                new[] { "Alpha", "Beta" }.Select(n => new DebloatApp(n, n, "TEST", "", ["Test." + n], 1, 0, 0, true)).ToArray(), true, false));

        public Task<DebloatRemovalResult> RemoveAsync(IReadOnlyList<string> ids, IProgress<string>? log = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
