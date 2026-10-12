namespace Ripple.Builtins;

/// <summary>An entity id. Entities have no data of their own; components map entities to values.</summary>
public readonly record struct Entity(int Id)
{
    public override string ToString() => $"#{Id}";
}
