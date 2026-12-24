using System.Windows;
using System.Windows.Controls;

namespace Atom.Toolbox.Desktop.Ui;

/// <summary>
/// Every visit starts at the top of the page. The shell keeps the views of visited pages, so
/// without this a page would come back scrolled to where it was left.
/// </summary>
public static class ScrollReset
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled",
        typeof(bool),
        typeof(ScrollReset),
        new PropertyMetadata(false, OnChanged));

    public static void SetIsEnabled(DependencyObject element, bool value) =>
        element.SetValue(IsEnabledProperty, value);

    public static bool GetIsEnabled(DependencyObject element) =>
        (bool)element.GetValue(IsEnabledProperty);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer viewer)
        {
            return;
        }

        viewer.IsVisibleChanged -= OnVisibleChanged;
        if (e.NewValue is true)
        {
            viewer.IsVisibleChanged += OnVisibleChanged;
        }
    }

    private static void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is ScrollViewer viewer)
        {
            SmoothScroll.Cancel(viewer);
            viewer.ScrollToTop(); // Done by the next layout, so before the page is drawn.
            viewer.ScrollToLeftEnd();
        }
    }
}
