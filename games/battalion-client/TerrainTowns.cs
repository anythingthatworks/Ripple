using System;
using System.Collections.Generic;
using Godot;

namespace Battalion;

/// The towns: houses on a street grid, built wall by wall with windows, doors, an inner wall, an upper floor and a stair, the same as the server's
/// TownHouses and HouseParts (which stop the rounds), and the streets between the blocks.
public partial class Terrain
{
    private readonly record struct House(float X, float Z, float W, float D, int Floors, int Front, float Floor, float Base, int Seed);
    private readonly record struct HousePart(Vector3 C, Vector3 S, int Kind);
    private readonly List<House> _houses = new();
    private const float Block = 40;

    /// <summary>The server's TownHouses: 40 m blocks with 8 m streets, four 16 m lots a block, none across a main road.</summary>
    private List<House> TownHouses()
    {
        List<House> all = new List<House>();
        int nx = (int)(_hm * (Map.W + 1) / Block), nz = (int)(_hm * 0.8660254f * Map.H / Block);
        for (int bz = 0; bz < nz; bz++)
            for (int bx = 0; bx < nx; bx++)
            {
                float cx = (bx + 0.5f) * Block, cz = (bz + 0.5f) * Block;
                if (Map.Feat[HexAt(cx, cz)] != "City") continue;
                for (int q = 0; q < 4; q++)
                {
                    int sx = q % 2 == 0 ? -1 : 1, sz = q < 2 ? -1 : 1;
                    int seed = bx * 7919 + bz * 104729 + q * 31;
                    if (H01(seed, 1) < 0.18f) continue;
                    float w = 9 + H01(seed, 2) * 3.5f, d = 8 + H01(seed, 3) * 3.5f;
                    bool faceX = H01(seed, 4) < 0.5f;
                    int front = faceX ? (sx > 0 ? 1 : 3) : (sz > 0 ? 2 : 0);
                    float hx = cx + sx * 8, hz = cz + sz * 8;
                    if (faceX) hx = cx + sx * (14.5f - w / 2); else hz = cz + sz * (14.5f - d / 2);
                    float[] xs = [hx - w / 2, hx + w / 2, hx - w / 2, hx + w / 2, hx];
                    float[] zs = [hz - d / 2, hz - d / 2, hz + d / 2, hz + d / 2, hz];
                    bool road = false;
                    float top = float.MinValue, low = float.MaxValue;
                    for (int k = 0; k < 5; k++)
                    {
                        if (RoadFlat(xs[k], zs[k]) > 0) road = true;
                        float g = HeightAt(xs[k], zs[k]);
                        top = MathF.Max(top, g);
                        low = MathF.Min(low, g);
                    }
                    if (road || top - low > 1.6f) continue;
                    all.Add(new House(hx, hz, w, d, H01(seed, 5) < 0.45f ? 2 : 1, front, top + 0.15f, low - 0.5f, seed));
                }
            }
        return all;
    }

