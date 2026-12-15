// A stable pseudo-random number in 0..1 for (a, k).
float Hash01(long a, int k)
{
    ulong x = unchecked((ulong)a * 0x9E3779B97F4A7C15UL + (ulong)k * 0xBF58476D1CE4E5B9UL);
    x ^= x >> 31; x = unchecked(x * 0x94D049BB133111EBUL); x ^= x >> 29;
    return (x >> 40) / 16777216f;
}
