// Where a body's round leaves from, its feet (or tracks) at p: a soldier's weapon at its stance's height (EyeUp; a rocket launcher
// a little higher, on the shoulder), the end of a tank's or SPG's barrel as its turret and gun point.
Vector3 Muzzle(Hitbox h, Vector3 p)
{
    if (h.Kind is not (UnitType.Tank or UnitType.Art)) return p + new Vector3(0, EyeUp(h.Stance) + (h.Arms == Arms.Tube ? 0.2f : 0), 0);
    (float up, float length) = h.Kind == UnitType.Tank ? (2.0f, 4.7f) : (2.6f, 6f);
    float flat = MathF.Cos(h.Gun) * length;
    return p + new Vector3(MathF.Sin(h.Turret) * flat, up + MathF.Sin(h.Gun) * length, -MathF.Cos(h.Turret) * flat);
}
