// Where along a..b (0..1) a round meets a shield bearer's shield (-1: it misses it): a plate 0.7 m wide and 1.7 m tall, from 0.1 m off the
// ground, held 0.55 m in front of his feet p, facing yaw (clockwise from north). The client's UnitsView has the same test.
float ShieldHit(Vector3 p, float yaw, Vector3 a, Vector3 b)
{
    Vector3 fwd = new Vector3(MathF.Sin(yaw), 0, -MathF.Cos(yaw));
    Vector3 right = new Vector3(MathF.Cos(yaw), 0, MathF.Sin(yaw));
    Vector3 c = p + fwd * 0.55f + new Vector3(0, 0.95f, 0);
    float da = Vector3.Dot(a - c, fwd), db = Vector3.Dot(b - c, fwd);
    if (da == db || (da > 0) == (db > 0)) return -1; // it does not cross the plate's plane
    float t = da / (da - db);
    Vector3 q = Vector3.Lerp(a, b, t) - c;
    return MathF.Abs(Vector3.Dot(q, right)) <= 0.35f && MathF.Abs(q.Y) <= 0.85f ? t : -1;
}
