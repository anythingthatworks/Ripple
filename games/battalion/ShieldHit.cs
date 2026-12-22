// Where along a..b (0..1) a round meets a shield bearer's force field (-1: it misses it): a sheet 1.2 m wide and 1.9 m tall, from 0.05 m off the
// ground, 0.75 m in front of his feet p, facing yaw (clockwise from north). The client's UnitsView has the same test (and draws it as a curved field).
float ShieldHit(Vector3 p, float yaw, Vector3 a, Vector3 b)
{
    Vector3 fwd = new Vector3(MathF.Sin(yaw), 0, -MathF.Cos(yaw));
    Vector3 right = new Vector3(MathF.Cos(yaw), 0, MathF.Sin(yaw));
    Vector3 c = p + fwd * 0.75f + new Vector3(0, 1.0f, 0);
    float da = Vector3.Dot(a - c, fwd), db = Vector3.Dot(b - c, fwd);
    if (da == db || (da > 0) == (db > 0)) return -1;
    float t = da / (da - db);
    Vector3 q = Vector3.Lerp(a, b, t) - c;
    return MathF.Abs(Vector3.Dot(q, right)) <= 0.6f && MathF.Abs(q.Y) <= 0.95f ? t : -1;
}
