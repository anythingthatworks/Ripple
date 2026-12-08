// The ground's small bumps at grid point (i, j), as the client draws them.
float GroundBump(int i, int j)
{
    double a = Math.Sin(i * 0.37 + j * 0.11) * Math.Cos(j * 0.29 - i * 0.07);
    double b = Math.Sin(i * 0.071 + 1.3) * Math.Sin(j * 0.053 + 0.7);
    return (float)(a * 0.35 + b * 1.2);
}
