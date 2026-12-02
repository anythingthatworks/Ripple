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

/// <summary>
/// A trigger delivered at the start of the next instant (REACTIONS_SPEC 6): <c>Next&lt;T&gt; X</c>,
/// <c>Next&lt;Changed&lt;T&gt;&gt; X</c> or <c>Next&lt;Written&lt;T&gt;&gt; X</c>. It is how a loop waits a frame.
/// <see cref="Value"/> is what the trigger carries (the committed value, or the change or write).
/// </summary>
public readonly record struct Next<T>(T Value)
{
    public static implicit operator T(Next<T> next) => next.Value;
}

/// <summary>
/// A trigger on the rising edge of a <c>bool</c> variable: <c>Rising X</c> runs the function once when X becomes true, and
/// not when it becomes false. Reactions that rise on definitions such as <c>Phase == 1</c> and <c>Phase == 2</c> can never run
/// in the same instant, so writing the same variables is not a set conflict.
/// </summary>
public readonly record struct Rising(bool Value);
