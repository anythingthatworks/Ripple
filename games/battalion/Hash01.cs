// A stable pseudo-random number in 0..1 for (a, k): the scatter of rounds, the same on every replay.
float Hash01(long a, int k)
{
    uint x = (uint)(a * 2654435761L) ^ (uint)(k * 40503 + 0x5bd1e995);
    x ^= x >> 15;
    x *= 2246822519u;
    x ^= x >> 13;
    x *= 3266489917u;
    x ^= x >> 16;
    return (x & 0xFFFFFF) / 16777215f;
}
