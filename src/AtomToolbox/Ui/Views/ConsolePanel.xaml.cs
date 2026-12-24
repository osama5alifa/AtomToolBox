using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Atom.Toolbox.Desktop.ViewModels.Items;

namespace Atom.Toolbox.Desktop.Views;

public partial class ConsolePanel : UserControl
{
    public ConsolePanel()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    /// <summary>Weak events: the page lives longer than its view and must not keep an old view in memory.</summary>
    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is ConsoleViewModel old)
        {
            PropertyChangedEventManager.RemoveHandler(old, OnTextChanged, nameof(ConsoleViewModel.Text));
        }
        if (e.NewValue is ConsoleViewModel log)
        {
            PropertyChangedEventManager.AddHandler(log, OnTextChanged, nameof(ConsoleViewModel.Text));
        }
    }

    private void OnTextChanged(object? sender, PropertyChangedEventArgs e) => Dispatcher.BeginInvoke(() => Scroller.ScrollToEnd());
}
