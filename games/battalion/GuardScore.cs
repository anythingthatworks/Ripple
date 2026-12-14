// How well hex h guards the point at centre, for the squad in place slot (1, 2, 3…) of its garrison, 0 to 6: the first watches straight toward the enemy (threat, clockwise from
// north: ThreatDir), the next ones off to either side of that, each from the point's last hex its way, looking out over open ground.
float GuardScore(World w, int centre, float threat, int slot, int h)
{
    HexMap m = w.M;
    float turn = slot switch { 1 => 0, 2 => -1.2f, 3 => 1.2f, _ => MathF.PI };
    Vector2 look = new Vector2(MathF.Sin(threat + turn), -MathF.Cos(threat + turn));
    Vector2 At(int t) => HexCenter(m, 1, t);
    Vector2 mid = At(centre);
    int obj = -1;
    for (int k = 0; k < m.Objs.Length && obj < 0; k++) if (m.Objs[k].Tiles.Contains(centre)) obj = k;
    float edge = 1.5f;
    if (obj >= 0) foreach (int t in m.Objs[obj].Tiles) edge = MathF.Max(edge, Vector2.Dot(At(t) - mid, look));
    float score = 3.5f - 1.1f * Vector2.Distance(At(h), mid + look * MathF.Min(edge, 4));
    foreach (float a in new[] { -0.5f, 0f, 0.5f })
    {
        // sight of the ground 400 m out
        Vector2 far = At(h) + new Vector2(MathF.Sin(threat + turn + a), -MathF.Cos(threat + turn + a)) * 8;
        if (far.X < 0 || far.Y < 0 || far.X > m.W || far.Y > m.H * 0.866f) continue;
        if (SeeLine(w, h, HexAt(m, 1, far.X, far.Y))) score += 0.8f;
    }
    return MathF.Max(0, score);
}
