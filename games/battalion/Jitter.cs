// A stable offset in -0.5..0.5 for a body, so formations do not look ruled.
float Jitter(int id, int k) => ((id * 73856093 ^ k * 19349663) & 1023) / 1023f - 0.5f;
