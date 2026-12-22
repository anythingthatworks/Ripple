// Rolling hills over the hex levels: broad swells from 0 to HillMeters (they only raise the ground, so banks never dip under
// the water), different on every map. The client draws the same.
float Hills(HexMap m, float x, float z)
{
    if (m.HillMeters == 0) return 0;
    double s = m.Seed * 0.7311;
    double a = Math.Sin(x / 160.0 + s) * Math.Cos(z / 130.0 - s * 1.3);
    double b = Math.Sin((x + z) / 290.0 + s * 2.1) * Math.Sin((x - z) / 230.0 + 0.4);
    double c = Math.Sin(x / 70.0 + z / 90.0 + s * 0.6);
    double d = Math.Sin(x / 33.0 + s * 1.7) * Math.Cos(z / 41.0 - s * 0.9); // knolls and hollows some 100 m across, a few metres high: cover to fight from
    double v = a * 0.55 + b * 0.45 + c * 0.15 + d * 0.16; // within ±1.31
    return (float)(Math.Clamp((v + 1.31) / 2.62, 0, 1) * m.HillMeters);
}
