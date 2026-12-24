using Atom.Toolbox.Application.Abstractions;

namespace Atom.Toolbox.Infrastructure.State;

/// <summary>
/// Tweak on/off memory, keyed by "page/tweak". A page scan can change dozens of entries in one
/// burst, so writes are delayed by 700 ms and merged. <see cref="Flush"/> writes at once; the app
/// calls it on exit so a quick close never loses a change.
/// </summary>
public sealed class TweakStateStore : ITweakStateStore, IDisposable
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(700);

    private readonly object _gate = new();
    private readonly object _writeGate = new();
    private readonly Dictionary<string, bool> _states;
    private readonly string _path;
    private readonly Timer _saveTimer;
    private bool _dirty;

    public TweakStateStore(IEnvironmentService environment)
    {
        _path = Path.Combine(environment.LocalAppDataDirectory, "tweak-state.json");
        _states = JsonFile.Read<Dictionary<string, bool>>(_path, []);
        _saveTimer = new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public int ActiveCount
    {
        get
        {
            lock (_gate)
            {
                return _states.Count(kv => kv.Value);
            }
        }
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public bool IsOn(string pageId, string tweakId)
    {
        lock (_gate)
        {
            return _states.TryGetValue(Key(pageId, tweakId), out var value) && value;
        }
    }

    public void Set(string pageId, string tweakId, bool isOn)
    {
        lock (_gate)
        {
            _states[Key(pageId, tweakId)] = isOn;
            ScheduleSave();
        }
    }

    public IReadOnlyDictionary<string, bool> Snapshot()
    {
        lock (_gate)
        {
            return new Dictionary<string, bool>(_states);
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _states.Clear();
            ScheduleSave();
        }
    }

    /// <summary>Writes pending changes now. Safe to call from any thread, any number of times.</summary>
    public void Flush()
    {
        // The write lock keeps two flushes from writing out of order.
        lock (_writeGate)
        {
            Dictionary<string, bool> copy;
            lock (_gate)
            {
                if (!_dirty)
                {
                    return;
                }
                copy = new Dictionary<string, bool>(_states);
                _dirty = false;
            }
            if (!JsonFile.Write(_path, copy))
            {
                lock (_gate)
                {
                    _dirty = true; // Tried again with the next change and when the app closes.
                }
            }
        }
    }

    public void Dispose()
    {
        _saveTimer.Dispose();
        Flush();
    }

    private void ScheduleSave()
    {
        _dirty = true;
        _saveTimer.Change(SaveDelay, Timeout.InfiniteTimeSpan);
    }

    private static string Key(string pageId, string tweakId) => pageId + "/" + tweakId;
}
