using System;
using System.Collections.Generic;
using Godot;

namespace Battalion;

/// The towns: houses lining streets that run between the town hexes' centres (as the main roads do), built wall by wall with windows, doors, an
/// inner wall, an upper floor and a stair, and a porch ramp up to each door, the same as the server's TownStreets, TownHouses and HouseParts (which
/// stop the rounds), and the streets.
public partial class Terrain
{
    private readonly record struct House(float X, float Z, float W, float D, int Floors, float Cos, float Sin, float Floor, float Base, int Seed);
    private readonly record struct HousePart(Vector3 C, Vector3 S, int Kind);
    private readonly List<House> _houses = new();

    private int Hd(int a, int b) => Hdist(Map, a, b);

    /// <summary>The server's TownStreets: (A, B), A &lt; B, in order.</summary>
    private List<(int A, int B)> TownStreets()
    {
        int n = Map.W * Map.H;
        SortedSet<long> keys = new SortedSet<long>();
        for (int t = 0; t < n; t++)
        {
            if (Map.Feat[t] != "City") continue;
            foreach (int q in Neighbours(t))
            {
                long k = (long)Math.Min(t, q) * n + Math.Max(t, q);
                if (Map.Feat[q] == "City" || _roadEdges.Contains(k)) keys.Add(k);
            }
        }
        List<(int, int)> all = new List<(int, int)>();
        foreach (long k in keys) all.Add(((int)(k / n), (int)(k % n)));
        return all;
    }

    private Vector2 C2(int t) { Vector3 c = HexCenter(t); return new Vector2(c.X, c.Z); }

    private static float SegDist(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float s = Math.Clamp((p - a).Dot(ab) / Math.Max(1e-6f, ab.LengthSquared()), 0, 1);
        return p.DistanceTo(a + ab * s);
    }

    private static Vector2[] Samples(Vector2 c, Vector2 ux, float hw, float hd)
    {
        Vector2 uz = new Vector2(-ux.Y, ux.X);
        return [c, c + ux * hw + uz * hd, c + ux * hw - uz * hd, c - ux * hw + uz * hd, c - ux * hw - uz * hd, c + ux * hw, c - ux * hw, c + uz * hd, c - uz * hd];
    }

    /// <summary>The server's TownHouses.</summary>
    private List<House> TownHouses(List<(int A, int B)> streets)
    {
        List<House> all = new List<House>();
        int n = Map.W * Map.H;
        List<(Vector2 P, Vector2 Q)> keepOff = new List<(Vector2 P, Vector2 Q)>();
        foreach ((int a, int b) in streets) keepOff.Add((C2(a), C2(b)));
        bool NearTown(int t) { if (Map.Feat[t] == "City") return true; foreach (int q in Neighbours(t)) if (Map.Feat[q] == "City") return true; return false; }
        foreach (long k in _roadEdges)
        {
            int a = (int)(k / n), b = (int)(k % n);
            if (NearTown(a) || NearTown(b)) keepOff.Add((C2(a), C2(b)));
        }
        bool Inside(House h, Vector2 p, float pad)
        {
            float dx = p.X - h.X, dz = p.Y - h.Z;
            return MathF.Abs(dx * h.Cos + dz * h.Sin) < h.W / 2 + pad && MathF.Abs(-dx * h.Sin + dz * h.Cos) < h.D / 2 + pad;
        }
        foreach ((int a, int b) in streets)
        {
            Vector2 pa = C2(a), pb = C2(b);
            float len = pa.DistanceTo(pb);
            Vector2 u = (pb - pa) / len, nrm = new Vector2(-u.Y, u.X);
            for (int side = 0; side < 2; side++)
            {
                float sgn = side == 0 ? 1 : -1;
                Vector2 ux = u * sgn;
                float s = 9;
                for (int k = 0; k < 12 && s < len - 7; k++)
                {
                    int seed = a * 7919 + b * 104729 + side * 31 + k * 131;
                    float w = 8.5f + H01(seed, 2) * 3.5f, d = 7.5f + H01(seed, 3) * 3;
                    if (s + w > len - 7) break;
                    if (H01(seed, 1) < 0.12f) { s += 6; continue; }
                    Vector2 c = pa + u * (s + w / 2) + nrm * sgn * (5.5f + d / 2);
                    Vector2[] pts = Samples(c, ux, w / 2, d / 2);
                    bool ok = Map.Feat[HexAt(c.X, c.Y)] == "City";
                    if (ok)
                        foreach (Vector2 p in pts)
                        {
                            foreach ((Vector2 P, Vector2 Q) r in keepOff) if (SegDist(p, r.P, r.Q) < 4.6f) { ok = false; break; }
                            if (!ok) break;
                        }
                    if (ok)
                        foreach (House o in all)
                        {
                            if (new Vector2(o.X, o.Z).DistanceSquaredTo(c) > 900) continue;
                            bool hit = false;
                            foreach (Vector2 p in pts) if (Inside(o, p, 0.8f)) hit = true;
                            Vector2 uz = new Vector2(-ux.Y, ux.X);
                            foreach (Vector2 p in Samples(new Vector2(o.X, o.Z), new Vector2(o.Cos, o.Sin), o.W / 2, o.D / 2))
                                if (MathF.Abs((p - c).Dot(ux)) < w / 2 + 0.8f && MathF.Abs((p - c).Dot(uz)) < d / 2 + 0.8f) hit = true;
                            if (hit) { ok = false; break; }
                        }
                    float top = float.MinValue, low = float.MaxValue;
                    if (ok)
                        for (int q = 0; q < 5; q++)
                        {
                            float g = HeightAt(pts[q].X, pts[q].Y);
                            top = MathF.Max(top, g);
                            low = MathF.Min(low, g);
                        }
                    if (!ok || top - low > 1.6f) { s += 3; continue; }
                    all.Add(new House(c.X, c.Y, w, d, H01(seed, 5) < 0.45f ? 2 : 1, ux.X, ux.Y, top + 0.15f, low - 0.5f, seed));
                    s += w + 1 + H01(seed, 6) * 3;
                }
            }
        }
        return all;
    }

