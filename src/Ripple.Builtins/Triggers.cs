namespace Ripple.Builtins;

/// <summary>
/// An on-set trigger parameter (TRIGGERS_SPEC 3.3): the function runs once for every write to the variable named like the
/// parameter, even a write of the same value. <see cref="Value"/> is what was written; <see cref="Old"/> is the value it
/// replaced, as the writer saw it.
/// </summary>
public readonly record struct Written<T>(T Value, T Old);

/// <summary>
/// An on-change trigger parameter (TRIGGERS_SPEC 3.3): the function runs once when the variable named like the parameter
/// settles to a value different from the one it had at the start of the instant. <see cref="Old"/> is that start value,
/// <see cref="New"/> the settled one.
/// </summary>
public readonly record struct Changed<T>(T Old, T New);
