using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Atom.Toolbox.Desktop.Ui;

/// <summary>
/// Wheel scrolling for every page.
/// The wheel is taken at the window (PreviewMouseWheel) and given to the innermost scroll area
/// under the mouse that can still move in that direction. So a text box, a short list or a list
/// that reached its end never swallows the wheel: the page scrolls instead. With smooth scrolling
/// on, a single CompositionTarget.Rendering subscription eases every active area; with it off,
/// the same target is applied at once.
/// </summary>
public static class SmoothScroll
{
    private const double PixelsPerNotch = 138; // 120 wheel units -> 138 px, about 3 text lines.
    private const double Epsilon = 0.01;

    private sealed class ScrollState
    {
        public double Target;
        public double Position;
        public double Applied;
        public double PixelsPerUnit = 1;
        public long LastTicks;
    }

    private static readonly Dictionary<ScrollViewer, ScrollState> Active = new();
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static Func<bool> _enabled = static () => true;
    private static bool _handlerInstalled;
    private static bool _rendering;

    public static void Enable(Func<bool> enabled)
    {
        _enabled = enabled;
        if (_handlerInstalled)
        {
            return;
        }

        _handlerInstalled = true;
        EventManager.RegisterClassHandler(
            typeof(Window),
            UIElement.PreviewMouseWheelEvent,
            new MouseWheelEventHandler(OnPreviewMouseWheel));
    }

    /// <summary>Stops any running animation on <paramref name="viewer"/> (page change, programmatic scroll).</summary>
    public static void Cancel(ScrollViewer viewer)
    {
        if (Active.Remove(viewer))
        {
            viewer.Unloaded -= OnViewerUnloaded;
        }
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || e.Delta == 0 || (Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            return;
        }

        var viewer = FindTarget(e.OriginalSource as DependencyObject, e.Delta);
        if (viewer is null)
        {
            return;
        }

        e.Handled = true;
        Scroll(viewer, e.Delta);
    }

    private static ScrollViewer? FindTarget(DependencyObject? element, int delta)
    {
        for (var current = element; current is not null; current = Parent(current))
        {
            if (current is ScrollViewer viewer && CanScroll(viewer, delta))
            {
                return viewer;
            }
        }
        return null;
    }

    private static DependencyObject? Parent(DependencyObject element) =>
        element is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(element) ?? LogicalTreeHelper.GetParent(element)
            : LogicalTreeHelper.GetParent(element);

    private static bool CanScroll(ScrollViewer viewer, int delta)
    {
        if (!viewer.IsVisible || viewer.ScrollableHeight <= Epsilon ||
            viewer.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled)
        {
            return false;
        }

        var offset = Active.TryGetValue(viewer, out var state) ? state.Target : viewer.VerticalOffset;
        return delta > 0 ? offset > Epsilon : offset < viewer.ScrollableHeight - Epsilon;
    }

    /// <summary>
    /// Lists that scroll by item (CanContentScroll with a virtualizing panel) report offsets in
    /// items, not pixels. Their viewport is a handful of items tall, so pixels per unit is large.
    /// </summary>
    private static double PixelsPerUnit(ScrollViewer viewer)
    {
        if (!viewer.CanContentScroll || viewer.ViewportHeight <= 0 || viewer.ActualHeight <= 0)
        {
            return 1;
        }
        var ratio = viewer.ActualHeight / viewer.ViewportHeight;
        return ratio > 1.5 ? ratio : 1;
    }

    private static void Scroll(ScrollViewer viewer, int delta)
    {
        var perUnit = PixelsPerUnit(viewer);
        var step = delta / 120.0 * PixelsPerNotch / perUnit;

        if (!_enabled())
        {
            Cancel(viewer);
            viewer.ScrollToVerticalOffset(Math.Clamp(viewer.VerticalOffset - step, 0, viewer.ScrollableHeight));
            return;
        }

        if (!Active.TryGetValue(viewer, out var state))
        {
            state = new ScrollState
            {
                Position = viewer.VerticalOffset,
                Target = viewer.VerticalOffset,
                Applied = viewer.VerticalOffset
            };
            Active[viewer] = state;
            viewer.Unloaded += OnViewerUnloaded;
        }

        state.PixelsPerUnit = perUnit;
        state.Target = Math.Clamp(state.Target - step, 0, viewer.ScrollableHeight);
        state.LastTicks = Clock.ElapsedTicks;

        if (!_rendering)
        {
            _rendering = true;
            CompositionTarget.Rendering += OnRendering;
        }
    }

    private static void OnRendering(object? sender, EventArgs e)
    {
        if (Active.Count == 0)
        {
            StopRendering();
            return;
        }

        var now = Clock.ElapsedTicks;
        List<ScrollViewer>? finished = null;

        foreach (var (viewer, state) in Active)
        {
            // Someone else moved the area (scrollbar drag, keyboard, page reset): stop animating it.
            var tolerance = 1.5 / state.PixelsPerUnit;
            if (Math.Abs(viewer.VerticalOffset - state.Applied) > tolerance &&
                state.Applied <= viewer.ScrollableHeight + tolerance)
            {
                (finished ??= []).Add(viewer);
                continue;
            }

            var elapsed = (now - state.LastTicks) / (double)Stopwatch.Frequency;
            state.LastTicks = now;
            if (elapsed <= 0)
            {
                continue;
            }

            // Content can shrink while animating (filtering, collapsed sections).
            state.Target = Math.Clamp(state.Target, 0, viewer.ScrollableHeight);

            // Exponential smoothing is frame-rate independent (60/120/144 Hz).
            var factor = 1 - Math.Exp(-18 * Math.Min(elapsed, 0.05));
            state.Position += (state.Target - state.Position) * factor;

            if (Math.Abs(state.Target - state.Position) * state.PixelsPerUnit < 0.25)
            {
                state.Position = state.Target;
                (finished ??= []).Add(viewer);
            }

            viewer.ScrollToVerticalOffset(state.Position);
            state.Applied = state.Position;
        }

        if (finished is not null)
        {
            foreach (var viewer in finished)
            {
                Cancel(viewer);
            }
        }

        if (Active.Count == 0)
        {
            StopRendering();
        }
    }

    private static void OnViewerUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is ScrollViewer viewer)
        {
            Cancel(viewer);
        }
    }

    private static void StopRendering()
    {
        if (!_rendering)
        {
            return;
        }

        CompositionTarget.Rendering -= OnRendering;
        _rendering = false;
    }
}
