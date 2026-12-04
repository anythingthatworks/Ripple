using System;
using System.Collections.Generic;
using Godot;

namespace Battalion;

/// <summary>
/// The battlefield in 3D, built from the server's hex map: a heightfield (hex levels blended smoothly, river channels cut),
/// coloured by terrain, with water, trees, buildings, roads and objective flags. Programmer art.
/// </summary>
public partial class Terrain : Node3D
{
    public const float LevelHeight = 9f;
    /// <summary>Grid spacing of the heightfield: a twentieth of a hex (the server's GroundY uses the same grid).</summary>
    public float Cell { get; private set; } = 5f;
    private static readonly Color[] ElevCol =
    [
        new(0.66f, 0.73f, 0.51f), new(0.73f, 0.71f, 0.49f), new(0.66f, 0.58f, 0.44f), new(0.56f, 0.48f, 0.37f), new(0.46f, 0.39f, 0.31f),
    ];

    public MapView Map;
    private float _hm;
    private float[] _centerH;
    private int _gw, _gd;
    private float[] _grid;
    private bool[] _roadCell;
    private MultiMeshInstance3D _trees;
    private Node3D _flags;
    private readonly List<(int Tile, MeshInstance3D Flag)> _flagList = new();

    public float Width => _gw * Cell;
    public float Depth => _gd * Cell;

    public void Build(MapView map)
    {
        foreach (var c in GetChildren()) c.QueueFree();
        _flagList.Clear();
        Map = map;
        _hm = map.HexMeters;
        Cell = _hm / 20;
        var n = map.W * map.H;
        _centerH = new float[n];
        for (var t = 0; t < n; t++)
        {
            var h = map.Elev[t] * LevelHeight;
            if (map.River[t] && !map.Bridge[t]) h -= map.Lake[t] ? 6 : 4;
            _centerH[t] = h;
        }
        _gw = (int)Math.Ceiling(_hm * (map.W + 0.5f) / Cell) + 1;
        _gd = (int)Math.Ceiling(_hm * 0.8660254f * (map.H - 1) / Cell) + 2;
        RasterRoads();
        _grid = new float[_gw * _gd];
        for (var j = 0; j < _gd; j++)
            for (var i = 0; i < _gw; i++)
                _grid[j * _gw + i] = SmoothHeight(i * Cell, j * Cell) + Bump(i, j);
        BuildGround();
        BuildWater();
        BuildTrees();
        BuildFeatures();
    }

    // ------------------------------------------------------------------ heights

    private float CenterH(int r, int c)
    {
        r = Math.Clamp(r, 0, Map.H - 1);
        c = Math.Clamp(c, 0, Map.W - 1);
        return _centerH[r * Map.W + c];
    }

    /// <summary>Height blended between hex centres (bilinear over the skewed lattice of centres).</summary>
    private float SmoothHeight(float x, float z)
    {
        var f = z / (_hm * 0.8660254f);
        var r0 = (int)Math.Floor(f);
        var t = f - r0;
        float RowH(int r)
        {
            var xr = x / _hm - 0.5f * (((r % 2) + 2) % 2);
            var c = (int)Math.Floor(xr);
            var fa = xr - c;
            fa = fa * fa * (3 - 2 * fa);
            return Mathf.Lerp(CenterH(r, c), CenterH(r, c + 1), fa);
        }
        t = t * t * (3 - 2 * t);
        var h = Mathf.Lerp(RowH(r0), RowH(r0 + 1), t);
        if (_roadCell != null)
        {
            int i = (int)(x / Cell), j = (int)(z / Cell);
            if (i >= 0 && j >= 0 && i < _gw && j < _gd && _roadCell[j * _gw + i]) h += 0.15f;
        }
        return h;
    }

    private static float Bump(int i, int j)
    {
        var a = Math.Sin(i * 0.37 + j * 0.11) * Math.Cos(j * 0.29 - i * 0.07);
        var b = Math.Sin(i * 0.071 + 1.3) * Math.Sin(j * 0.053 + 0.7);
        return (float)(a * 0.35 + b * 1.2);
    }

