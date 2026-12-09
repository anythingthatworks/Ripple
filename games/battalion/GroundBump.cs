// The ground's small bumps at grid point (i, j) (5 m apart), as the client draws them: broad swells of a metre or so, and
// over them ruts and hummocks of half a metre every 15 to 25 m, enough to rock a vehicle but too low to hide behind.
float GroundBump(int i, int j)
{
    double a = Math.Sin(i * 0.37 + j * 0.11) * Math.Cos(j * 0.29 - i * 0.07);
    double b = Math.Sin(i * 0.071 + 1.3) * Math.Sin(j * 0.053 + 0.7);
    double c = Math.Sin(i * 1.31 + j * 0.47 + 0.9) * Math.Cos(j * 1.13 - i * 0.61);
    double d = Math.Sin(i * 2.17 - j * 1.73 + 2.1) * Math.Sin(i * 0.83 + j * 1.97);
    return (float)(a * 0.6 + b * 1.2 + c * 0.35 + d * 0.2);
}
