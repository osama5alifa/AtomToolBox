using System.Windows;

namespace Atom.Toolbox.Desktop.Ui;

/// <summary>A Yes/No question with "No" as the default, for changes the user should think about.</summary>
internal static class Confirm
{
    /// <summary>Tests replace this, so no window opens.</summary>
    public static Func<string, bool> Ask { get; set; } = text =>
        MessageBox.Show(text, "Atom ToolBox", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
}
