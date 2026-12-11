// Ground height at a hex centre (m): the blended levels and the rolling hills, as clients draw it (without the small bumps).
float HexHeight(HexMap m, float hm, int t)
{
    Vector2 p = HexCenter(m, hm, t);
    (float H, float Hills) g = SmoothGround(m, hm, p.X, p.Y);
    return g.H + g.Hills;
}
