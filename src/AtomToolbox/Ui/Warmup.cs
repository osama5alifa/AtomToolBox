using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Atom.Toolbox.Infrastructure.Catalog;

namespace Atom.Toolbox.Desktop.Ui;

/// <summary>
/// Start work that does not need the window: the tweak catalog, and WPF's graphics and text parts,
/// which take about 100 ms the first time. Both run beside the main thread and end by themselves.
/// If one fails, the main thread does the same work again and reports the error.
/// </summary>
internal static class Warmup
{
    public static void Start()
    {
        _ = Task.Run(() =>
        {
            try
            {
                _ = CatalogResources.Tweaks;
            }
            catch (Exception)
            {
                // Reported by the main thread.
            }
        });

        var thread = new Thread(() =>
        {
            try
            {
                _ = RenderCapability.Tier;
                var text = new TextBlock { Text = "Ab 1", FontFamily = new FontFamily("Segoe UI"), TextWrapping = TextWrapping.Wrap };
                TextOptions.SetTextFormattingMode(text, TextFormattingMode.Display);
                text.Measure(new Size(200, 100));
            }
            catch (Exception)
            {
                // Reported by the main thread.
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        })
        {
            IsBackground = true,
            Name = "AtomToolBox.Warmup"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }
}
