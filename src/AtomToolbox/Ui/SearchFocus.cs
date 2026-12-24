using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Atom.Toolbox.Desktop.Ui;

/// <summary>
/// After a search result opens its page: finds the row whose view model has that Name,
/// scrolls it to the upper third of the page and draws a fading outline around it.
/// </summary>
public static class SearchFocus
{
    public static bool Reveal(FrameworkElement root, string name)
    {
        var row = FindRow(root, name);
        if (row is null)
        {
            return false;
        }

        if (FindAncestor<ScrollViewer>(row) is { } viewer)
        {
            SmoothScroll.Cancel(viewer);
            var top = row.TransformToAncestor(viewer).Transform(new Point(0, 0)).Y + viewer.VerticalOffset;
            viewer.ScrollToVerticalOffset(Math.Clamp(top - viewer.ViewportHeight / 3, 0, viewer.ScrollableHeight));
        }
        else
        {
            row.BringIntoView();
        }

        if (AdornerLayer.GetAdornerLayer(row) is { } layer)
        {
            var adorner = new HighlightAdorner(row);
            layer.Add(adorner);
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(1800))
            {
                BeginTime = TimeSpan.FromMilliseconds(700),
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
            };
            fade.Completed += (_, _) => layer.Remove(adorner);
            adorner.BeginAnimation(UIElement.OpacityProperty, fade);
        }
        return true;
    }

    /// <summary>The outermost visible element whose DataContext is a row with this Name.</summary>
    private static FrameworkElement? FindRow(DependencyObject parent, string name)
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement { IsVisible: true } element &&
                element.DataContext is { } context &&
                !ReferenceEquals(context, (parent as FrameworkElement)?.DataContext) &&
                context.GetType().GetProperty("Name")?.GetValue(context) is string rowName &&
                string.Equals(rowName, name, StringComparison.OrdinalIgnoreCase))
            {
                return element;
            }
            if (child is UIElement { Visibility: not Visibility.Visible })
            {
                continue;
            }
            if (FindRow(child, name) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        for (current = current is null ? null : VisualTreeHelper.GetParent(current); current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is T match)
            {
                return match;
            }
        }
        return null;
    }

    private sealed class HighlightAdorner(UIElement element) : Adorner(element)
    {
        protected override void OnRender(DrawingContext context)
        {
            var brush = System.Windows.Application.Current?.TryFindResource("Text") as Brush ?? Brushes.White;
            var pen = new Pen(brush, 1.5);
            pen.Freeze();
            var fill = brush.CloneCurrentValue();
            fill.Opacity = 0.06;
            context.DrawRectangle(fill, pen, new Rect(AdornedElement.RenderSize).Inflated(-0.75, -0.75));
        }
    }
}

internal static class RectExtensions
{
    public static Rect Inflated(this Rect rect, double x, double y)
    {
        rect.Inflate(x, y);
        return rect;
    }
}
