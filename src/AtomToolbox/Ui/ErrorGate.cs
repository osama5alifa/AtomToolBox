namespace Atom.Toolbox.Desktop.Ui;

/// <summary>
/// What happens after an unexpected error in the window. The first one is shown, the next ones are
/// only logged, and an error that comes back on every frame closes the app instead of filling the
/// log and the screen.
/// </summary>
internal sealed class ErrorGate
{
    internal enum Answer { Show, Log, Ignore, Close }

    private const int LoggedPerPeriod = 20;
    private const int EndlessPerPeriod = 100;
    private static readonly TimeSpan Period = TimeSpan.FromSeconds(10);
    private readonly Queue<DateTime> _recent = new();
    private bool _shown;

    public Answer Next(DateTime now)
    {
        while (_recent.TryPeek(out var oldest) && now - oldest > Period)
        {
            _recent.Dequeue();
        }
        _recent.Enqueue(now);

        if (_recent.Count >= EndlessPerPeriod)
        {
            return Answer.Close;
        }
        if (!_shown)
        {
            _shown = true;
            return Answer.Show;
        }
        return _recent.Count <= LoggedPerPeriod ? Answer.Log : Answer.Ignore;
    }
}
