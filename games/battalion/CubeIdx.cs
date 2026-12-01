// The hex at cube coordinates (x, z), or -1 off the map.
int CubeIdx(int w, int h, int x, int z)
{
    if (z < 0 || z >= h) return -1;
    var c = x + ((z - (z & 1)) >> 1);
    if (c < 0 || c >= w) return -1;
    return z * w + c;
}