    /// <summary>Ground height at (x, z) metres, as drawn.</summary>
    public float HeightAt(float x, float z)
    {
        if (_grid == null) return 0;
        var fx = Math.Clamp(x / Cell, 0, _gw - 1.001f);
        var fz = Math.Clamp(z / Cell, 0, _gd - 1.001f);
        int i = (int)fx, j = (int)fz;
        float u = fx - i, v = fz - j;
        float h00 = _grid[j * _gw + i], h10 = _grid[j * _gw + i + 1], h01 = _grid[(j + 1) * _gw + i], h11 = _grid[(j + 1) * _gw + i + 1];
        return Mathf.Lerp(Mathf.Lerp(h00, h10, u), Mathf.Lerp(h01, h11, u), v);
    }

    public Vector3 HexCenter(int t) => new(_hm * (Map.Col(t) + 0.5f * (Map.Row(t) & 1)), 0, _hm * 0.8660254f * Map.Row(t));

    public int HexAt(float x, float z)
    {
        var r0 = (int)Math.Round(z / (_hm * 0.8660254f));
        var best = 0; var bd = float.MaxValue;
        for (var r = r0 - 1; r <= r0 + 1; r++)
        {
            if (r < 0 || r >= Map.H) continue;
            var c0 = (int)Math.Round(x / _hm - 0.5f * (r & 1));
            for (var c = c0 - 1; c <= c0 + 1; c++)
            {
                if (c < 0 || c >= Map.W) continue;
                var t = r * Map.W + c;
                var p = HexCenter(t);
                var d = (p.X - x) * (p.X - x) + (p.Z - z) * (p.Z - z);
                if (d < bd) { bd = d; best = t; }
            }
        }
        return best;
    }

    /// <summary>Whether a vehicle may drive at (x, z): not in a river or lake (bridges are fine).</summary>
    public bool Drivable(float x, float z)
    {
        var t = HexAt(x, z);
        return !(Map.River[t] && !Map.Bridge[t]);
    }

    // ------------------------------------------------------------------ building

    private void RasterRoads()
    {
        _roadCell = new bool[_gw * _gd];
        var reach = Cell <= 5 ? 1 : 0; // roads about 15 m wide
        for (var k = 0; k + 1 < Map.RoadLinks.Length; k += 2)
        {
            var a = HexCenter(Map.RoadLinks[k]);
            var b = HexCenter(Map.RoadLinks[k + 1]);
            var len = (b - a).Length();
            for (var s = 0f; s <= len; s += 2)
            {
                var p = a.Lerp(b, s / Math.Max(1, len));
                for (var dj = -reach; dj <= reach; dj++)
                    for (var di = -reach; di <= reach; di++)
                    {
                        int i = (int)(p.X / Cell) + di, j = (int)(p.Z / Cell) + dj;
                        if (i >= 0 && j >= 0 && i < _gw && j < _gd) _roadCell[j * _gw + i] = true;
                    }
            }
        }
    }

    private Color GroundColor(int i, int j, float h)
    {
        float x = i * Cell, z = j * Cell;
        var t = HexAt(x, z);
        var c = ElevCol[Math.Clamp((int)Math.Round(Math.Max(0, h) / LevelHeight), 0, 4)];
        if (Map.Forest[t]) c = c.Lerp(new Color(0.2f, 0.36f, 0.18f), 0.6f);
        if (Map.Feat[t] == "City") c = c.Lerp(new Color(0.45f, 0.45f, 0.47f), 0.5f);
        if (Map.River[t] && !Map.Bridge[t]) c = new Color(0.35f, 0.33f, 0.25f);
        if (_roadCell[j * _gw + i]) c = new Color(0.62f, 0.55f, 0.4f);
        return c;
    }

