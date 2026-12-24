using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Atom.Toolbox.Desktop.ViewModels;

namespace Atom.Toolbox.Desktop;

public partial class MainWindow : Window
{
    private readonly ShellViewModel _shell;
    private readonly DispatcherTimer _headerTimer;
    private bool _closeNow;
    private bool _waitingToClose;
    private bool _asking;

    public MainWindow(ShellViewModel shell)
    {
        _shell = shell;
        DataContext = shell;
        InitializeComponent();
        FitScreen();
        AppLog.Info("window: xaml loaded, version " + Atom.Toolbox.Infrastructure.SystemInfo.AppVersion.Full);

        ShellViewModel.WindowStateCommand += OnWindowStateCommand;
        _shell.PageShown += OnPageShown;
        _shell.PageReady += OnPageReady;
        _shell.PropertyChanged += OnShellPropertyChanged;
        PreviewMouseDown += OnWindowPreviewMouseDown;
        Loaded += OnLoaded;
        Closed += OnClosed;
        StateChanged += OnStateChanged;
        PreviewKeyDown += OnPreviewKeyDown;

        _headerTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _headerTimer.Tick += async (_, _) => await _shell.RefreshHeaderAsync();
        _headerTimer.Start();
    }

    /// <summary>
    /// A 1920x1080 laptop at 150% has room for 1280x680 only. Without this the title bar with the
    /// close button would start above the top of the screen.
    /// </summary>
    private void FitScreen()
    {
        var room = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, room.Width);
        MinHeight = Math.Min(MinHeight, room.Height);
        Width = Math.Min(Width, room.Width);
        Height = Math.Min(Height, room.Height);
    }

    /// <summary>Nothing needs refreshing while the window is minimized.</summary>
    private async void OnStateChanged(object? sender, EventArgs e)
    {
        UpdateMaximizeGlyph();
        if (WindowState == WindowState.Minimized)
        {
            _headerTimer.Stop();
        }
        else if (!_headerTimer.IsEnabled)
        {
            _headerTimer.Start();
            await _shell.RefreshHeaderAsync();
        }
    }

    private void OnWindowPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (SearchPopup.IsOpen && !SearchHost.IsMouseOver &&
            (SearchPopup.Child == null || !SearchPopup.Child.IsMouseOver))
        {
            _shell.IsSearchOpen = false;
            SearchPopup.IsOpen = false;
        }
    }

    private void OnPageShown() =>
        Dispatcher.BeginInvoke(
            new Action(() => UiTransitions.FadeSlideIn(PageHost, PageTranslate)),
            System.Windows.Threading.DispatcherPriority.Render);

    private void OnPageReady()
    {
        var focus = _shell.TakePendingFocus();
        if (focus is not null)
        {
            RevealWhenBuilt(focus);
        }
    }

    /// <summary>The row can be far down in a list that is still being built.</summary>
    private void RevealWhenBuilt(string focus)
    {
        var page = _shell.CurrentPage;
        Dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(page, _shell.CurrentPage))
            {
                return;
            }
            if (Ui.RowPanel.IsFilling)
            {
                RevealWhenBuilt(focus);
                return;
            }
            SearchFocus.Reveal(PageHost, focus);
        }, DispatcherPriority.ContextIdle);
    }

    /// <summary>For tests: where the pages are shown.</summary>
    internal Ui.PageDeck Deck => PageHost;

    /// <summary>Before a theme change: only the page on screen has to take the new colors.</summary>
    public void DropHiddenPages() => PageHost.DropHidden();

    private void OnShellPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.SearchResults) && _shell.SearchResults.Count > 0)
        {
            SearchList.SelectedIndex = 0;
            SearchList.ScrollIntoView(SearchList.SelectedItem);
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await _shell.InitializeAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("startup", ex);
        }
    }

    /// <summary>
    /// A change that runs is finished first. Most take less than a second, so the user only gets a
    /// question for the longer ones, and can still stop a change that never ends.
    /// </summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_closeNow || !RunningChanges.Any)
        {
            return;
        }

        e.Cancel = true;
        if (!_asking)
        {
            _ = _waitingToClose ? OfferToStopAsync() : CloseWhenFinishedAsync();
        }
    }

    private async Task CloseWhenFinishedAsync()
    {
        _asking = true;
        var finished = await RunningChanges.Finished(TimeSpan.FromMilliseconds(700));
        var close = finished || Confirm.Ask("AtomToolBox is still working on:\n\n" + string.Join('\n', RunningChanges.List()) +
                                            "\n\nStopping in the middle can leave Windows half-changed.\n\nClose AtomToolBox as soon as this is finished?");
        _asking = false;
        if (!close)
        {
            return;
        }

        RunningChanges.Closing = true;
        if (!finished)
        {
            _waitingToClose = true;
            PageHost.IsEnabled = false;
            _shell.ShowToast("CLOSING SOON", "ATOM TOOLBOX CLOSES WHEN THE RUNNING CHANGE IS FINISHED. PRESS X AGAIN TO STOP IT.");
            await RunningChanges.Finished(TimeSpan.FromDays(1));
            while (_asking)
            {
                await Task.Delay(50);
            }
        }
        CloseNow();
    }

    private async Task OfferToStopAsync()
    {
        _asking = true;
        try
        {
            if (!Confirm.Ask("Still running:\n\n" + string.Join('\n', RunningChanges.List()) +
                             "\n\nStop it and close now? Windows can be left half-changed. A tweak that was stopped is shown as ON at the next start, so you can switch it off."))
            {
                return;
            }
            Atom.Toolbox.Infrastructure.Processes.ProcessRunner.StopAll();
            await RunningChanges.Finished(TimeSpan.FromSeconds(3)); // Lets the undo record be written.
        }
        finally
        {
            _asking = false;
        }
        CloseNow();
    }

    private void CloseNow()
    {
        if (!_closeNow)
        {
            _closeNow = true;
            Close();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        ShellViewModel.WindowStateCommand -= OnWindowStateCommand;
        _shell.PageShown -= OnPageShown;
        _shell.PageReady -= OnPageReady;
        _shell.PropertyChanged -= OnShellPropertyChanged;
        _headerTimer.Stop();
    }

    private void OnWindowStateCommand(string command)
    {
        switch (command)
        {
            case "minimize":
                WindowState = WindowState.Minimized;
                break;
            case "maximize":
                ToggleMaximize();
                break;
            case "close":
                Close();
                break;
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            (FindAncestor<ButtonBase>(source) is not null || FindAncestor<TextBox>(source) is not null))
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // DragMove can throw if the mouse was released during layout.
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void UpdateMaximizeGlyph() =>
        MaximizeButton.Content = WindowState == WindowState.Maximized ? "❐" : "[]";

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.K && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (_shell.IsSearchOpen || _shell.SearchText.Length > 0)
            {
                _shell.SearchText = "";
                _shell.IsSearchOpen = false;
                SearchPopup.IsOpen = false;
                Keyboard.ClearFocus();
                e.Handled = true;
            }
        }
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            OpenResult(SearchList.SelectedItem as SearchResultViewModel ?? _shell.SearchResults.FirstOrDefault());
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _shell.SearchText = "";
            _shell.IsSearchOpen = false;
            SearchPopup.IsOpen = false;
            e.Handled = true;
        }
        else if ((e.Key == Key.Down || e.Key == Key.Up) && _shell.SearchResults.Count > 0)
        {
            // Move the highlight while the caret stays in the box, so typing can continue.
            var index = SearchList.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
            SearchList.SelectedIndex = Math.Clamp(index, 0, _shell.SearchResults.Count - 1);
            SearchList.ScrollIntoView(SearchList.SelectedItem);
            _shell.IsSearchOpen = true;
            e.Handled = true;
        }
    }

    private void SearchList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            OpenResult(SearchList.SelectedItem as SearchResultViewModel);
            e.Handled = true;
        }
    }

    private void SearchList_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        ListBoxItem? item = ItemsControl.ContainerFromElement(SearchList, e.OriginalSource as DependencyObject) as ListBoxItem;
        SearchResultViewModel? result = (item?.DataContext ?? SearchList.SelectedItem) as SearchResultViewModel;
        if (result is not null)
        {
            e.Handled = true;
            OpenResult(result);
        }
    }

    private void OpenResult(SearchResultViewModel? result)
    {
        if (result is null)
        {
            return;
        }

        SearchPopup.IsOpen = false;
        Keyboard.ClearFocus();
        _shell.OpenSearchResult(result);
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(WindowHook);
    }

    private static IntPtr WindowHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmGetMinMaxInfo = 0x0024;
        if (message == WmGetMinMaxInfo)
        {
            ApplyWorkArea(hwnd, lParam);
            handled = true;
        }
        return IntPtr.Zero;
    }

    private static void ApplyWorkArea(IntPtr hwnd, IntPtr lParam)
    {
        var monitor = MonitorFromWindow(hwnd, 0x00000002);
        if (monitor == IntPtr.Zero)
        {
            return;
        }

        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info))
        {
            return;
        }

        var minMax = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        minMax.MaxPosition.X = info.WorkArea.Left - info.Monitor.Left;
        minMax.MaxPosition.Y = info.WorkArea.Top - info.Monitor.Top;
        minMax.MaxSize.X = info.WorkArea.Right - info.WorkArea.Left;
        minMax.MaxSize.Y = info.WorkArea.Bottom - info.WorkArea.Top;
        Marshal.StructureToPtr(minMax, lParam, true);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public Point Reserved;
        public Point MaxSize;
        public Point MaxPosition;
        public Point MinTrackSize;
        public Point MaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
