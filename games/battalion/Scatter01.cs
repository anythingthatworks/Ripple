// The client Terrain's scatter (H01): where its trees and buildings stand, so the server puts them in the same places.
float Scatter01(int a, int b)
{
    uint x = (uint)(a * 374761393 + b * 668265263);
    x = (x ^ (x >> 13)) * 1274126177u;
    x ^= x >> 16;
    return (x & 0xFFFF) / 65535f;
}