    /// <summary>The server's HouseParts: Kind 0 outer wall, 1 inner wall, 2 floor or roof, 3 plinth, 4 window sill.</summary>
    private static List<HousePart> HouseParts(House h)
    {
        List<HousePart> p = new List<HousePart>();
        float storey = 3, t = 0.3f, y0 = h.Floor;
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
                Vector3 along = alongX ? Vector3.Right : Vector3.Back;
                int n = Math.Max(1, (int)((len - 1.6f) / 2.8f));
                float cursor = -len / 2;
                void Piece(float a, float b, float lo, float hi, int kind, float thick)
                {
                    if (b - a < 0.02f || hi - lo < 0.02f) return;
                    Vector3 c = mid + along * ((a + b) / 2) + new Vector3(0, yb + (lo + hi) / 2, 0);
                    Vector3 size = alongX ? new Vector3(b - a, hi - lo, thick) : new Vector3(thick, hi - lo, b - a);
                    p.Add(new HousePart(c, size, kind));
                }
                for (int i = 0; i < n; i++)
                {
                    bool door = f == 0 && s == h.Front && i == n / 2;
                    float u = -len / 2 + len * (i + 1) / (n + 1), half = door ? 0.65f : 0.55f;
                    float a = u - half, b = u + half;
                    Piece(cursor, a, 0, storey, 0, t);
                    if (!door) Piece(a, b, 0, 0.9f, 0, t);
                    Piece(a, b, door ? 2.2f : 2.1f, storey, 0, t);
                    if (!door) Piece(a - 0.08f, b + 0.08f, 0.84f, 0.92f, 4, t + 0.16f);
                    cursor = b;
                }
                Piece(cursor, len / 2, 0, storey, 0, t);
            }
            float wx = h.X + (H01(h.Seed, 10 + f) - 0.5f) * h.W * 0.2f;
            float inner = h.D - 2 * t, du = (H01(h.Seed, 20 + f) - 0.5f) * (inner - 2.4f);
            float z0 = h.Z - inner / 2, za = h.Z + du - 0.5f, zb = h.Z + du + 0.5f, z1 = h.Z + inner / 2;
            p.Add(new HousePart(new Vector3(wx, yb + storey / 2, (z0 + za) / 2), new Vector3(0.15f, storey, za - z0), 1));
            p.Add(new HousePart(new Vector3(wx, yb + storey / 2, (zb + z1) / 2), new Vector3(0.15f, storey, z1 - zb), 1));
            p.Add(new HousePart(new Vector3(wx, yb + 2.6f, h.Z + du), new Vector3(0.15f, 0.8f, 1), 1));
            if (f == 0) p.Add(new HousePart(new Vector3(h.X, y0 - 0.1f, h.Z), new Vector3(h.W, 0.2f, h.D), 2));
            else
            {
                float xw = h.X - h.W / 2 + t + 1.3f, zw = h.Z + h.D / 2 - t - 4.6f;
                p.Add(new HousePart(new Vector3((h.X - h.W / 2 + xw) / 2, yb - 0.1f, (h.Z - h.D / 2 + zw) / 2), new Vector3(xw - (h.X - h.W / 2), 0.2f, zw - (h.Z - h.D / 2)), 2));
                p.Add(new HousePart(new Vector3((xw + h.X + h.W / 2) / 2, yb - 0.1f, h.Z), new Vector3(h.X + h.W / 2 - xw, 0.2f, h.D), 2));
            }
        }
        p.Add(new HousePart(new Vector3(h.X, y0 + h.Floors * storey + 0.15f, h.Z), new Vector3(h.W + 0.3f, 0.3f, h.D + 0.3f), 2));
        return p;
    }

    /// <summary>Builds the towns: the houses (drawn, solid, filed as obstacles for sights and lasers) and the streets.</summary>
    private void BuildTowns(StaticBody3D bodyShapes)
    {
        _houses.Clear();
        _houses.AddRange(TownHouses());
        if (_houses.Count == 0) return;
        SurfaceTool st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Color[] plaster = [new Color(0.78f, 0.74f, 0.66f), new Color(0.7f, 0.62f, 0.52f), new Color(0.82f, 0.8f, 0.76f), new Color(0.62f, 0.58f, 0.55f), new Color(0.74f, 0.66f, 0.5f)];
        foreach (House h in _houses)
        {
            Color wall = plaster[(int)(H01(h.Seed, 30) * plaster.Length) % plaster.Length];
            foreach (HousePart part in HouseParts(h))
            {
                bool roof = part.Kind == 2 && part.C.Y > h.Floor + h.Floors * 3;
                st.SetColor(part.Kind switch
                {
                    0 => wall,
                    1 => new Color(0.86f, 0.84f, 0.8f),
                    2 => roof ? new Color(0.35f, 0.3f, 0.3f) : new Color(0.45f, 0.33f, 0.22f),
                    3 => new Color(0.5f, 0.5f, 0.5f),
                    _ => new Color(0.92f, 0.92f, 0.9f),
                });
                AddBox(st, part.C, part.S);
                if (part.Kind != 4) _bldObs.Add(new Obs(true, part.C.X, part.C.Z, part.S.X / 2, part.S.Z / 2, part.C.Y - part.S.Y / 2, part.C.Y + part.S.Y / 2));
            }
            // a stair along the back of the west wall, up from the front of the stairwell to the upper floor
            if (h.Floors > 1)
            {
                float t = 0.3f, x = h.X - h.W / 2 + t + 0.65f, zBack = h.Z + h.D / 2 - t, zTop = zBack - 4.6f;
                st.SetColor(new Color(0.4f, 0.3f, 0.2f));
                for (int k = 0; k < 12; k++)
                {
                    float z = zBack - 0.2f - k * (4.4f / 12), y = h.Floor + (k + 1) * 0.25f;
                    AddBox(st, new Vector3(x, h.Floor + (k + 1) * 0.125f, z), new Vector3(1.3f, (k + 1) * 0.25f, 4.4f / 12));
                }
                float run = zBack - zTop - 0.2f, rise = 3;
                float len = MathF.Sqrt(run * run + rise * rise), ang = MathF.Atan2(rise, run);
                CollisionShape3D ramp = new CollisionShape3D
                {
                    Shape = new BoxShape3D { Size = new Vector3(1.3f, 0.2f, len) },
                    Position = new Vector3(x, h.Floor + rise / 2 - 0.1f, (zBack + zTop + 0.2f) / 2 - 0.1f),
                    Rotation = new Vector3(-ang, 0, 0),
                };
                bodyShapes.AddChild(ramp);
            }
        }
        st.GenerateNormals();
        ArrayMesh mesh = st.Commit();
        AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.95f } });
        bodyShapes.AddChild(new CollisionShape3D { Shape = mesh.CreateTrimeshShape() });
        BuildStreets();
    }

    /// <summary>The 8 m streets round every town block, laid on the ground in 4 m pieces, with a pale kerb line on each side.</summary>
    private void BuildStreets()
    {
        SurfaceTool st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        HashSet<(int, int, bool)> done = new();
        int nx = (int)(_hm * (Map.W + 1) / Block), nz = (int)(_hm * 0.8660254f * Map.H / Block);
        void Ribbon(Vector2 a, Vector2 b, float half, float lift, Color col)
        {
            st.SetColor(col);
            Vector2 dir = (b - a).Normalized(), side = new Vector2(-dir.Y, dir.X) * half;
            int n = Math.Max(1, (int)(a.DistanceTo(b) / 4));
            for (int i = 0; i < n; i++)
            {
                Vector2 p0 = a.Lerp(b, (float)i / n), p1 = a.Lerp(b, (float)(i + 1) / n);
                Vector3 V(Vector2 q) => new Vector3(q.X, HeightAt(q.X, q.Y) + lift, q.Y);
                Vector3 a0 = V(p0 - side), a1 = V(p0 + side), b0 = V(p1 - side), b1 = V(p1 + side);
                st.AddVertex(a0); st.AddVertex(b0); st.AddVertex(a1);
                st.AddVertex(a1); st.AddVertex(b0); st.AddVertex(b1);
            }
        }
        void Street(int i, int j, bool alongX)
        {
            if (!done.Add((i, j, alongX))) return;
            Vector2 a = new Vector2(i * Block, j * Block), b = alongX ? a + new Vector2(Block, 0) : a + new Vector2(0, Block);
            Vector2 ext = (b - a).Normalized() * 4;
            Ribbon(a - ext, b + ext, 4, 0.12f, new Color(0.24f, 0.24f, 0.25f));
            Vector2 kerb = alongX ? new Vector2(0, 4.2f) : new Vector2(4.2f, 0);
            Ribbon(a + kerb, b + kerb, 0.25f, 0.16f, new Color(0.62f, 0.6f, 0.56f));
            Ribbon(a - kerb, b - kerb, 0.25f, 0.16f, new Color(0.62f, 0.6f, 0.56f));
        }
        for (int bz = 0; bz < nz; bz++)
            for (int bx = 0; bx < nx; bx++)
            {
                if (Map.Feat[HexAt((bx + 0.5f) * Block, (bz + 0.5f) * Block)] != "City") continue;
                Street(bx, bz, true); Street(bx, bz + 1, true); Street(bx, bz, false); Street(bx + 1, bz, false);
            }
        st.GenerateNormals();
        AddChild(new MeshInstance3D { Mesh = st.Commit(), MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 1 } });
    }

    /// <summary>For the harness: a view of the town house nearest (x, z), from the street outside it (inside: false) or inside it, from the front corner of its upper floor (or ground floor) looking at the stair.</summary>
    public Transform3D? TownView(float x, float z, bool inside)
    {
        House? best = null;
        float bd = float.MaxValue;
        foreach (House h in _houses)
        {
            float d = (h.X - x) * (h.X - x) + (h.Z - z) * (h.Z - z) - (inside && h.Floors > 1 ? 1e7f : 0);
            if (d < bd) { bd = d; best = h; }
        }
        if (best is not House b) return null;
        Vector3 c = new Vector3(b.X, b.Floor, b.Z);
        if (!inside)
        {
            Vector3 eye = c + new Vector3(b.W * 1.2f + 6, 9, -b.D * 1.1f - 8);
            return new Transform3D(Basis.Identity, eye).LookingAt(c + new Vector3(0, 2, 0), Vector3.Up);
        }
        Vector3 at = c + new Vector3(b.W / 2 - 1.2f, 1.6f, -b.D / 2 + 1.2f);
        return new Transform3D(Basis.Identity, at).LookingAt(c + new Vector3(-b.W / 2 + 1, 1.2f, b.D / 2 - 2), Vector3.Up);
    }

    /// <summary>Each house as one box (middle, half sizes, height), for the hologram map.</summary>
    private IEnumerable<(float X, float Z, float HX, float HZ, float H)> HouseOutlines()
    {
        foreach (House h in _houses) yield return (h.X, h.Z, h.W / 2, h.D / 2, h.Floors * 3 + 0.3f);
    }
}
