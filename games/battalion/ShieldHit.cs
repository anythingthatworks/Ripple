// Where along a..b (0..1) a round meets a shield bearer's force field (-1: it does not): a dome of ShieldR m around his feet p. Only what comes in from
// outside meets it: a round fired inside passes out, so those under it can shoot. The client's UnitsView has the same test.
float ShieldHit(Vector3 p, Vector3 a, Vector3 b)
{
    Vector3 o = a - p, d = b - a;
    float qa = Vector3.Dot(d, d), qb = Vector3.Dot(o, d), qc = Vector3.Dot(o, o) - ShieldR * ShieldR;
    if (qc <= 0 || qb >= 0 || qa < 1e-9f) return -1; // from inside, or going away
    float disc = qb * qb - qa * qc;
    if (disc < 0) return -1;
    float t = (-qb - MathF.Sqrt(disc)) / qa;
    return t <= 1 ? t : -1;
}
