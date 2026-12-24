using System.Collections.Specialized;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace Atom.Toolbox.Desktop.Ui;

/// <summary>
/// A vertical list that builds its rows in small steps. One row costs WPF 2 to 3 ms, so a page with
/// 90 rows would freeze the window for a quarter of a second. This panel builds rows for a few
/// milliseconds, lets the window draw and answer the user, and goes on when it is idle.
/// Rows are finished from top to bottom, also when lists are nested, and stop while the page is hidden.
/// Finished rows stay, so scrolling never has to build anything.
/// </summary>
public sealed class RowPanel : VirtualizingPanel
{
    private const double FirstStepMs = 35; // About one screen of rows.
    private const double StepMs = 15;

    // All of this belongs to one UI thread; the self-test runs its own, hence ThreadStatic.
    [ThreadStatic] private static List<RowPanel>? _waiting;
    [ThreadStatic] private static bool _stepPlanned;
    [ThreadStatic] private static bool _passOpen;
    [ThreadStatic] private static long _passEnd;

    /// <summary>Rows with an index below this must exist; the others follow step by step.</summary>
    private int _built;

    public RowPanel()
    {
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                Waiting.Remove(this);
            }
            else if (_built < ItemCount)
            {
                WaitForStep();
            }
        };
    }

    private static List<RowPanel> Waiting => _waiting ??= [];

    /// <summary>True while a visible list still has rows to build.</summary>
    public static bool IsFilling => Waiting.Count > 0;

    private int ItemCount => ItemsControl.GetItemsOwner(this)?.Items.Count ?? 0;

    protected override Size MeasureOverride(Size availableSize)
    {
        OpenPass();
        var children = InternalChildren; // Also connects the generator.
        var room = new Size(availableSize.Width, double.PositiveInfinity);
        var size = new Size();
        var total = ItemCount;
        var index = 0;
        IItemContainerGenerator generator = ItemContainerGenerator;
        if (total > 0)
        {
            using (generator.StartAt(generator.GeneratorPositionFromIndex(0), GeneratorDirection.Forward, allowStartAtRealizedItem: true))
            {
                for (; index < total && (index < _built || index == 0 || Stopwatch.GetTimestamp() < _passEnd); index++)
                {
                    var row = (UIElement)generator.GenerateNext(out var isNew);
                    if (index >= children.Count)
                    {
                        AddInternalChild(row);
                    }
                    else if (!ReferenceEquals(children[index], row))
                    {
                        InsertInternalChild(index, row); // New or moved.
                    }
                    if (isNew)
                    {
                        generator.PrepareItemContainer(row);
                    }
                    row.Measure(room);
                    size.Width = Math.Max(size.Width, row.DesiredSize.Width);
                    size.Height += row.DesiredSize.Height;
                }
            }
        }

        _built = index;
        if (_built < total && IsVisible)
        {
            WaitForStep();
        }
        else
        {
            Waiting.Remove(this);
        }
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var top = 0d;
        foreach (UIElement row in InternalChildren)
        {
            row.Arrange(new Rect(0, top, Math.Max(finalSize.Width, row.DesiredSize.Width), row.DesiredSize.Height));
            top += row.DesiredSize.Height;
        }
        return finalSize;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        base.OnItemsChanged(sender, args);
        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Add:
                if (ItemContainerGenerator.IndexFromGeneratorPosition(args.Position) is var index && index < _built)
                {
                    _built += args.ItemCount;
                }
                break;
            case NotifyCollectionChangedAction.Remove:
                _built -= args.ItemUICount;
                Remove(args.Position, args.ItemUICount);
                break;
            case NotifyCollectionChangedAction.Replace:
                Remove(args.Position, args.ItemUICount);
                break;
            case NotifyCollectionChangedAction.Move:
                Remove(args.OldPosition, args.ItemUICount);
                break;
            case NotifyCollectionChangedAction.Reset:
                _built = 0;
                break;
        }
        InvalidateMeasure();
    }

    protected override void OnClearChildren()
    {
        base.OnClearChildren();
        _built = 0;
    }

    private void Remove(GeneratorPosition position, int count)
    {
        var first = position.Index + (position.Offset > 0 ? 1 : 0);
        if (count > 0 && first < InternalChildren.Count)
        {
            RemoveInternalChildRange(first, count);
        }
    }

    /// <summary>All lists drawn in the same layout pass share one time limit.</summary>
    private void OpenPass()
    {
        if (_passOpen)
        {
            return;
        }
        _passOpen = true;
        _passEnd = After(FirstStepMs);
        Dispatcher.BeginInvoke(() => _passOpen = false, DispatcherPriority.Loaded); // Runs right after layout and drawing.
    }

    private void WaitForStep()
    {
        if (!Waiting.Contains(this))
        {
            Waiting.Add(this);
        }
        if (!_stepPlanned)
        {
            _stepPlanned = true;
            Dispatcher.BeginInvoke(Step, DispatcherPriority.ContextIdle);
        }
    }

    private void Step()
    {
        _stepPlanned = false;
        if (Waiting.Count == 0)
        {
            return;
        }
        var next = Waiting[0];
        foreach (var other in Waiting)
        {
            if (!ReferenceEquals(other, next) && next.IsAncestorOf(other))
            {
                next = other; // Finish the list inside before the outer one goes on.
            }
        }
        _passOpen = true;
        _passEnd = After(StepMs);
        try
        {
            next.InvalidateMeasure();
            next.UpdateLayout();
        }
        finally
        {
            _passOpen = false;
        }
        if (Waiting.Count > 0)
        {
            Waiting[0].WaitForStep();
        }
    }

    private static long After(double milliseconds) =>
        Stopwatch.GetTimestamp() + (long)(milliseconds * Stopwatch.Frequency / 1000);
}
