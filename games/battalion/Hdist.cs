// Hex distance.
int Hdist(HexMap m, int a, int b)
{
    int dx = m.Cx[a] - m.Cx[b];
    int dz = m.Cz[a] - m.Cz[b];
    return (Math.Abs(dx) + Math.Abs(dz) + Math.Abs(dx + dz)) >> 1;
}
