namespace Ripple.Runtime;

/// <summary>One committed change of a variable (or of one entity's value): the frame, the new value, and who wrote it.</summary>
public sealed record Change(long Frame, int? Entity, object? Value, string By);

/// <summary>
/// The long, sparse history next to the frame ring: every change of every variable, the last <see cref="PerVariable"/> per
/// variable. A variable that changes rarely (a unit's plan, an owner) is covered far further back than the ring's 600
/// frames, which is what "why has this been stuck for two minutes" needs. Values are the immutable state values themselves,
/// so a change costs one reference. A timeline cut by an edit in the past drops its later changes.
/// </summary>
public sealed class ChangeLog
{
    public const int PerVariable = 4096;
    private readonly Dictionary<string, List<Change>> _changes = new(StringComparer.Ordinal);

    /// <summary>The newest frame recorded: frames at or before it are not recorded again when history recomputes them.</summary>
    public long Head { get; private set; } = -1;

    internal void Add(string variable, Change change)
    {
        if (!_changes.TryGetValue(variable, out List<Change>? list)) _changes[variable] = list = [];
        list.Add(change);
        if (list.Count > PerVariable * 2) list.RemoveRange(0, list.Count - PerVariable);
        // A global that changes nearly every frame is as well covered by the ring, and its values can be big: only as many as that.
        else if (change.Entity is null && list.Count > TraceBuffer.DefaultCapacity * 2 && change.Frame - list[^TraceBuffer.DefaultCapacity].Frame < TraceBuffer.DefaultCapacity * 2)
            list.RemoveRange(0, list.Count - TraceBuffer.DefaultCapacity);
    }

    internal void EndFrame(long frame) => Head = Math.Max(Head, frame);

    /// <summary>Forgets the changes after <paramref name="frame"/> (the timeline after it was cut).</summary>
    internal void TruncateAfter(long frame)
    {
        if (Head <= frame) return;
        foreach (List<Change> list in _changes.Values)
        {
            int keep = list.Count;
            while (keep > 0 && list[keep - 1].Frame > frame) keep--;
            if (keep < list.Count) list.RemoveRange(keep, list.Count - keep);
        }
        Head = frame;
    }

    /// <summary>
    /// The changes of a variable, oldest first, at most <paramref name="limit"/> of the newest: all of them, or one entity's
    /// (with <paramref name="entity"/>), up to <paramref name="before"/> (inclusive) when given.
    /// </summary>
    public IReadOnlyList<Change> Of(string variable, int? entity = null, int limit = 200, long? before = null)
    {
        if (!_changes.TryGetValue(variable, out List<Change>? list)) return [];
        List<Change> picked = new List<Change>();
        for (int i = list.Count - 1; i >= 0 && picked.Count < limit; i--)
        {
            Change c = list[i];
            if (entity is int e && c.Entity != e) continue;
            if (before is long b && c.Frame > b) continue;
            picked.Add(c);
        }
        picked.Reverse();
        return picked;
    }

    /// <summary>The oldest frame still covered for a variable (-1: no changes recorded).</summary>
    public long OldestFrame(string variable) => _changes.TryGetValue(variable, out List<Change>? list) && list.Count > 0 ? list[Math.Max(0, list.Count - PerVariable)].Frame : -1;

    internal void Clear()
    {
        _changes.Clear();
        Head = -1;
    }
}
