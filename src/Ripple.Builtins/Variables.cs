namespace Ripple.Builtins;

/// <summary>A program variable, global or component, as the runtime sees it.</summary>
public interface IVariable
{
    string Name { get; }
}

/// <summary>
/// Receives every write a running function makes (TRIGGERS_SPEC 6). The runtime records each write as a happening and as
/// the function's contribution to the variable's settled value.
/// </summary>
public interface IWriteSink
{
    /// <summary>A write that sets the variable (or one entity's entry, when <paramref name="entity"/> is given).</summary>
    void Set(IVariable variable, int? entity, object? old, object? value);

    /// <summary>A write that adds: <paramref name="apply"/> adds the same amount to any value.</summary>
    void Add(IVariable variable, int? entity, object? old, object? value, Func<object?, object?> apply);

    /// <summary>
    /// True while a definition is being evaluated (REACTIONS_SPEC 3.2): reads then see settled values, not the start of
    /// the instant.
    /// </summary>
    bool ReadsSettled { get; }

    /// <summary>The settled value of a variable (or entry) written this instant; false if it was not written.</summary>
    bool TrySettled(IVariable variable, int? entity, out object? value);

    /// <summary>The entries of a table written this instant, with their settled values (for enumerating in settled mode).</summary>
    IEnumerable<KeyValuePair<int, object?>> SettledEntries(IVariable table);
}

/// <summary>The runtime's view of a global variable.</summary>
public interface IGlobal : IVariable
{
    Type ValueType { get; }

    /// <summary>The committed value: what every function reads this instant (the start snapshot).</summary>
    object? Committed { get; set; }

    /// <summary>Whether the running function has written the variable.</summary>
    bool HasOwn { get; }

    /// <summary>The running function's own latest write.</summary>
    object? Own { get; }

    /// <summary>Forgets the running function's own writes (between invocations).</summary>
    void ClearOwn();

    IWriteSink? Sink { get; set; }
}

/// <summary>
/// A global variable (TRIGGERS_SPEC 3.1). Reads see the start snapshot, or the running function's own write once it has
/// made one (2.1). Writes go to the runtime, which settles them at the end of the instant.
/// </summary>
public sealed class GlobalVar<T> : IGlobal
{
    private T _committed;
    private T _own = default!;
    private bool _hasOwn;

    public GlobalVar(string name, T value)
    {
        Name = name;
        _committed = value;
    }

    public string Name { get; }
    public Type ValueType => typeof(T);
    public IWriteSink? Sink { get; set; }

    /// <summary>The value a function sees: its own write if it made one, otherwise the start of the instant.</summary>
    public T Value
    {
        get
        {
            if (_hasOwn) return _own;
            if (Sink is { ReadsSettled: true } sink && sink.TrySettled(this, null, out object? settled)) return (T)settled!;
            return _committed;
        }
        set => Set(value);
    }

    /// <summary>A write that sets the variable.</summary>
    public T Set(T value)
    {
        T? old = Value;
        _own = value;
        _hasOwn = true;
        Sink?.Set(this, null, old, value);
        return value;
    }

    /// <summary>A write that adds (<c>+=</c>, <c>-=</c>, <c>++</c>, <c>--</c>): <paramref name="op"/> combines a value with the amount.</summary>
    public T Add<TAmount>(TAmount amount, Func<T, TAmount, T> op)
    {
        T? old = Value;
        T? value = op(old, amount);
        _own = value;
        _hasOwn = true;
        Sink?.Add(this, null, old, value, v => op((T)v!, amount));
        return value;
    }

    public object? Committed
    {
        get => _committed;
        set => _committed = (T)value!;
    }

    public bool HasOwn => _hasOwn;
    public object? Own => _own;

    public void ClearOwn()
    {
        _hasOwn = false;
        _own = default!;
    }
}
