using System.Collections.Immutable;
using System.Numerics;

namespace Ripple.Builtins;

/// <summary>
/// One connected client's state for one frame, written by a network host into the built-in <c>Clients</c>. The client
/// owns what it controls (its body, or the vehicle it drives) and reports it here; one-shot requests arrive as
/// <see cref="Actions"/>, delivered in exactly one frame.
/// </summary>
/// <param name="Id">The connection's id, stable while it stays connected.</param>
/// <param name="Name">The name the client gave.</param>
/// <param name="Position">Where the client's controlled body is.</param>
/// <param name="Velocity">How fast it moves.</param>
/// <param name="Yaw">Body (or vehicle hull) heading, radians.</param>
/// <param name="Pitch">Look pitch, radians.</param>
/// <param name="AimYaw">Weapon or turret heading, radians.</param>
/// <param name="AimPitch">Weapon or turret elevation, radians.</param>
/// <param name="Actions">Requests made since the previous frame (fire, hit, mount, ...).</param>
public sealed record ClientInput(int Id, string Name, Vector3 Position, Vector3 Velocity, float Yaw, float Pitch, float AimYaw, float AimPitch,
    ImmutableArray<ClientAction> Actions)
{
    public bool Equals(ClientInput? other) =>
        other is not null && Id == other.Id && Name == other.Name && Position == other.Position && Velocity == other.Velocity &&
        Yaw == other.Yaw && Pitch == other.Pitch && AimYaw == other.AimYaw && AimPitch == other.AimPitch &&
        Actions.SequenceEqual(other.Actions);

    public override int GetHashCode() => HashCode.Combine(Id, Position, Yaw, Actions.Length);
}

/// <summary>A one-shot request from a client: <paramref name="Kind"/> says what (the program decides the vocabulary).</summary>
public sealed record ClientAction(string Kind, long Target, Vector3 Point, Vector3 Direction, float Value);