    private void BuildGround()
    {
        var verts = new Vector3[_gw * _gd];
        var cols = new Color[verts.Length];
        var norms = new Vector3[verts.Length];
        for (var j = 0; j < _gd; j++)
            for (var i = 0; i < _gw; i++)
            {
                var k = j * _gw + i;
                var h = _grid[k];
                verts[k] = new Vector3(i * Cell, h, j * Cell);
                cols[k] = GroundColor(i, j, h);
                float hl = _grid[j * _gw + Math.Max(0, i - 1)], hr = _grid[j * _gw + Math.Min(_gw - 1, i + 1)];
                float hd = _grid[Math.Max(0, j - 1) * _gw + i], hu = _grid[Math.Min(_gd - 1, j + 1) * _gw + i];
                norms[k] = new Vector3(hl - hr, 2 * Cell, hd - hu).Normalized();
            }
        var idx = new int[(_gw - 1) * (_gd - 1) * 6];
        var q = 0;
        for (var j = 0; j < _gd - 1; j++)
            for (var i = 0; i < _gw - 1; i++)
            {
                int a = j * _gw + i, b = a + 1, c = a + _gw, d = c + 1;
                idx[q++] = a; idx[q++] = b; idx[q++] = c;
                idx[q++] = b; idx[q++] = d; idx[q++] = c;
            }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = norms;
        arrays[(int)Mesh.ArrayType.Color] = cols;
        arrays[(int)Mesh.ArrayType.Index] = idx;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 1 } };
        AddChild(mi);

        // a skirt of open ground around the map, so its edges do not end in the void
        var skirt = new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(Width + 8000, Depth + 8000) },
            Position = new Vector3(Width / 2, -3, Depth / 2),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = ElevCol[0], Roughness = 1 },
        };
        AddChild(skirt);

        // collision: the same triangles
        var faces = new Vector3[idx.Length];
        for (var k = 0; k < idx.Length; k++) faces[k] = verts[idx[k]];
        var shape = new ConcavePolygonShape3D();
        shape.SetFaces(faces);
        var body = new StaticBody3D();
        body.AddChild(new CollisionShape3D { Shape = shape });
        AddChild(body);
    }

    private void BuildWater()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var any = false;
        for (var t = 0; t < Map.W * Map.H; t++)
        {
            if (!Map.River[t] || Map.Bridge[t]) continue;
            any = true;
            var c = HexCenter(t);
            var y = Map.Elev[t] * LevelHeight - 1.2f;
            var r = _hm * 0.62f;
            for (var k = 0; k < 6; k++)
            {
                var a0 = Mathf.Pi / 3 * k + Mathf.Pi / 6;
                var a1 = Mathf.Pi / 3 * (k + 1) + Mathf.Pi / 6;
                st.SetNormal(Vector3.Up);
                st.AddVertex(new Vector3(c.X, y, c.Z));
                st.AddVertex(new Vector3(c.X + r * Mathf.Cos(a1), y, c.Z + r * Mathf.Sin(a1)));
                st.AddVertex(new Vector3(c.X + r * Mathf.Cos(a0), y, c.Z + r * Mathf.Sin(a0)));
            }
        }
        if (!any) return;
        AddChild(new MeshInstance3D
        {
            Mesh = st.Commit(),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.22f, 0.45f, 0.7f, 0.82f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Roughness = 0.15f, CullMode = BaseMaterial3D.CullModeEnum.Disabled },
        });
    }

    private static uint Hash(int a, int b)
    {
        unchecked
        {
            var x = (uint)(a * 374761393 + b * 668265263);
            x = (x ^ (x >> 13)) * 1274126177u;
            return x ^ (x >> 16);
        }
    }

    private static float H01(int a, int b) => (Hash(a, b) & 0xFFFF) / 65535f;

    public void BuildTrees()
    {
        _trees?.QueueFree();
        _treeObs.Clear();
        var pts = new List<Transform3D>();
        for (var t = 0; t < Map.W * Map.H; t++)
        {
            if (!Map.Forest[t]) continue;
            var c = HexCenter(t);
            var perHex = (int)(34 * _hm * _hm / 10000); // as dense as ever whatever the hex size
            for (var k = 0; k < perHex; k++)
            {
                var ang = H01(t, k) * Mathf.Tau;
                var rad = Mathf.Sqrt(H01(t, k + 1000)) * _hm * 0.55f;
                var x = c.X + Mathf.Cos(ang) * rad;
                var z = c.Z + Mathf.Sin(ang) * rad;
                var s = 0.8f + H01(t, k + 2000) * 0.7f;
                var basis = Basis.Identity.Scaled(new Vector3(s, s * (0.9f + H01(t, k + 3000) * 0.5f), s));
                pts.Add(new Transform3D(basis, new Vector3(x, HeightAt(x, z), z)));
                var hs = s * (0.9f + H01(t, k + 3000) * 0.5f);
                var y0 = HeightAt(x, z);
                _treeObs.Add(new Obs(false, x, z, 0.35f * s, 0, y0, y0 + 3 * hs));
                _treeObs.Add(new Obs(false, x, z, 2.4f * s, 0, y0 + 2 * hs, y0 + 4.5f * hs));
                _treeObs.Add(new Obs(false, x, z, 1.2f * s, 0, y0 + 4.5f * hs, y0 + 7 * hs));
            }
        }
        var tree = new SurfaceTool();
        tree.Begin(Mesh.PrimitiveType.Triangles);
        tree.SetColor(new Color(0.35f, 0.25f, 0.15f));
        AddCone(tree, 0, 0.35f, 0.3f, 3.0f, 6);
        tree.SetColor(new Color(0.15f, 0.33f, 0.14f));
        AddCone(tree, 2.0f, 3.2f, 0.0f, 8.0f, 8);
        tree.GenerateNormals();
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = tree.Commit(), InstanceCount = pts.Count };
        for (var i = 0; i < pts.Count; i++) mm.SetInstanceTransform(i, pts[i]);
        _trees = new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 1 } };
        AddChild(_trees);
        IndexObstacles();
    }

    // ------------------------------------------------------------------ what stops rounds

    /// <summary>A tree's trunk or crown layer (upright cylinder, radius R) or a building (box, half sizes R and HZ), Y0..Y1.</summary>
    private readonly record struct Obs(bool Box, float X, float Z, float R, float HZ, float Y0, float Y1);
    private readonly List<Obs> _treeObs = new(), _bldObs = new();
    private List<Obs>[] _obsCells = [];
    private int _ogw, _ogh;
    private const float ObsCell = 25;

    /// <summary>Files every tree and building by 25 m cell (the server's Obstacles does the same).</summary>
    private void IndexObstacles()
    {
        _ogw = (int)(_hm * (Map.W + 1) / ObsCell) + 2;
        _ogh = (int)(_hm * 0.8660254f * Map.H / ObsCell) + 2;
        _obsCells = new List<Obs>[_ogw * _ogh];
        foreach (var o in _treeObs) FileObstacle(o);
        foreach (var o in _bldObs) FileObstacle(o);
    }

    private void FileObstacle(Obs o)
    {
        var rz = o.Box ? o.HZ : o.R;
        int i0 = Math.Max(0, (int)((o.X - o.R) / ObsCell)), i1 = Math.Min(_ogw - 1, (int)((o.X + o.R) / ObsCell));
        int j0 = Math.Max(0, (int)((o.Z - rz) / ObsCell)), j1 = Math.Min(_ogh - 1, (int)((o.Z + rz) / ObsCell));
        for (var j = j0; j <= j1; j++)
            for (var i = i0; i <= i1; i++)
                (_obsCells[j * _ogw + i] ??= new List<Obs>()).Add(o);
    }

    /// <summary>Where along a→b (0..1) it first meets a tree or building, or -1.</summary>
    public float SegObstacle(Vector3 a, Vector3 b)
    {
        if (_obsCells.Length == 0) return -1;
        var best = -1f;
        var len = new Vector2(b.X - a.X, b.Z - a.Z).Length();
        var n = Math.Max(1, (int)Math.Ceiling(len / (ObsCell * 0.5f)));
        var last = -1;
        for (var k = 0; k <= n; k++)
        {
            var q = a.Lerp(b, k / (float)n);
            int i = (int)Math.Floor(q.X / ObsCell), j = (int)Math.Floor(q.Z / ObsCell);
            if (i < 0 || j < 0 || i >= _ogw || j >= _ogh) continue;
            var idx = j * _ogw + i;
            if (idx == last) continue;
            last = idx;
            var cell = _obsCells[idx];
            if (cell == null) continue;
            foreach (var o in cell)
            {
                var t = o.Box ? SegAabb(a, b, new Vector3(o.X - o.R, o.Y0, o.Z - o.HZ), new Vector3(o.X + o.R, o.Y1, o.Z + o.HZ)) : SegCylinder(a, b, o);
                if (t >= 0 && (best < 0 || t < best)) best = t;
            }
            if (best >= 0 && best <= k / (float)n) break;
        }
        return best;
    }

    private static float SegAabb(Vector3 a, Vector3 b, Vector3 lo, Vector3 hi)
    {
        var d = b - a;
        float t0 = 0, t1 = 1;
        for (var ax = 0; ax < 3; ax++)
        {
            if (Math.Abs(d[ax]) < 1e-9f)
            {
                if (a[ax] < lo[ax] || a[ax] > hi[ax]) return -1;
                continue;
            }
            var u0 = (lo[ax] - a[ax]) / d[ax];
            var u1 = (hi[ax] - a[ax]) / d[ax];
            if (u0 > u1) (u0, u1) = (u1, u0);
            t0 = Math.Max(t0, u0);
            t1 = Math.Min(t1, u1);
            if (t0 > t1) return -1;
        }
        return t0;
    }

    private static float SegCylinder(Vector3 a, Vector3 b, Obs o)
    {
        float dx = b.X - a.X, dz = b.Z - a.Z, fx = a.X - o.X, fz = a.Z - o.Z;
        var qa = dx * dx + dz * dz;
        var qb = 2 * (fx * dx + fz * dz);
        var qc = fx * fx + fz * fz - o.R * o.R;
        float t0, t1;
        if (qa < 1e-9f)
        {
            if (qc > 0) return -1;
            (t0, t1) = (0f, 1f);
        }
        else
        {
            var disc = qb * qb - 4 * qa * qc;
            if (disc < 0) return -1;
            var sq = MathF.Sqrt(disc);
            t0 = (-qb - sq) / (2 * qa);
            t1 = (-qb + sq) / (2 * qa);
        }
        var dy = b.Y - a.Y;
        if (Math.Abs(dy) < 1e-6f)
        {
            if (a.Y < o.Y0 || a.Y > o.Y1) return -1;
        }
        else
        {
            var u0 = (o.Y0 - a.Y) / dy;
            var u1 = (o.Y1 - a.Y) / dy;
            if (u0 > u1) (u0, u1) = (u1, u0);
            t0 = Math.Max(t0, u0);
            t1 = Math.Min(t1, u1);
        }
        t0 = Math.Max(t0, 0);
        t1 = Math.Min(t1, 1);
        return t0 <= t1 ? t0 : -1;
    }

    /// <summary>A cone (or truncated cone) from y0 (radius r0) to y1 (radius r1).</summary>
    public static void AddCone(SurfaceTool st, float y0, float r0, float r1, float y1, int seg)
    {
        for (var k = 0; k < seg; k++)
        {
            var a0 = Mathf.Tau * k / seg;
            var a1 = Mathf.Tau * (k + 1) / seg;
            var p0 = new Vector3(Mathf.Cos(a0) * r0, y0, Mathf.Sin(a0) * r0);
            var p1 = new Vector3(Mathf.Cos(a1) * r0, y0, Mathf.Sin(a1) * r0);
            var q0 = new Vector3(Mathf.Cos(a0) * r1, y1, Mathf.Sin(a0) * r1);
            var q1 = new Vector3(Mathf.Cos(a1) * r1, y1, Mathf.Sin(a1) * r1);
            st.AddVertex(p0); st.AddVertex(q0); st.AddVertex(p1);
            st.AddVertex(p1); st.AddVertex(q0); st.AddVertex(q1);
        }
    }

    /// <summary>An axis-aligned box centred at c with size s.</summary>
    public static void AddBox(SurfaceTool st, Vector3 c, Vector3 s)
    {
        var h = s / 2;
        Vector3[] p =
        [
            c + new Vector3(-h.X, -h.Y, -h.Z), c + new Vector3(h.X, -h.Y, -h.Z), c + new Vector3(h.X, h.Y, -h.Z), c + new Vector3(-h.X, h.Y, -h.Z),
            c + new Vector3(-h.X, -h.Y, h.Z), c + new Vector3(h.X, -h.Y, h.Z), c + new Vector3(h.X, h.Y, h.Z), c + new Vector3(-h.X, h.Y, h.Z),
        ];
        int[][] faces = [[0, 3, 2, 1], [4, 5, 6, 7], [0, 4, 7, 3], [1, 2, 6, 5], [3, 7, 6, 2], [0, 1, 5, 4]];
        foreach (var f in faces)
        {
            st.AddVertex(p[f[0]]); st.AddVertex(p[f[1]]); st.AddVertex(p[f[2]]);
            st.AddVertex(p[f[0]]); st.AddVertex(p[f[2]]); st.AddVertex(p[f[3]]);
        }
    }

    private void BuildFeatures()
    {
        _bldObs.Clear();
        var bodyShapes = new StaticBody3D();
        AddChild(bodyShapes);
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        void Building(Vector3 at, Vector3 size, Color col)
        {
            st.SetColor(col);
            var c = at + new Vector3(0, size.Y / 2 - 1, 0);
            _bldObs.Add(new Obs(true, c.X, c.Z, size.X / 2, size.Z / 2, c.Y - size.Y / 2, c.Y + size.Y / 2));
            AddBox(st, c, size);
            var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = size }, Position = c };
            bodyShapes.AddChild(cs);
        }
        for (var t = 0; t < Map.W * Map.H; t++)
        {
            var c = HexCenter(t);
            switch (Map.Feat[t])
            {
                case "City":
                    var blocks = (int)(9 * _hm * _hm / 10000); // as dense as ever whatever the hex size
                    for (var k = 0; k < blocks; k++)
                    {
                        var x = c.X + (H01(t, 10 * k) - 0.5f) * _hm * 0.75f;
                        var z = c.Z + (H01(t, 10 * k + 5) - 0.5f) * _hm * 0.75f;
                        var size = new Vector3(8 + H01(t, 10 * k + 1) * 10, 6 + H01(t, 10 * k + 2) * 14, 8 + H01(t, 10 * k + 3) * 10);
                        Building(new Vector3(x, HeightAt(x, z), z), size, new Color(0.55f, 0.53f, 0.5f).Lerp(new Color(0.7f, 0.6f, 0.5f), H01(t, 10 * k + 4)));
                    }
                    break;
                case "Factory":
                    Building(new Vector3(c.X, HeightAt(c.X, c.Z), c.Z), new Vector3(30, 10, 18), new Color(0.32f, 0.34f, 0.38f));
                    Building(new Vector3(c.X + 10, HeightAt(c.X + 10, c.Z + 12), c.Z + 12), new Vector3(3, 24, 3), new Color(0.4f, 0.3f, 0.25f));
                    break;
                case "Oil":
                    Building(new Vector3(c.X, HeightAt(c.X, c.Z), c.Z), new Vector3(4, 16, 4), new Color(0.15f, 0.15f, 0.15f));
                    Building(new Vector3(c.X + 9, HeightAt(c.X + 9, c.Z), c.Z), new Vector3(8, 5, 8), new Color(0.6f, 0.55f, 0.2f));
                    break;
            }
            if (Map.Bridge[t])
            {
                var y = Map.Elev[t] * LevelHeight + 0.3f;
                st.SetColor(new Color(0.45f, 0.33f, 0.2f));
                AddBox(st, new Vector3(c.X, y, c.Z), new Vector3(14, 0.8f, 70));
            }
        }
        st.GenerateNormals();
        AddChild(new MeshInstance3D { Mesh = st.Commit(), MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.9f } });
        IndexObstacles();

        // objective flags (coloured by owner, updated by UpdateOwners)
        _flags = new Node3D();
        AddChild(_flags);
        for (var t = 0; t < Map.W * Map.H; t++)
        {
            var f = Map.Feat[t];
            if (f == "None") continue;
            var c = HexCenter(t);
            var y = HeightAt(c.X + 20, c.Z + 20);
            var pole = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.2f, BottomRadius = 0.2f, Height = 22 }, Position = new Vector3(c.X + 20, y + 11, c.Z + 20) };
            pole.MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.8f, 0.8f, 0.8f) };
            _flags.AddChild(pole);
            var flag = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(7, 4, 0.2f) }, Position = new Vector3(c.X + 23.5f, y + 20, c.Z + 20) };
            flag.MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.9f, 0.9f, 0.9f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
            _flags.AddChild(flag);
            _flagList.Add((t, flag));
        }
    }

    public void UpdateOwners(int[] owner)
    {
        foreach (var (t, flag) in _flagList)
        {
            var o = t < owner.Length ? owner[t] : -1;
            var col = o == 0 ? new Color(0.25f, 0.5f, 1f) : o == 1 ? new Color(1f, 0.3f, 0.25f) : new Color(0.9f, 0.9f, 0.9f);
            ((StandardMaterial3D)flag.MaterialOverride).AlbedoColor = col;
        }
    }
}

public static class MapViewExt
{
    public static int Col(this MapView m, int t) => t % m.W;
    public static int Row(this MapView m, int t) => t / m.W;
}
