using Atom.Toolbox.Domain.Common;
using Atom.Toolbox.Domain.Tweaks;

namespace Atom.Toolbox.Application.Abstractions;

/// <summary>Whether the app holds the settings a tweak replaced.</summary>
public enum TweakRecord
{
    None,
    Saved,

    /// <summary>A change or an undo stopped half-way (crash or error). Switching the tweak off finishes it.</summary>
    Unfinished
}

public interface ITweakExecutor
{
    TweakRecord GetRecord(TweakDefinition tweak);

    /// <summary>True when some tweak stopped half-way. One read of the undo record.</summary>
    bool AnyUnfinished();

    Task<OperationResult> ApplyAsync(TweakDefinition tweak, bool enable, IProgress<string>? log = null, CancellationToken cancellationToken = default);
    Task<TweakCheckResult> VerifyAsync(TweakDefinition tweak, CancellationToken cancellationToken = default);

    /// <summary>Live state of many tweaks, in the same order. Much cheaper than one call per tweak.</summary>
    Task<IReadOnlyList<TweakCheckResult>> VerifyManyAsync(IReadOnlyList<TweakDefinition> tweaks, IProgress<int>? progress = null, CancellationToken cancellationToken = default);
}

public interface ITweakStateStore
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    bool IsOn(string pageId, string tweakId);
    void Set(string pageId, string tweakId, bool isOn);
    int ActiveCount { get; }
    IReadOnlyDictionary<string, bool> Snapshot();
    void Clear();

    /// <summary>Writes pending changes immediately (called on exit).</summary>
    void Flush();
}

public sealed record TweakToggleResult(bool Ok, bool Enabled, string? Error = null);

public interface ITweakService
{
    /// <summary>A question the user must answer before this switch, or null. Texts are for a Yes/No box.</summary>
    Task<string?> QuestionAsync(TweakDefinition tweak, bool enable);

    /// <summary>Shows changes that a crash left half-done as ON, so they can be switched off. Returns their names.</summary>
    IReadOnlyList<string> RecoverUnfinished();

    Task<TweakToggleResult> ToggleAsync(TweakPage page, TweakDefinition tweak, bool enable, IProgress<string>? log = null, CancellationToken cancellationToken = default);
    Task<TweakCheckResult> VerifyAsync(TweakDefinition tweak, CancellationToken cancellationToken = default);
    Task<int> VerifyPageAsync(TweakPage page, IProgress<int>? progress = null, CancellationToken cancellationToken = default);
    bool IsOn(TweakPage page, TweakDefinition tweak);
}
