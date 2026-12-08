using System.Collections.Immutable;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Runtime;

/// <summary>
/// Definitions at run time (REACTIONS_SPEC 3.2, 3.3): each is recomputed at its place in the schedule when something it
/// reads was written, changed or delivered this instant, reading settled values; a changed value is recorded like a set
/// by its definition, so it settles, commits and fires change triggers like any variable. Definitions are computed before
/// the first instant and after a reload, and per-entity definitions follow the entities they apply to.
/// </summary>
public sealed partial class RippleRuntime
{
    private void NewWrite(WriteKey key, IVariable variable)
    {
        _writes[key] = new WriteState(variable, CommittedValue(variable, key.Entity));
        if (!_writtenKeys.TryGetValue(key.Variable, out List<WriteKey>? keys)) _writtenKeys[key.Variable] = keys = [];
        keys.Add(key);
    }

    /// <summary>Records a definition's new value for a variable or entry (no happening: definitions are not written).</summary>
    private void Define(IVariable target, int? entity, object? value)
    {
        WriteKey key = new WriteKey(target.Name, entity);
        if (!_writes.ContainsKey(key)) NewWrite(key, target);
        _writes[key].Add(new Contrib(DefinitionWriter, -1, false, value, null));
    }

    private void RunDefinition(DefinitionStep step)
    {
        DefinitionDecl d = step.Decl;
        if (IsView(d.Variable)) return; // computed only when the editor asks (EvaluateView)
        bool forced = _forced.ContainsKey(new WriteKey(d.Variable, null));
        if (!forced && !d.Reads.Any(_dirty.Contains)) return;
        _definitionDepth[d.Variable] = d.Reads.Select(VariableDepth).DefaultIfEmpty(0).Max();
        if (CallTrace.On) CallTrace.Invocation($"define {d.Variable}");
        _recomputed.Add(d.Variable);
        bool changed = false;
        _readSettled = true;
        try
        {
            if (step.Evaluate is { } evaluate)
            {
                object? value = Normalize(d, evaluate());
                if (!Equals(CommittedValue(step.Target, null), value))
                {
                    Define(step.Target, null, value);
                    changed = true;
                }
            }
            else if (step.EvaluateFor is { } evaluateFor && step.Domain is { } domain)
            {
                ComponentTable table = (ComponentTable)step.Target;
                foreach (Entity e in domain())
                {
                    object? value = evaluateFor(e);
                    if (Equals(CommittedValue(table, e.Id), value) && table.HasLive(e.Id)) continue;
                    Define(table, e.Id, value);
                    changed = true;
                }
            }
        }
        catch (Exception ex) when (!Options.ThrowOnListenerError)
        {
            ReportDefinitionError(d, ex);
        }
        finally
        {
            _readSettled = false;
        }
        if (changed) _dirty.Add(d.Variable);
    }

    private static object? Normalize(DefinitionDecl d, object? value) =>
        value is null && d.Variable == BuiltinNames.Screen ? DrawList.Empty : value;

    private void ReportDefinitionError(DefinitionDecl d, Exception ex)
    {
        if (ex is System.Reflection.TargetInvocationException { InnerException: { } inner }) ex = inner;
        if (!_failedListeners.Add("definition:" + d.Variable)) return;
        _runtimeDiagnostics.Add(new RippleDiagnostic(Severity.Error, Codes.RuntimeError,
            $"{ex.GetType().Name} in the definition of '{d.Variable}' on frame {FrameCount}: {ex.Message}. It keeps its last value.", d.Fragment));
    }

    /// <summary>
    /// Computes every definition from the committed state and makes the result committed (before the first instant, and
    /// after a reload or a restore under another program). With <paramref name="deliver"/>, values that are new or differ
    /// are delivered as changes in the next instant (REACTIONS_SPEC 3.4).
    /// </summary>
    private void PrimeDefinitions(bool deliver, IReadOnlyCollection<string> initialized, IEnumerable<string>? changed = null)
    {
        // After a host edit only what depends on the edited variables is recomputed, following the schedule (definitions
        // come after what they read), so a definition that rebuilds an expensive or reference-typed value is left alone.
        HashSet<string>? dirty = changed is null ? null : new HashSet<string>(changed, StringComparer.Ordinal);
        foreach (DefinitionStep step in _steps.OfType<DefinitionStep>())
        {
            DefinitionDecl d = step.Decl;
            if (IsView(d.Variable)) continue;
            if (dirty is not null)
            {
                if (!d.Reads.Any(dirty.Contains)) continue;
                dirty.Add(d.Variable);
            }
            try
            {
                if (step.Evaluate is { } evaluate)
                {
                    object? old = CommittedValue(step.Target, null);
                    object? value = Normalize(d, evaluate());
                    ((IGlobal)step.Target).Committed = value;
                    if (deliver && (initialized.Contains(d.Variable) || !Equals(old, value)))
                        DeliverDefinitionChange(new PendingTrigger(d.Variable, null, initialized.Contains(d.Variable) ? null : old, value, Init, Write: false, Change: true));
                }
                else if (step.EvaluateFor is { } evaluateFor && step.Domain is { } domain)
                {
                    ComponentTable table = (ComponentTable)step.Target;
                    List<KeyValuePair<int, object?>> values = new List<KeyValuePair<int, object?>>();
                    foreach (Entity e in domain())
                    {
                        object? value = evaluateFor(e);
                        values.Add(KeyValuePair.Create(e.Id, value));
                        bool had = table.Live.TryGetValue(e.Id, out object? old);
                        if (deliver && (!had || !Equals(old, value)))
                            DeliverDefinitionChange(new PendingTrigger(d.Variable, e.Id, had ? old : null, value, Init, Write: false, Change: true));
                    }
                    table.ReplaceLive(ImmutableSortedDictionary.CreateRange(values));
                }
            }
            catch (Exception ex) when (!Options.ThrowOnListenerError)
            {
                ReportDefinitionError(d, ex);
            }
        }
    }

