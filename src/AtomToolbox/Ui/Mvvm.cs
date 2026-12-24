using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace Atom.Toolbox.Desktop.Ui;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Raise(propertyName);
        return true;
    }

    protected void Raise([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

/// <summary>Synchronous command with optional re-entrancy guard and UI exception funnel.</summary>
public sealed class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Func<object?, bool>? _canExecute;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute is null ? null : _ => canExecute())
    {
    }

    public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;

    public void Execute(object? parameter)
    {
        try
        {
            _execute(parameter);
        }
        catch (Exception ex)
        {
            AppLog.Error("command", ex);
        }
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// Async command that disables itself while running. Every failure is logged; optional
/// handlers surface user-facing errors through the shell toast.
/// </summary>
public sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<object?, Task> _execute;
    private readonly Func<object?, bool>? _canExecute;
    private readonly Action<Exception>? _onError;
    private bool _running;

    public AsyncRelayCommand(Func<Task> execute, Func<bool>? canExecute = null, Action<Exception>? onError = null)
        : this(_ => execute(), canExecute is null ? null : _ => canExecute(), onError)
    {
    }

    public AsyncRelayCommand(Func<object?, Task> execute, Func<object?, bool>? canExecute = null, Action<Exception>? onError = null)
    {
        _execute = execute;
        _canExecute = canExecute;
        _onError = onError;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => !_running && (_canExecute?.Invoke(parameter) ?? true);

    public async void Execute(object? parameter)
    {
        if (_running)
        {
            return;
        }

        _running = true;
        RaiseCanExecuteChanged();
        try
        {
            await _execute(parameter);
        }
        catch (OperationCanceledException)
        {
            // Commands may be cancelled by navigation; not an error.
        }
        catch (Exception ex)
        {
            AppLog.Error("async-command", ex);
            _onError?.Invoke(ex);
        }
        finally
        {
            _running = false;
            RaiseCanExecuteChanged();
        }
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>Runs an action once typing pauses, so a filter does not rebuild its list per key.</summary>
public sealed class Debouncer
{
    private readonly System.Windows.Threading.DispatcherTimer _timer;

    public Debouncer(Action action, int milliseconds = 150)
    {
        _timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            action();
        };
    }

    public void Trigger()
    {
        _timer.Stop();
        _timer.Start();
    }
}

/// <summary>
/// File log for diagnostics; never throws into the UI. At 1 MB app.log becomes app.old.log and a
/// new file starts, so the logs never use more than about 2 MB.
/// </summary>
public static class AppLog
{
    private const long MaxBytes = 1024 * 1024;
    private static readonly object Gate = new();
    private static readonly StringBuilder Waiting = new();

    public static string LogDirectory { get; } = ResolveLogDirectory();

    private static string ResolveLogDirectory()
    {
        var root = Atom.Toolbox.Infrastructure.SystemInfo.TestMode.Variable("ATOM_DATA_ROOT");
        if (!string.IsNullOrWhiteSpace(root))
        {
            return Path.Combine(root, "AtomToolBox", "logs");
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AtomToolBox", "logs");
    }

    /// <summary>Written at once, together with the notes that still wait: the app may be about to end.</summary>
    public static void Error(string context, Exception exception)
    {
        Add($"[{DateTimeOffset.Now:O}] {context}:{Environment.NewLine}{exception}{Environment.NewLine}");
        Flush();
    }

    /// <summary>Written by another thread, so the window never waits for the disk.</summary>
    public static void Info(string message)
    {
        if (Add($"[{DateTimeOffset.Now:O}] {message}{Environment.NewLine}"))
        {
            _ = Task.Run(Flush);
        }
    }

    /// <summary>True for the first line that waits.</summary>
    private static bool Add(string line)
    {
        lock (Waiting)
        {
            Waiting.Append(line);
            return Waiting.Length == line.Length;
        }
    }

    public static void Flush()
    {
        lock (Gate)
        {
            string text;
            lock (Waiting)
            {
                text = Waiting.ToString();
                Waiting.Clear();
            }
            if (text.Length == 0)
            {
                return;
            }
            try
            {
                Directory.CreateDirectory(LogDirectory);
                Append(Path.Combine(LogDirectory, "app.log"), text, MaxBytes);
            }
            catch (Exception)
            {
                // Logging must never crash the application.
            }
        }
    }

    internal static void Append(string file, string text, long maxBytes)
    {
        Atom.Toolbox.Infrastructure.Security.Links.Refuse(file, Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(file)!)!)!);
        var info = new FileInfo(file);
        if (info.Exists && info.Length >= maxBytes)
        {
            File.Move(file, Path.ChangeExtension(file, ".old.log"), overwrite: true);
        }
        File.AppendAllText(file, text);
    }
}
