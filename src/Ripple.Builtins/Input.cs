using System.Collections.Immutable;

namespace Ripple.Builtins;

/// <summary>Keys available to Ripple programs. The Raylib host maps these to Raylib key codes.</summary>
public enum Key
{
    None,
    Left, Right, Up, Down,
    Space, Enter, Escape, Tab, Backspace,
    LeftShift, RightShift, LeftControl, RightControl,
    A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
    Zero, One, Two, Three, Four, Five, Six, Seven, Eight, Nine,
}

/// <summary>
/// Immutable snapshot of keyboard state for one frame. Equality is by key sets, so a frame
/// with the same input as the previous one does not count as a change of <c>Keys</c>.
/// </summary>
public sealed class InputState : IEquatable<InputState>
{
    public static readonly InputState Empty = new(ImmutableHashSet<Key>.Empty, ImmutableHashSet<Key>.Empty, ImmutableHashSet<Key>.Empty);

    public ImmutableHashSet<Key> DownKeys { get; }
    public ImmutableHashSet<Key> PressedKeys { get; }
    public ImmutableHashSet<Key> ReleasedKeys { get; }

    /// <summary>Connected network clients this frame, by id (empty without a network host).</summary>
    public ImmutableArray<ClientInput> Clients { get; private init; } = ImmutableArray<ClientInput>.Empty;

    /// <summary>The same keys with these clients.</summary>
    public InputState WithClients(ImmutableArray<ClientInput> clients) => new(DownKeys, PressedKeys, ReleasedKeys) { Clients = clients };

    public InputState(ImmutableHashSet<Key> down, ImmutableHashSet<Key> pressed, ImmutableHashSet<Key> released)
    {
        DownKeys = down;
        PressedKeys = pressed;
        ReleasedKeys = released;
    }

    /// <summary>True while the key is held.</summary>
    public bool Down(Key key) => DownKeys.Contains(key);

    /// <summary>True only on the frame the key went down.</summary>
    public bool Pressed(Key key) => PressedKeys.Contains(key);

    /// <summary>True only on the frame the key went up.</summary>
    public bool Released(Key key) => ReleasedKeys.Contains(key);

    /// <summary>Builds the next frame's state from the set of keys currently held plus explicit presses.</summary>
    public static InputState Next(InputState previous, IEnumerable<Key> down, IEnumerable<Key>? extraPressed = null)
    {
        var pressedExplicit = (extraPressed ?? []).ToImmutableHashSet();
        var downSet = down.ToImmutableHashSet().Union(pressedExplicit);
        var pressed = downSet.Except(previous.DownKeys).Union(pressedExplicit);
        var released = previous.DownKeys.Except(downSet);
        return new InputState(downSet, pressed, released);
    }

    public bool Equals(InputState? other) =>
        other is not null &&
        DownKeys.SetEquals(other.DownKeys) &&
        PressedKeys.SetEquals(other.PressedKeys) &&
        ReleasedKeys.SetEquals(other.ReleasedKeys) &&
        Clients.SequenceEqual(other.Clients);

    public override bool Equals(object? obj) => Equals(obj as InputState);

    public override int GetHashCode() => DownKeys.Count * 31 + PressedKeys.Count * 7 + ReleasedKeys.Count;

    public override string ToString()
    {
        static string Fmt(ImmutableHashSet<Key> s) => string.Join(",", s.OrderBy(k => k));
        return $"down[{Fmt(DownKeys)}] pressed[{Fmt(PressedKeys)}] released[{Fmt(ReleasedKeys)}]";
    }
}
