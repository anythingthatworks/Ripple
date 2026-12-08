// Where along p1→q1 (0..1) it comes within r of the segment p2→q2 (a capsule), or -1: the closest approach, backed up to
// about where it enters.
float SegCapsule(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, float r)
{
    Vector3 d1 = q1 - p1;
    Vector3 d2 = q2 - p2;
    Vector3 rr = p1 - p2;
    float a = Vector3.Dot(d1, d1);
    float e = Vector3.Dot(d2, d2);
    float f = Vector3.Dot(d2, rr);
    if (a < 1e-9f) return Vector3.DistanceSquared(p1, p2 + d2 * Math.Clamp(f / e, 0, 1)) <= r * r ? 0 : -1;
    float c = Vector3.Dot(d1, rr);
    float b = Vector3.Dot(d1, d2);
    float den = a * e - b * b;
    float s = den > 1e-9f ? Math.Clamp((b * f - c * e) / den, 0, 1) : 0;
    float t = (b * s + f) / e;
    if (t < 0) { t = 0; s = Math.Clamp(-c / a, 0, 1); }
    else if (t > 1) { t = 1; s = Math.Clamp((b - c) / a, 0, 1); }
    float dist2 = Vector3.DistanceSquared(p1 + d1 * s, p2 + d2 * t);
    if (dist2 > r * r) return -1;
    return MathF.Max(0, s - MathF.Sqrt(r * r - dist2) / MathF.Sqrt(a));
}