    /// <summary>The server's HouseParts, in the house's own frame (X along its front, -Z toward the street; Y absolute).</summary>
    private static List<HousePart> HouseParts(House h)
    {
        List<HousePart> p = new List<HousePart>();
        float storey = 3, t = 0.3f, y0 = h.Floor;
        if (y0 - 0.2f - h.Base > 0.05f) p.Add(new HousePart(new Vector3(0, (h.Base + y0 - 0.2f) / 2, 0), new Vector3(h.W, y0 - 0.2f - h.Base, h.D), 3));
        for (int f = 0; f < h.Floors; f++)
        {
            float yb = y0 + f * storey;
            for (int s = 0; s < 4; s++)
            {
                bool alongX = s % 2 == 0;
                float len = alongX ? h.W : h.D;
                Vector3 mid = s switch
                {
                    0 => new Vector3(0, 0, -h.D / 2 + t / 2),
                    2 => new Vector3(0, 0, h.D / 2 - t / 2),
                    1 => new Vector3(h.W / 2 - t / 2, 0, 0),
                    _ => new Vector3(-h.W / 2 + t / 2, 0, 0),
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
                    bool door = f == 0 && s == 0 && i == n / 2;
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
            float wx = (0.05f + H01(h.Seed, 10 + f) * 0.15f) * h.W;
            float inner = h.D - 2 * t, du = (H01(h.Seed, 20 + f) - 0.5f) * (inner - 2.4f);
            float z0 = -inner / 2, za = du - 0.5f, zb = du + 0.5f, z1 = inner / 2;
            p.Add(new HousePart(new Vector3(wx, yb + storey / 2, (z0 + za) / 2), new Vector3(0.15f, storey, za - z0), 1));
            p.Add(new HousePart(new Vector3(wx, yb + storey / 2, (zb + z1) / 2), new Vector3(0.15f, storey, z1 - zb), 1));
            p.Add(new HousePart(new Vector3(wx, yb + 2.6f, du), new Vector3(0.15f, 0.8f, 1), 1));
            if (f == 0) p.Add(new HousePart(new Vector3(0, y0 - 0.1f, 0), new Vector3(h.W, 0.2f, h.D), 2));
            else
            {
                float xw = -h.W / 2 + t + 1.3f, zw = h.D / 2 - t - 4.6f;
                p.Add(new HousePart(new Vector3((-h.W / 2 + xw) / 2, yb - 0.1f, (-h.D / 2 + zw) / 2), new Vector3(xw + h.W / 2, 0.2f, zw + h.D / 2), 2));
                p.Add(new HousePart(new Vector3((xw + h.W / 2) / 2, yb - 0.1f, 0), new Vector3(h.W / 2 - xw, 0.2f, h.D), 2));
            }
        }
        p.Add(new HousePart(new Vector3(0, y0 + h.Floors * storey + 0.15f, 0), new Vector3(h.W + 0.3f, 0.3f, h.D + 0.3f), 2));
        return p;
    }

    private static Basis Turn(House h) => new Basis(new Vector3(h.Cos, 0, h.Sin), Vector3.Up, new Vector3(-h.Sin, 0, h.Cos));
    private static Vector3 World(House h, Vector3 l) => new Vector3(h.X + l.X * h.Cos - l.Z * h.Sin, l.Y, h.Z + l.X * h.Sin + l.Z * h.Cos);

    /// <summary>A turned box (its frame b, middle c, full size s) into st.</summary>
    private static void AddTurnedBox(SurfaceTool st, Basis b, Vector3 c, Vector3 s)
    {
        Vector3 hx = b.X * s.X / 2, hy = b.Y * s.Y / 2, hz = b.Z * s.Z / 2;
        Vector3[] p =
        [
            c - hx - hy - hz, c + hx - hy - hz, c + hx + hy - hz, c - hx + hy - hz,
            c - hx - hy + hz, c + hx - hy + hz, c + hx + hy + hz, c - hx + hy + hz,
        ];
        int[][] faces = [[0, 3, 2, 1], [4, 5, 6, 7], [0, 4, 7, 3], [1, 2, 6, 5], [3, 7, 6, 2], [0, 1, 5, 4]];
        foreach (int[] f in faces)
        {
            st.AddVertex(p[f[0]]); st.AddVertex(p[f[2]]); st.AddVertex(p[f[1]]);
            st.AddVertex(p[f[0]]); st.AddVertex(p[f[3]]); st.AddVertex(p[f[2]]);
        }
    }

    /// <summary>Builds the towns: the houses (drawn, solid, filed as obstacles for sights and lasers), their porches and stairs, and the streets.</summary>
    private void BuildTowns(StaticBody3D bodyShapes)
    {
        _houses.Clear();
        List<(int A, int B)> streets = TownStreets();
        _houses.AddRange(TownHouses(streets));
        BuildStreets(streets);
        if (_houses.Count == 0) return;
        SurfaceTool st = new SurfaceTool(), steps = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        steps.Begin(Mesh.PrimitiveType.Triangles);
        Color[] plaster = [new Color(0.78f, 0.74f, 0.66f), new Color(0.7f, 0.62f, 0.52f), new Color(0.82f, 0.8f, 0.76f), new Color(0.62f, 0.58f, 0.55f), new Color(0.74f, 0.66f, 0.5f)];
        void Ramp(House h, Basis b, float x, float zLow, float yLow, float zHigh, float yHigh, float width)
        {
            // a sloping slab you walk up (collision only; the steps drawn over it)
            float run = zHigh - zLow, rise = yHigh - yLow, len = MathF.Sqrt(run * run + rise * rise);
            float ang = MathF.Atan2(rise, MathF.Abs(run)) * (run > 0 ? -1 : 1);
            Vector3 mid = World(h, new Vector3(x, (yLow + yHigh) / 2 - 0.1f, (zLow + zHigh) / 2));
            bodyShapes.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(width, 0.2f, len) }, Transform = new Transform3D(b * Basis.FromEuler(new Vector3(ang, 0, 0)), mid) });
            int nsteps = Math.Max(1, (int)MathF.Round(rise / 0.22f));
            for (int k = 0; k < nsteps; k++)
            {
                float top = yLow + rise * (k + 1) / nsteps, z = zLow + run * (k + 0.5f) / nsteps;
                AddTurnedBox(steps, b, World(h, new Vector3(x, (yLow - 0.3f + top) / 2, z)), new Vector3(width, top - yLow + 0.3f, MathF.Abs(run) / nsteps));
            }
        }
        foreach (House h in _houses)
        {
            Basis b = Turn(h);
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
                Vector3 c = World(h, part.C);
                AddTurnedBox(st, b, c, part.S);
                if (part.Kind != 4) _bldObs.Add(new Obs(true, c.X, c.Z, part.S.X / 2, part.S.Z / 2, part.C.Y - part.S.Y / 2, part.C.Y + part.S.Y / 2, h.Cos, h.Sin));
            }
            // the porch: a ramp of steps from the ground before the door up to the floor
            Vector3 doorOut = World(h, new Vector3(0, 0, -h.D / 2 - 1.6f));
            float ground = HeightAt(doorOut.X, doorOut.Z);
            steps.SetColor(new Color(0.55f, 0.53f, 0.5f));
            if (h.Floor - ground > 0.04f) Ramp(h, b, 0, -h.D / 2 - 0.2f - MathF.Max(1.2f, (h.Floor - ground) * 2.2f), ground - 0.05f, -h.D / 2, h.Floor, 1.8f);
            // the stair: along the back of the -X wall, up from the back to the upper floor at the front of the stairwell
            if (h.Floors > 1)
            {
                float t = 0.3f, x = -h.W / 2 + t + 0.65f, zBack = h.D / 2 - t, zTop = zBack - 4.6f;
                steps.SetColor(new Color(0.4f, 0.3f, 0.2f));
                Ramp(h, b, x, zBack - 0.1f, h.Floor, zTop, h.Floor + 3, 1.25f);
            }
        }
        st.GenerateNormals();
        ArrayMesh mesh = st.Commit();
        AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.95f } });
        bodyShapes.AddChild(new CollisionShape3D { Shape = mesh.CreateTrimeshShape() });
        steps.GenerateNormals();
        AddChild(new MeshInstance3D { Mesh = steps.Commit(), MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.95f } });
    }

    /// <summary>The town streets that are not main roads (those are drawn already): 8 m wide, laid on the ground in 4 m pieces, with a kerb each side.</summary>
    private void BuildStreets(List<(int A, int B)> streets)
    {
        SurfaceTool st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        int n = Map.W * Map.H;
        void Ribbon(Vector2 a, Vector2 b, float half, float lift, Color col)
        {
            st.SetColor(col);
            Vector2 dir = (b - a).Normalized(), side = new Vector2(-dir.Y, dir.X) * half;
            int k = Math.Max(1, (int)(a.DistanceTo(b) / 4));
            for (int i = 0; i < k; i++)
            {
                Vector2 p0 = a.Lerp(b, (float)i / k), p1 = a.Lerp(b, (float)(i + 1) / k);
                Vector3 V(Vector2 q) => new Vector3(q.X, HeightAt(q.X, q.Y) + lift, q.Y);
                Vector3 a0 = V(p0 - side), a1 = V(p0 + side), b0 = V(p1 - side), b1 = V(p1 + side);
                st.AddVertex(a0); st.AddVertex(b0); st.AddVertex(a1);
                st.AddVertex(a1); st.AddVertex(b0); st.AddVertex(b1);
            }
        }
        foreach ((int a, int b) in streets)
        {
            if (_roadEdges.Contains((long)a * n + b)) continue;
            Vector2 pa = C2(a), pb = C2(b), dir = (pb - pa).Normalized(), side = new Vector2(-dir.Y, dir.X);
            Ribbon(pa, pb, 4, 0.12f, new Color(0.26f, 0.26f, 0.27f));
            Ribbon(pa + dir * 4 + side * 4.2f, pb - dir * 4 + side * 4.2f, 0.25f, 0.16f, new Color(0.62f, 0.6f, 0.56f));
            Ribbon(pa + dir * 4 - side * 4.2f, pb - dir * 4 - side * 4.2f, 0.25f, 0.16f, new Color(0.62f, 0.6f, 0.56f));
        }
        st.GenerateNormals();
        AddChild(new MeshInstance3D { Mesh = st.Commit(), MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 1 } });
    }

    /// <summary>For the harness: a view of the town house nearest (x, z), from the street before it (inside: false) or inside it, from a front corner looking at the stair.</summary>
    public Transform3D? TownView(float x, float z, bool inside, bool sky = false)
    {
        House? best = null;
        float bd = float.MaxValue;
        foreach (House h in _houses)
        {
            float d = (h.X - x) * (h.X - x) + (h.Z - z) * (h.Z - z) - (inside && h.Floors > 1 ? 1e7f : 0);
            if (d < bd) { bd = d; best = h; }
        }
        if (best is not House b) return null;
        if (sky) return new Transform3D(Basis.Identity, new Vector3(b.X + 30, b.Floor + 110, b.Z + 90)).LookingAt(new Vector3(b.X, b.Floor, b.Z), Vector3.Up);
        if (!inside)
        {
            Vector3 eye = World(b, new Vector3(b.W * 0.9f, b.Floor + 7, -b.D / 2 - 14));
            return new Transform3D(Basis.Identity, eye).LookingAt(World(b, new Vector3(0, b.Floor + 2, 0)), Vector3.Up);
        }
        Vector3 at = World(b, new Vector3(b.W / 2 - 1.2f, b.Floor + 1.6f, -b.D / 2 + 1.2f));
        return new Transform3D(Basis.Identity, at).LookingAt(World(b, new Vector3(-b.W / 2 + 1, b.Floor + 1.8f, b.D / 2 - 2.5f)), Vector3.Up);
    }

    /// <summary>Each house as one box (middle, half sizes, height), for the hologram map (unturned: it is drawn small).</summary>
    private IEnumerable<(float X, float Z, float HX, float HZ, float H)> HouseOutlines()
    {
        foreach (House h in _houses) yield return (h.X, h.Z, (h.W + h.D) / 4, (h.W + h.D) / 4, h.Floors * 3 + 0.3f);
    }
}
