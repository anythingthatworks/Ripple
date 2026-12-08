// A hex centre's height: LevelMeters a level, river beds 4 m lower and lakes 6 m (bridges are not cut).
float CenterGround(HexMap m, int r, int c)
{
    r = Math.Clamp(r, 0, m.H - 1);
    c = Math.Clamp(c, 0, m.W - 1);
    int t = r * m.W + c;
    float h = m.Elev[t] * m.LevelMeters;
    if (m.River[t] && !m.Bridge[t]) h -= m.Lake[t] ? 6 : 4;
    return h;
}
