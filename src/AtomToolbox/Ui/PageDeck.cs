using System.Windows;
using System.Windows.Controls;

namespace Atom.Toolbox.Desktop.Ui;

/// <summary>
/// Shows one page and keeps the views of the pages visited before, hidden. Showing a finished view
/// again takes about a millisecond; building it takes 50 to 250.
/// </summary>
public sealed class PageDeck : Grid
{
    public static readonly DependencyProperty PageProperty = DependencyProperty.Register(
        nameof(Page), typeof(object), typeof(PageDeck),
        new PropertyMetadata(null, (deck, e) => ((PageDeck)deck).Show(e.NewValue)));

    public object? Page
    {
        get => GetValue(PageProperty);
        set => SetValue(PageProperty, value);
    }

    /// <summary>Drops the hidden views. They are built again when their page is opened.</summary>
    public void DropHidden()
    {
        foreach (var view in Children.Cast<ContentControl>().Where(v => !ReferenceEquals(v.Content, Page)).ToArray())
        {
            Children.Remove(view);
            view.Content = null; // Ends the view's bindings to its page, which lives on.
        }
    }

    private void Show(object? page)
    {
        ContentControl? shown = null;
        foreach (ContentControl view in Children)
        {
            if (ReferenceEquals(view.Content, page))
            {
                shown = view;
            }
            else
            {
                view.Visibility = Visibility.Collapsed;
            }
        }

        if (shown is not null)
        {
            shown.Visibility = Visibility.Visible;
        }
        else if (page is not null)
        {
            Children.Add(new ContentControl { Content = page, Focusable = false });
        }
    }
}