    /// <summary>
    /// A definition's value changed outside an instant: delivered as a change next instant. Several host edits between two
    /// instants make one change from the first old value to the last new one, and none if they cancel out.
    /// </summary>
    private void DeliverDefinitionChange(PendingTrigger change)
    {
        int existing = _pending.FindIndex(p => p.Writer == Init && !p.Write && p.Variable == change.Variable && p.Entity == change.Entity);
        if (existing < 0)
        {
            _pending.Add(change);
            return;
        }
        PendingTrigger merged = _pending[existing] with { New = change.New };
        if (merged.Old is not null && Equals(merged.Old, merged.New)) _pending.RemoveAt(existing);
        else _pending[existing] = merged;
    }

    /// <summary>
    /// After a host edit (a debugger or test changing state between instants): definitions follow at once, so the next
    /// instant reads values that match the edited state, and the changes are delivered then.
    /// </summary>
    private void AfterHostEdit(IEnumerable<string>? changed)
    {
        if (_editDepth > 0) return;
        PrimeDefinitions(deliver: Started, [], changed);
    }

    /// <summary>
    /// After spawns, destroys and removals the committed state has new members: definitions that read a table whose
    /// membership changed are recomputed from it, in schedule order, so no definition is left stale (a count that is now
    /// wrong). Per-entity definitions start to apply to entities that now have all their inputs and stop applying to those
    /// that lost one. Every new or changed value is delivered as a change next instant (3.4).
    /// </summary>
    private void UpdateDefinitionDomains(List<PendingTrigger> next, HashSet<string> changed, IEnumerable<string> membership)
    {
        HashSet<string> touched = new HashSet<string>(membership, StringComparer.Ordinal);
        if (touched.Count > 0) touched.Add(BuiltinNames.Entities);
        if (touched.Count == 0) return;
        foreach (DefinitionStep step in _steps.OfType<DefinitionStep>())
        {
            DefinitionDecl d = step.Decl;
            if (IsView(d.Variable)) continue;
            bool stale = d.Reads.Any(touched.Contains);
            try
            {
                if (step.Evaluate is { } evaluate)
                {
                    if (!stale) continue;
                    IGlobal global = (IGlobal)step.Target;
                    object? old = global.Committed;
                    object? value = Normalize(d, evaluate());
                    if (Equals(old, value)) continue;
                    global.Committed = value;
                    next.Add(new PendingTrigger(d.Variable, null, old, value, DefinitionWriter, Write: false, Change: true));
                    changed.Add(d.Variable);
                    touched.Add(d.Variable);
                }
                else if (step.EvaluateFor is { } evaluateFor && step.Domain is { } domain)
                {
                    ComponentTable table = (ComponentTable)step.Target;
                    IReadOnlyList<Entity> members = domain();
                    HashSet<int> current = members.Select(e => e.Id).ToHashSet();
                    bool any = false;
                    foreach (int id in table.LiveIds.Where(id => !current.Contains(id)).ToList())
                    {
                        table.Purge(id);
                        any = true;
                    }
                    foreach (Entity e in members)
                    {
                        bool had = table.Live.TryGetValue(e.Id, out object? old);
                        if (had && !stale) continue;
                        object? value = evaluateFor(e);
                        if (had && Equals(old, value)) continue;
                        table.SetLiveDirect(e.Id, value);
                        next.Add(new PendingTrigger(d.Variable, e.Id, had ? old : null, value, had ? DefinitionWriter : Spawned, Write: false, Change: true));
                        any = true;
                    }
                    if (!any) continue;
                    changed.Add(d.Variable);
                    touched.Add(d.Variable);
                }
            }
            catch (Exception ex) when (!Options.ThrowOnListenerError)
            {
                ReportDefinitionError(d, ex);
            }
        }
    }

    /// <summary>How deep in the instant's chain of causes a definition was recomputed: as deep as the writes it read.</summary>
    private readonly Dictionary<string, int> _definitionDepth = new(StringComparer.Ordinal);

    /// <summary>The deepest invocation that wrote a variable this instant (0 for the world and deliveries).</summary>
    private int VariableDepth(string variable) =>
        _writtenKeys.TryGetValue(variable, out List<WriteKey>? keys) ? keys.Select(k => DepthOf(_writes[k], variable)).DefaultIfEmpty(0).Max() : 0;

    private int DepthOf(WriteState w, string variable) =>
        w.Contributions.Count == 0 ? 0 : w.Contributions.Max(c => c.Invocation >= 0 ? _depths[c.Invocation] : _definitionDepth.GetValueOrDefault(variable));

    // ------------------------------------------------------------------ IWriteSink: settled reads

    bool IWriteSink.ReadsSettled => _readSettled;

    bool IWriteSink.TrySettled(IVariable variable, int? entity, out object? value)
    {
        if (_writes.TryGetValue(new WriteKey(variable.Name, entity), out WriteState? w))
        {
            value = w.Settled;
            return true;
        }
        value = null;
        return false;
    }

    IEnumerable<KeyValuePair<int, object?>> IWriteSink.SettledEntries(IVariable table)
    {
        if (!_writtenKeys.TryGetValue(table.Name, out List<WriteKey>? keys)) yield break;
        foreach (WriteKey key in keys)
            if (key.Entity is int id && Entities.IsLive(id)) yield return KeyValuePair.Create(id, _writes[key].Settled);
    }
}
