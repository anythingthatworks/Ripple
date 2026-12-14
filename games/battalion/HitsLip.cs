// Whether a round on its way a→b that would hit a soldier standing at p (at t along it) strikes the edge of his trench first: he stands below the ground,
// and 0.9 m before him the round is not yet over the earth thrown up there.
bool HitsLip(HexMap m, float hm, Vector3 p, Vector3 a, Vector3 b, float t)
{
    if (GroundY(m, hm, p.X, p.Z) - p.Y < 0.3f) return false;
    Vector3 d = b - a;
    float flat = new Vector2(d.X, d.Z).Length();
    if (flat < 1e-3f) return false;
    Vector3 q = a + d * t - d / flat * 0.9f;
    return q.Y < GroundY(m, hm, q.X, q.Z) + TrenchLip();
}
