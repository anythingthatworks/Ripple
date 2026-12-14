// Where along the segment a→b (0..1) it first enters the hit box of a kind standing at p facing yaw, or -1. Soldiers are
// upright capsules (0.4 m radius, 0.25 to 1.6 m up, crouching 0.9 m), or lie along their heading when prone; vehicles are boxes the size of their models.
float SegHit(UnitType kind, Vector3 p, float yaw, Vector3 a, Vector3 b, int stance = 0)
{
    if (kind is UnitType.Inf or UnitType.Player)
    {
        if (stance < 2) return SegCapsule(a, b, p + new Vector3(0, 0.25f, 0), p + new Vector3(0, stance == 1 ? 0.9f : 1.6f, 0), 0.4f);
        Vector3 ahead = new Vector3(MathF.Sin(yaw), 0, -MathF.Cos(yaw)) * 0.75f;
        return SegCapsule(a, b, p - ahead + new Vector3(0, 0.2f, 0), p + ahead + new Vector3(0, 0.25f, 0), 0.3f);
    }
    (float hx, float hy, float hz, float cy) = kind switch
    {
        UnitType.Tank => (1.7f, 1.2f, 3.3f, 1.2f),
        UnitType.Art => (1.6f, 1.5f, 3.4f, 1.5f),
        UnitType.Ifv => (1.75f, 1.05f, 3.3f, 1.3f),
        _ => (1.2f, 1.2f, 3.1f, 1.2f),
    };
    float s = MathF.Sin(yaw), c = MathF.Cos(yaw);
    // into the box's frame: x to its right (cos, sin), z to its back (-sin, cos)
    Vector3 L(Vector3 q)
    {
        Vector3 r = q - p;
        return new Vector3(r.X * c + r.Z * s, r.Y - cy, -r.X * s + r.Z * c);
    }
    return SegBox(L(a), L(b), new Vector3(hx, hy, hz));
}
