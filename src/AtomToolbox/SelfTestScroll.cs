using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Atom.Toolbox.Desktop.Ui;

namespace Atom.Toolbox.Desktop;

/// <summary>
/// Wheel routing check on a real, off-screen WPF window (own STA thread): the wheel over a text
/// box or a short list scrolls the page; over a scrollable inner list it scrolls that list; at
/// the list's end it passes to the page.
/// </summary>
internal static class SelfTestScroll
{
    public static void Run(Action<string, bool, string?> check)
    {
        string? error = null;
        var results = new List<(string Name, bool Ok, string Detail)>();
        var thread = new Thread(() =>
        {
            try
            {
                results.AddRange(RunOnUiThread());
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name + ": " + ex.Message;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(30)))
        {
            error = "timed out";
        }

        if (error is not null)
        {
            check("scrolling: wheel routing", false, error);
            return;
        }
        foreach (var (name, ok, detail) in results)
        {
            check("scrolling: " + name, ok, detail);
        }
    }

    private static IEnumerable<(string, bool, string)> RunOnUiThread()
    {
        // Smoothing off: the same routing, applied at once, so offsets can be read directly.
        SmoothScroll.Enable(static () => false);

        var textBox = new TextBox { Text = "filter", Height = 30 };
        var shortList = new ListBox { ItemsSource = Enumerable.Range(0, 3).Select(i => "short " + i).ToArray() };
        var innerList = new ListBox
        {
            Height = 120,
            ItemsSource = Enumerable.Range(0, 60).Select(i => "row " + i).ToArray()
        };
        ScrollViewer.SetCanContentScroll(innerList, true);
        var filler = new Border { Height = 3000 };
        var stack = new StackPanel();
        stack.Children.Add(textBox);
        stack.Children.Add(shortList);
        stack.Children.Add(innerList);
        stack.Children.Add(filler);
        var page = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var window = new Window
        {
            Width = 500,
            Height = 400,
            Left = -20000,
            Top = -20000,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStyle = WindowStyle.None,
            Content = page
        };

        window.Show();
        try
        {
            window.UpdateLayout();
            var innerViewer = FindViewer(innerList)!;
            // The wheel starts at the element under the mouse, inside each control.
            var textHost = FindViewer(textBox)!;
            var shortItem = (UIElement)shortList.ItemContainerGenerator.ContainerFromIndex(0);
            var innerItem = (UIElement)innerList.ItemContainerGenerator.ContainerFromIndex(0);

            Wheel(textHost, -120);
            window.UpdateLayout();
            yield return ("wheel over a text box scrolls the page", page.VerticalOffset > 0, $"page offset {page.VerticalOffset:0}");

            page.ScrollToTop();
            window.UpdateLayout();
            Wheel(shortItem, -120);
            window.UpdateLayout();
            yield return ("wheel over a short list scrolls the page", page.VerticalOffset > 0, $"page offset {page.VerticalOffset:0}");

            page.ScrollToTop();
            window.UpdateLayout();
            Wheel(innerItem, -120);
            window.UpdateLayout();
            var listMoved = innerViewer.VerticalOffset > 0;
            var listStep = innerViewer.VerticalOffset;
            yield return ("wheel over a scrollable list scrolls the list by a few rows",
                listMoved && page.VerticalOffset == 0 && listStep < 15,
                $"list offset {listStep:0.##} (units), page offset {page.VerticalOffset:0}");

            innerViewer.ScrollToBottom();
            window.UpdateLayout();
            Wheel(innerItem, -120);
            window.UpdateLayout();
            yield return ("wheel at a list's end passes to the page", page.VerticalOffset > 0, $"page offset {page.VerticalOffset:0}");

            // Search result focus: a row far down the page is scrolled into view and outlined.
            page.ScrollToTop();
            var rows = new StackPanel();
            foreach (var i in Enumerable.Range(0, 80))
            {
                rows.Children.Add(new ContentControl
                {
                    Height = 40,
                    DataContext = new FocusRow("ROW " + i),
                    Content = new TextBlock { Text = "ROW " + i }
                });
            }
            stack.Children.Remove(filler);
            stack.Children.Add(rows);
            window.UpdateLayout();
            var found = SearchFocus.Reveal(page, "row 70");
            window.UpdateLayout();
            var target = (FrameworkElement)rows.Children[70];
            var y = target.TransformToAncestor(page).Transform(new Point(0, 0)).Y;
            var layer = System.Windows.Documents.AdornerLayer.GetAdornerLayer(target);
            var outlined = layer?.GetAdorners(target)?.Length > 0;
            yield return ("search result row is scrolled into view and outlined",
                found && y >= 0 && y + target.ActualHeight <= page.ViewportHeight && outlined,
                $"found={found}, row at {y:0} px of {page.ViewportHeight:0}, outlined={outlined}");
        }
        finally
        {
            window.Close();
        }
    }

    private sealed record FocusRow(string Name);

    private static void Wheel(UIElement target, int delta)
    {
        var args = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
        {
            RoutedEvent = UIElement.PreviewMouseWheelEvent
        };
        target.RaiseEvent(args);
        if (!args.Handled)
        {
            target.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent
            });
        }
    }

    private static ScrollViewer? FindViewer(DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer viewer)
            {
                return viewer;
            }
            if (FindViewer(child) is { } nested)
            {
                return nested;
            }
        }
        return null;
    }
}
