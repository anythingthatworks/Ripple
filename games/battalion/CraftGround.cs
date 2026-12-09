// The ground the dropship rests on at p heading yaw (Godot's): the highest of the ground under its middle and the ends of
// its skids (the client's CraftController.GroundUnder).
float CraftGround(HexMap m, float hm, Vector3 p, float yaw)
{
    float c = MathF.Cos(yaw), s = MathF.Sin(yaw);
    float best = GroundY(m, hm, p.X, p.Z);
    foreach ((float x, float z) in new[] { (1.9f, -5f), (-1.9f, -5f), (1.9f, 3f), (-1.9f, 3f) })
        best = MathF.Max(best, GroundY(m, hm, p.X + x * c + z * s, p.Z - x * s + z * c));
    return best;
}
