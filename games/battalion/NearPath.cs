// How close the middle of a man (or vehicle) standing at p comes to the path a→b, in metres.
float NearPath(Vector3 a, Vector3 b, Vector3 p)
{
    Vector3 d = b - a, q = p + new Vector3(0, 0.8f, 0) - a;
    float t = Math.Clamp(Vector3.Dot(q, d) / Math.Max(1e-6f, d.LengthSquared()), 0, 1);
    return Vector3.Distance(q, d * t);
}
