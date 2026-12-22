// What a house is built of (the client's Terrain.HouseParts is the same): 0.3 m outer walls 3 m a storey, with windows (0.9 to 2.1 m up, 1.1 m wide, one
// every 2.8 m or so) and on the front side of the ground floor a door in the middle (1.3 m wide, 2.2 m high); an inner wall across the house with a doorway on
// each storey; the ground floor, an upper floor with the stairwell left open at the back of the west side (the client puts a stair there), the roof; and the
// plinth it stands on down to the lowest ground. Window sills (Kind 4) are drawn only.
ImmutableArray<HousePart> HouseParts(House h)
{
    ImmutableArray<HousePart>.Builder p = ImmutableArray.CreateBuilder<HousePart>();
    float storey = 3, t = 0.3f;
    float y0 = h.Floor;
    if (y0 - 0.2f - h.Base > 0.05f) p.Add(new HousePart(new Vector3(h.X, (h.Base + y0 - 0.2f) / 2, h.Z), new Vector3(h.W, y0 - 0.2f - h.Base, h.D), 3));
    for (int f = 0; f < h.Floors; f++)
    {
        float yb = y0 + f * storey;
        for (int s = 0; s < 4; s++)
        {
            bool alongX = s % 2 == 0;
            float len = alongX ? h.W : h.D;
            Vector3 mid = s switch
            {
                0 => new Vector3(h.X, 0, h.Z - h.D / 2 + t / 2),
                2 => new Vector3(h.X, 0, h.Z + h.D / 2 - t / 2),
                1 => new Vector3(h.X + h.W / 2 - t / 2, 0, h.Z),
                _ => new Vector3(h.X - h.W / 2 + t / 2, 0, h.Z),
            };
            Vector3 along = alongX ? Vector3.UnitX : Vector3.UnitZ;
            int n = Math.Max(1, (int)((len - 1.6f) / 2.8f));
            float cursor = -len / 2;
            void Piece(float a, float b, float lo, float hi, int kind, float thick, float outward)
            {
                if (b - a < 0.02f || hi - lo < 0.02f) return;
                Vector3 c = mid + along * ((a + b) / 2) + new Vector3(0, yb + (lo + hi) / 2, 0);
                if (outward != 0) c += (s switch { 0 => -Vector3.UnitZ, 2 => Vector3.UnitZ, 1 => Vector3.UnitX, _ => -Vector3.UnitX }) * outward;
                Vector3 size = alongX ? new Vector3(b - a, hi - lo, thick) : new Vector3(thick, hi - lo, b - a);
                p.Add(new HousePart(c, size, kind));
            }
            for (int i = 0; i < n; i++)
            {
                bool door = f == 0 && s == h.Front && i == n / 2;
                float u = -len / 2 + len * (i + 1) / (n + 1), half = door ? 0.65f : 0.55f;
                float a = u - half, b = u + half;
                Piece(cursor, a, 0, storey, 0, t, 0);
                if (!door) Piece(a, b, 0, 0.9f, 0, t, 0);
                Piece(a, b, door ? 2.2f : 2.1f, storey, 0, t, 0);
                if (!door) Piece(a - 0.08f, b + 0.08f, 0.84f, 0.92f, 4, t + 0.16f, 0);
                cursor = b;
            }
            Piece(cursor, len / 2, 0, storey, 0, t, 0);
        }
        // the inner wall, north to south across the house, with a doorway
        float wx = h.X + (Scatter01(h.Seed, 10 + f) - 0.5f) * h.W * 0.2f;
        float inner = h.D - 2 * t, du = (Scatter01(h.Seed, 20 + f) - 0.5f) * (inner - 2.4f);
        float z0 = h.Z - inner / 2, za = h.Z + du - 0.5f, zb = h.Z + du + 0.5f, z1 = h.Z + inner / 2;
        p.Add(new HousePart(new Vector3(wx, yb + storey / 2, (z0 + za) / 2), new Vector3(0.15f, storey, za - z0), 1));
        p.Add(new HousePart(new Vector3(wx, yb + storey / 2, (zb + z1) / 2), new Vector3(0.15f, storey, z1 - zb), 1));
        p.Add(new HousePart(new Vector3(wx, yb + 2.6f, h.Z + du), new Vector3(0.15f, 0.8f, 1), 1));
        // the floor: whole on the ground, upstairs with the stairwell open (1.3 m by 4.6 m along the back of the west wall)
        if (f == 0) p.Add(new HousePart(new Vector3(h.X, y0 - 0.1f, h.Z), new Vector3(h.W, 0.2f, h.D), 2));
        else
        {
            float xw = h.X - h.W / 2 + t + 1.3f, zw = h.Z + h.D / 2 - t - 4.6f;
            p.Add(new HousePart(new Vector3((h.X - h.W / 2 + xw) / 2, yb - 0.1f, (h.Z - h.D / 2 + zw) / 2), new Vector3(xw - (h.X - h.W / 2), 0.2f, zw - (h.Z - h.D / 2)), 2));
            p.Add(new HousePart(new Vector3((xw + h.X + h.W / 2) / 2, yb - 0.1f, h.Z), new Vector3(h.X + h.W / 2 - xw, 0.2f, h.D), 2));
        }
    }
    p.Add(new HousePart(new Vector3(h.X, y0 + h.Floors * storey + 0.15f, h.Z), new Vector3(h.W + 0.3f, 0.3f, h.D + 0.3f), 2));
    return p.ToImmutable();
}
