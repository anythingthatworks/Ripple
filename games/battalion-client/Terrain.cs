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
    /// <summary>Metres per elevation level (the server's MapCfg.LevelMeters).</summary>
    public float LevelHeight { get; private set; } = 9f;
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
        foreach (Node c in GetChildren()) c.QueueFree();
        _flagList.Clear();
        ForgetTrenches();
        Map = map;
        _hm = map.HexMeters;
        Cell = 5f; // the ground grid stays 5 m whatever the hex size (the server's GroundY matches)
        LevelHeight = map.LevelMeters;
        int n = map.W * map.H;
        _centerH = new float[n];
        for (int t = 0; t < n; t++)
        {
            float h = map.Elev[t] * LevelHeight;
            if (map.River[t] && !map.Bridge[t]) h -= map.Lake[t] ? 6 : 4;
            _centerH[t] = h;
        }
        _gw = (int)Math.Ceiling(_hm * (map.W + 0.5f) / Cell) + 1;
        _gd = (int)Math.Ceiling(_hm * 0.8660254f * (map.H - 1) / Cell) + 2;
        RasterRoads();
        _roadEdges = new HashSet<long>();
        for (int k = 0; k + 1 < map.RoadLinks.Length; k += 2)
            _roadEdges.Add((long)Math.Min(map.RoadLinks[k], map.RoadLinks[k + 1]) * n + Math.Max(map.RoadLinks[k], map.RoadLinks[k + 1]));
        _grid = new float[_gw * _gd];
        for (int j = 0; j < _gd; j++)
            for (int i = 0; i < _gw; i++)
                _grid[j * _gw + i] = SmoothHeight(i * Cell, j * Cell) + Bump(i, j) * (1 - RoadFlat(i * Cell, j * Cell));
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

    /// <summary>A hex centre's share of the rolling hills: none on rivers, lakes and bridges, so water stays level.</summary>
    private float HillWeight(int r, int c)
    {
        r = Math.Clamp(r, 0, Map.H - 1);
        c = Math.Clamp(c, 0, Map.W - 1);
        return Map.River[r * Map.W + c] ? 0f : 1f;
    }

    /// <summary>The server's Hills: broad swells from 0 to HillMeters, different on every map.</summary>
    private float Hills(float x, float z)
    {
        if (Map.HillMeters == 0) return 0;
        double s = Map.Seed * 0.7311;
        double a = Math.Sin(x / 160.0 + s) * Math.Cos(z / 130.0 - s * 1.3);
        double b = Math.Sin((x + z) / 290.0 + s * 2.1) * Math.Sin((x - z) / 230.0 + 0.4);
        double c = Math.Sin(x / 70.0 + z / 90.0 + s * 0.6);
        double d = Math.Sin(x / 33.0 + s * 1.7) * Math.Cos(z / 41.0 - s * 0.9);
        double v = a * 0.55 + b * 0.45 + c * 0.15 + d * 0.16;
        return (float)(Math.Clamp((v + 1.31) / 2.62, 0, 1) * Map.HillMeters);
    }

    /// <summary>Height blended between hex centres (smoothstep over the skewed lattice of centres), plus the hills there.</summary>
    private float SmoothHeight(float x, float z) => SmoothHeight(x, z, out _);

    private float SmoothHeight(float x, float z, out float hills)
    {
        float f = z / (_hm * 0.8660254f);
        int r0 = (int)Math.Floor(f);
        float t = f - r0;
        (float H, float W) RowH(int r)
        {
            float xr = x / _hm - 0.5f * (((r % 2) + 2) % 2);
            int c = (int)Math.Floor(xr);
            float fa = xr - c;
            fa = fa * fa * (3 - 2 * fa);
            return (Mathf.Lerp(CenterH(r, c), CenterH(r, c + 1), fa), Mathf.Lerp(HillWeight(r, c), HillWeight(r, c + 1), fa));
        }
        t = t * t * (3 - 2 * t);
        (float H, float W) low = RowH(r0), high = RowH(r0 + 1);
        hills = Mathf.Lerp(low.W, high.W, t) * Hills(x, z);
        return Mathf.Lerp(low.H, high.H, t) + hills;
    }

    private static float Bump(int i, int j)
    {
        double a = Math.Sin(i * 0.37 + j * 0.11) * Math.Cos(j * 0.29 - i * 0.07);
        double b = Math.Sin(i * 0.071 + 1.3) * Math.Sin(j * 0.053 + 0.7);
        double c = Math.Sin(i * 1.31 + j * 0.47 + 0.9) * Math.Cos(j * 1.13 - i * 0.61);
        double d = Math.Sin(i * 2.17 - j * 1.73 + 2.1) * Math.Sin(i * 0.83 + j * 1.97);
        return (float)(a * 0.6 + b * 1.2 + c * 0.35 + d * 0.2);
    }

    private HashSet<long> _roadEdges = new();

    /// <summary>The hexes next to t (odd-r offset rows, as the server's Nb).</summary>
    private IEnumerable<int> Neighbours(int t)
    {
        int r = t / Map.W, c = t % Map.W;
        int cx = c - ((r - (r & 1)) >> 1), cz = r;
        int[][] d = [[1, 0], [1, -1], [0, -1], [-1, 0], [-1, 1], [0, 1]];
        foreach (int[] o in d)
        {
            int z = cz + o[1];
            if (z < 0 || z >= Map.H) continue;
            int col = cx + o[0] + ((z - (z & 1)) >> 1);
            if (col < 0 || col >= Map.W) continue;
            yield return z * Map.W + col;
        }
    }

    private static int Hdist(MapView m, int a, int b)
    {
        int ar = a / m.W, br = b / m.W;
        int ax = a % m.W - ((ar - (ar & 1)) >> 1), bx = b % m.W - ((br - (br & 1)) >> 1);
        int dx = ax - bx, dz = ar - br;
        return (Math.Abs(dx) + Math.Abs(dz) + Math.Abs(dx + dz)) >> 1;
    }

    /// <summary>The server's RoadFlat: 1 within 7.5 m of a road's centre line, fading to 0 at 11 m (roads carry no bumps).</summary>
    /// <summary>The roads, hex centre to hex centre (x, z), for the hologram map.</summary>
    public IEnumerable<(Vector2 A, Vector2 B)> RoadSegments()
    {
        if (_roadEdges.Count == 0) yield break;
        long n = Map.W * Map.H;
        foreach (long k in _roadEdges)
        {
            Vector3 a = HexCenter((int)(k / n)), b = HexCenter((int)(k % n));
            yield return (new Vector2(a.X, a.Z), new Vector2(b.X, b.Z));
        }
    }

    /// <summary>The buildings (middle x, z; half sizes; height), for the hologram map.</summary>
    public IEnumerable<(float X, float Z, float HX, float HZ, float H)> Buildings()
    {
        for (int i = 0; i < Math.Min(_loneBuildings, _bldObs.Count); i++) yield return (_bldObs[i].X, _bldObs[i].Z, _bldObs[i].R, _bldObs[i].HZ, _bldObs[i].Y1 - _bldObs[i].Y0);
        foreach ((float X, float Z, float HX, float HZ, float H) o in HouseOutlines()) yield return o;
    }

    /// <summary>Where the trees stand (their trunks), for the hologram map.</summary>
    public IEnumerable<Vector2> Trees()
    {
        foreach (Obs o in _treeObs) if (!o.Box && o.R < 0.6f && o.Y0 < o.Y1 - 1) yield return new Vector2(o.X, o.Z);
    }

    public float RoadFlat(float x, float z)
    {
        if (_roadEdges.Count == 0) return 0;
        int n = Map.W * Map.H;
        int t = HexAt(x, z);
        Vector2 p = new Vector2(x, z);
        float best = float.MaxValue;
        void Seg(int a, int b)
        {
            if (!_roadEdges.Contains((long)Math.Min(a, b) * n + Math.Max(a, b))) return;
            Vector3 ca = HexCenter(a), cb = HexCenter(b);
            Vector2 pa = new Vector2(ca.X, ca.Z), ab = new Vector2(cb.X, cb.Z) - pa;
            float s = Math.Clamp((p - pa).Dot(ab) / Math.Max(1e-6f, ab.LengthSquared()), 0, 1);
            best = Math.Min(best, p.DistanceTo(pa + ab * s));
        }
        List<int> nb = new List<int>(Neighbours(t));
        foreach (int q in nb) Seg(t, q);
        for (int i = 0; i < nb.Count; i++)
            for (int k = i + 1; k < nb.Count; k++)
                if (Hdist(Map, nb[i], nb[k]) == 1) Seg(nb[i], nb[k]);
        float f = Math.Clamp((11 - best) / 3.5f, 0, 1);
        return f * f * (3 - 2 * f);
    }

    /// <summary>Ground height at (x, z) metres, as drawn.</summary>
    public float HeightAt(float x, float z)
    {
        if (_grid == null) return 0;
        float fx = Math.Clamp(x / Cell, 0, _gw - 1.001f);
        float fz = Math.Clamp(z / Cell, 0, _gd - 1.001f);
        int i = (int)fx, j = (int)fz;
        float u = fx - i, v = fz - j;
        float h00 = _grid[j * _gw + i], h10 = _grid[j * _gw + i + 1], h01 = _grid[(j + 1) * _gw + i], h11 = _grid[(j + 1) * _gw + i + 1];
        return Mathf.Lerp(Mathf.Lerp(h00, h10, u), Mathf.Lerp(h01, h11, u), v);
    }

    public Vector3 HexCenter(int t) => new(_hm * (Map.Col(t) + 0.5f * (Map.Row(t) & 1)), 0, _hm * 0.8660254f * Map.Row(t));

    public int HexAt(float x, float z)
    {
        int r0 = (int)Math.Round(z / (_hm * 0.8660254f));
        int best = 0; float bd = float.MaxValue;
        for (int r = r0 - 1; r <= r0 + 1; r++)
        {
            if (r < 0 || r >= Map.H) continue;
            int c0 = (int)Math.Round(x / _hm - 0.5f * (r & 1));
            for (int c = c0 - 1; c <= c0 + 1; c++)
            {
                if (c < 0 || c >= Map.W) continue;
                int t = r * Map.W + c;
                Vector3 p = HexCenter(t);
                float d = (p.X - x) * (p.X - x) + (p.Z - z) * (p.Z - z);
                if (d < bd) { bd = d; best = t; }
            }
        }
        return best;
    }

    /// <summary>Whether a vehicle may drive at (x, z): not in a river or lake (bridges are fine).</summary>
    public bool Drivable(float x, float z)
    {
        int t = HexAt(x, z);
        return !(Map.River[t] && !Map.Bridge[t]);
    }

    // ------------------------------------------------------------------ building

    private void RasterRoads()
    {
        _roadCell = new bool[_gw * _gd];
        int reach = Cell <= 5 ? 1 : 0; // roads about 15 m wide
        for (int k = 0; k + 1 < Map.RoadLinks.Length; k += 2)
        {
            Vector3 a = HexCenter(Map.RoadLinks[k]);
            Vector3 b = HexCenter(Map.RoadLinks[k + 1]);
            float len = (b - a).Length();
            for (float s = 0f; s <= len; s += 2)
            {
                Vector3 p = a.Lerp(b, s / Math.Max(1, len));
                for (int dj = -reach; dj <= reach; dj++)
                    for (int di = -reach; di <= reach; di++)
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
        SmoothHeight(x, z, out float hills);
        h -= hills; // coloured by elevation level, not by the swells over it
        int t = HexAt(x, z);
        Color c = ElevCol[Math.Clamp((int)Math.Round(Math.Max(0, h) / LevelHeight), 0, 4)];
        if (Map.Forest[t]) c = c.Lerp(new Color(0.2f, 0.36f, 0.18f), 0.6f);
        if (Map.Feat[t] == "City") c = c.Lerp(new Color(0.45f, 0.45f, 0.47f), 0.5f);
        if (Map.River[t] && !Map.Bridge[t]) c = new Color(0.35f, 0.33f, 0.25f);
        if (_roadCell[j * _gw + i]) c = new Color(0.62f, 0.55f, 0.4f);
        return c;
    }

    private void BuildGround()
    {
        Vector3[] verts = new Vector3[_gw * _gd];
        Color[] cols = new Color[verts.Length];
        Vector3[] norms = new Vector3[verts.Length];
        for (int j = 0; j < _gd; j++)
            for (int i = 0; i < _gw; i++)
            {
                int k = j * _gw + i;
                float h = _grid[k];
                verts[k] = new Vector3(i * Cell, h, j * Cell);
                cols[k] = GroundColor(i, j, h);
                float hl = _grid[j * _gw + Math.Max(0, i - 1)], hr = _grid[j * _gw + Math.Min(_gw - 1, i + 1)];
                float hd = _grid[Math.Max(0, j - 1) * _gw + i], hu = _grid[Math.Min(_gd - 1, j + 1) * _gw + i];
                norms[k] = new Vector3(hl - hr, 2 * Cell, hd - hu).Normalized();
            }
        int[] idx = new int[(_gw - 1) * (_gd - 1) * 6];
        int q = 0;
        for (int j = 0; j < _gd - 1; j++)
            for (int i = 0; i < _gw - 1; i++)
            {
                int a = j * _gw + i, b = a + 1, c = a + _gw, d = c + 1;
                idx[q++] = a; idx[q++] = b; idx[q++] = c;
                idx[q++] = b; idx[q++] = d; idx[q++] = c;
            }
        Godot.Collections.Array arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = norms;
        arrays[(int)Mesh.ArrayType.Color] = cols;
        arrays[(int)Mesh.ArrayType.Index] = idx;
        ArrayMesh mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        MeshInstance3D mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = GroundMaterial() };
        AddChild(mi);

        // a skirt of open ground around the map, so its edges do not end in the void
        MeshInstance3D skirt = new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(Width + 8000, Depth + 8000) },
            Position = new Vector3(Width / 2, -3, Depth / 2),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = ElevCol[0], Roughness = 1 },
        };
        AddChild(skirt);

        // collision: a heightfield on the same grid (one height per vertex, a unit apart, centred on its origin), scaled up
        // uniformly to Cell; heights are divided by Cell to make up for the scale
        float[] heights = new float[_grid.Length];
        for (int k = 0; k < heights.Length; k++) heights[k] = _grid[k] / Cell;
        HeightMapShape3D shape = new HeightMapShape3D { MapWidth = _gw, MapDepth = _gd, MapData = heights };
        StaticBody3D body = _groundBody = new StaticBody3D();
        body.AddChild(new CollisionShape3D
        {
            Shape = shape,
            Position = new Vector3((_gw - 1) * Cell / 2, 0, (_gd - 1) * Cell / 2),
            Scale = new Vector3(Cell, Cell, Cell),
        });
        AddChild(body);
    }

    private void BuildWater()
    {
        SurfaceTool st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        bool any = false;
        for (int t = 0; t < Map.W * Map.H; t++)
        {
            if (!Map.River[t] || Map.Bridge[t]) continue;
            any = true;
            Vector3 c = HexCenter(t);
            float y = Map.Elev[t] * LevelHeight - 1.2f;
            float r = _hm * 0.62f;
            for (int k = 0; k < 6; k++)
            {
                float a0 = Mathf.Pi / 3 * k + Mathf.Pi / 6;
                float a1 = Mathf.Pi / 3 * (k + 1) + Mathf.Pi / 6;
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
            uint x = (uint)(a * 374761393 + b * 668265263);
            x = (x ^ (x >> 13)) * 1274126177u;
            return x ^ (x >> 16);
        }
    }

    private static float H01(int a, int b) => (Hash(a, b) & 0xFFFF) / 65535f;

    private readonly List<Rid> _treeBodies = new();
    private readonly Dictionary<int, CylinderShape3D> _trunkShapes = new();

    /// <summary>A static body (on the server, no node) for one forest hex's trunks, so trees stop people and vehicles.</summary>
    private Rid TreeBody()
    {
        Rid b = PhysicsServer3D.BodyCreate();
        PhysicsServer3D.BodySetMode(b, PhysicsServer3D.BodyMode.Static);
        PhysicsServer3D.BodySetSpace(b, GetWorld3D().Space);
        PhysicsServer3D.BodySetCollisionLayer(b, 1 | WallLayer);
        PhysicsServer3D.BodySetCollisionMask(b, 0);
        _treeBodies.Add(b);
        return b;
    }

    /// <summary>A trunk's cylinder (radius 0.35 s, 3 hs tall), shared between trees of about the same size (5 cm steps).</summary>
    private Rid TrunkShape(float s, float hs)
    {
        int key = (int)Math.Round(s * 20) * 1000 + (int)Math.Round(hs * 20);
        if (!_trunkShapes.TryGetValue(key, out CylinderShape3D shape))
        {
            shape = new CylinderShape3D { Radius = (float)Math.Round(s * 20) / 20 * 0.35f, Height = (float)Math.Round(hs * 20) / 20 * 3 };
            _trunkShapes[key] = shape;
        }
        return shape.GetRid();
    }

    public override void _ExitTree()
    {
        foreach (Rid b in _treeBodies) PhysicsServer3D.FreeRid(b);
        _treeBodies.Clear();
    }

    public void BuildTrees()
    {
        _trees?.QueueFree();
        _treeObs.Clear();
        foreach (Rid b in _treeBodies) PhysicsServer3D.FreeRid(b);
        _treeBodies.Clear();
        List<Transform3D> pts = new List<Transform3D>();
        for (int t = 0; t < Map.W * Map.H; t++)
        {
            if (!Map.Forest[t]) continue;
            Vector3 c = HexCenter(t);
            Rid body = TreeBody();
            int perHex = (int)(34 * _hm * _hm / 10000); // as dense as ever whatever the hex size
            for (int k = 0; k < perHex; k++)
            {
                float ang = H01(t, k) * Mathf.Tau;
                float rad = Mathf.Sqrt(H01(t, k + 1000)) * _hm * 0.55f;
                float x = c.X + Mathf.Cos(ang) * rad;
                float z = c.Z + Mathf.Sin(ang) * rad;
                float s = 0.8f + H01(t, k + 2000) * 0.7f;
                Basis basis = Basis.Identity.Scaled(new Vector3(s, s * (0.9f + H01(t, k + 3000) * 0.5f), s));
                pts.Add(new Transform3D(basis, new Vector3(x, HeightAt(x, z), z)));
                float hs = s * (0.9f + H01(t, k + 3000) * 0.5f);
                float y0 = HeightAt(x, z);
                _treeObs.Add(new Obs(false, x, z, 0.35f * s, 0, y0, y0 + 3 * hs));
                PhysicsServer3D.BodyAddShape(body, TrunkShape(s, hs), new Transform3D(Basis.Identity, new Vector3(x, y0 + 1.5f * hs, z)));
                _treeObs.Add(new Obs(false, x, z, 2.4f * s, 0, y0 + 2 * hs, y0 + 4.5f * hs));
                _treeObs.Add(new Obs(false, x, z, 1.2f * s, 0, y0 + 4.5f * hs, y0 + 7 * hs));
            }
        }
        SurfaceTool tree = new SurfaceTool();
        tree.Begin(Mesh.PrimitiveType.Triangles);
        tree.SetColor(new Color(0.35f, 0.25f, 0.15f));
        AddCone(tree, 0, 0.35f, 0.3f, 3.0f, 6);
        tree.SetColor(new Color(0.15f, 0.33f, 0.14f));
        AddCone(tree, 2.0f, 3.2f, 0.0f, 8.0f, 8);
        tree.GenerateNormals();
        MultiMesh mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = tree.Commit(), InstanceCount = pts.Count };
        for (int i = 0; i < pts.Count; i++) mm.SetInstanceTransform(i, pts[i]);
        _trees = new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 1 } };
        AddChild(_trees);
        IndexObstacles();
    }

    // ------------------------------------------------------------------ what stops rounds

    /// <summary>A tree's trunk or crown layer (upright cylinder, radius R) or a building (box, half sizes R and HZ), Y0..Y1.</summary>
    private readonly record struct Obs(bool Box, float X, float Z, float R, float HZ, float Y0, float Y1, float Cos = 1, float Sin = 0); // a box may be turned: its X axis (Cos, Sin) on the ground
    private readonly List<Obs> _treeObs = new(), _bldObs = new();
    private int _loneBuildings; // the first of _bldObs are whole buildings (factories, oil); after them the towns' house parts
    private List<Obs>[] _obsCells = [];
    private int _ogw, _ogh;
    private const float ObsCell = 25;

    /// <summary>Files every tree and building by 25 m cell (the server's Obstacles does the same).</summary>
    private void IndexObstacles()
    {
        _ogw = (int)(_hm * (Map.W + 1) / ObsCell) + 2;
        _ogh = (int)(_hm * 0.8660254f * Map.H / ObsCell) + 2;
        _obsCells = new List<Obs>[_ogw * _ogh];
        foreach (Obs o in _treeObs) FileObstacle(o);
        foreach (Obs o in _bldObs) FileObstacle(o);
    }

    private void FileObstacle(Obs o)
    {
        float rz = o.Box ? MathF.Abs(o.R * o.Sin) + MathF.Abs(o.HZ * o.Cos) : o.R, rx = o.Box ? MathF.Abs(o.R * o.Cos) + MathF.Abs(o.HZ * o.Sin) : o.R;
        int i0 = Math.Max(0, (int)((o.X - rx) / ObsCell)), i1 = Math.Min(_ogw - 1, (int)((o.X + rx) / ObsCell));
        int j0 = Math.Max(0, (int)((o.Z - rz) / ObsCell)), j1 = Math.Min(_ogh - 1, (int)((o.Z + rz) / ObsCell));
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
                (_obsCells[j * _ogw + i] ??= new List<Obs>()).Add(o);
    }

    /// <summary>Where along a→b (0..1) it first meets a tree or building, or -1.</summary>
    public float SegObstacle(Vector3 a, Vector3 b)
    {
        if (_obsCells.Length == 0) return -1;
        float best = -1f;
        float len = new Vector2(b.X - a.X, b.Z - a.Z).Length();
        int n = Math.Max(1, (int)Math.Ceiling(len / (ObsCell * 0.5f)));
        int last = -1;
        for (int k = 0; k <= n; k++)
        {
            Vector3 q = a.Lerp(b, k / (float)n);
            int i = (int)Math.Floor(q.X / ObsCell), j = (int)Math.Floor(q.Z / ObsCell);
            if (i < 0 || j < 0 || i >= _ogw || j >= _ogh) continue;
            int idx = j * _ogw + i;
            if (idx == last) continue;
            last = idx;
            List<Obs> cell = _obsCells[idx];
            if (cell == null) continue;
            foreach (Obs o in cell)
            {
                float t = o.Box ? SegAabb(Turned(a, o), Turned(b, o), new Vector3(-o.R, o.Y0, -o.HZ), new Vector3(o.R, o.Y1, o.HZ)) : SegCylinder(a, b, o);
                if (t >= 0 && (best < 0 || t < best)) best = t;
            }
            if (best >= 0 && best <= k / (float)n) break;
        }
        return best;
    }

    /// <summary>A point in a box obstacle's own frame (from its middle on the ground; height as is).</summary>
    private static Vector3 Turned(Vector3 p, Obs o)
    {
        float dx = p.X - o.X, dz = p.Z - o.Z;
        return new Vector3(dx * o.Cos + dz * o.Sin, p.Y, -dx * o.Sin + dz * o.Cos);
    }

    private static float SegAabb(Vector3 a, Vector3 b, Vector3 lo, Vector3 hi)
    {
        Vector3 d = b - a;
        float t0 = 0, t1 = 1;
        for (int ax = 0; ax < 3; ax++)
        {
            if (Math.Abs(d[ax]) < 1e-9f)
            {
                if (a[ax] < lo[ax] || a[ax] > hi[ax]) return -1;
                continue;
            }
            float u0 = (lo[ax] - a[ax]) / d[ax];
            float u1 = (hi[ax] - a[ax]) / d[ax];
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
        float qa = dx * dx + dz * dz;
        float qb = 2 * (fx * dx + fz * dz);
        float qc = fx * fx + fz * fz - o.R * o.R;
        float t0, t1;
        if (qa < 1e-9f)
        {
            if (qc > 0) return -1;
            (t0, t1) = (0f, 1f);
        }
        else
        {
            float disc = qb * qb - 4 * qa * qc;
            if (disc < 0) return -1;
            float sq = MathF.Sqrt(disc);
            t0 = (-qb - sq) / (2 * qa);
            t1 = (-qb + sq) / (2 * qa);
        }
        float dy = b.Y - a.Y;
        if (Math.Abs(dy) < 1e-6f)
        {
            if (a.Y < o.Y0 || a.Y > o.Y1) return -1;
        }
        else
        {
            float u0 = (o.Y0 - a.Y) / dy;
            float u1 = (o.Y1 - a.Y) / dy;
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
        for (int k = 0; k < seg; k++)
        {
            float a0 = Mathf.Tau * k / seg;
            float a1 = Mathf.Tau * (k + 1) / seg;
            Vector3 p0 = new Vector3(Mathf.Cos(a0) * r0, y0, Mathf.Sin(a0) * r0);
            Vector3 p1 = new Vector3(Mathf.Cos(a1) * r0, y0, Mathf.Sin(a1) * r0);
            Vector3 q0 = new Vector3(Mathf.Cos(a0) * r1, y1, Mathf.Sin(a0) * r1);
            Vector3 q1 = new Vector3(Mathf.Cos(a1) * r1, y1, Mathf.Sin(a1) * r1);
            st.AddVertex(p0); st.AddVertex(p1); st.AddVertex(q0);
            st.AddVertex(p1); st.AddVertex(q1); st.AddVertex(q0);
        }
    }

    /// <summary>An axis-aligned box centred at c with size s.</summary>
    public static void AddBox(SurfaceTool st, Vector3 c, Vector3 s)
    {
        Vector3 h = s / 2;
        Vector3[] p =
        [
            c + new Vector3(-h.X, -h.Y, -h.Z), c + new Vector3(h.X, -h.Y, -h.Z), c + new Vector3(h.X, h.Y, -h.Z), c + new Vector3(-h.X, h.Y, -h.Z),
            c + new Vector3(-h.X, -h.Y, h.Z), c + new Vector3(h.X, -h.Y, h.Z), c + new Vector3(h.X, h.Y, h.Z), c + new Vector3(-h.X, h.Y, h.Z),
        ];
        int[][] faces = [[0, 3, 2, 1], [4, 5, 6, 7], [0, 4, 7, 3], [1, 2, 6, 5], [3, 7, 6, 2], [0, 1, 5, 4]];
        foreach (int[] f in faces)
        {
            st.AddVertex(p[f[0]]); st.AddVertex(p[f[2]]); st.AddVertex(p[f[1]]);
            st.AddVertex(p[f[0]]); st.AddVertex(p[f[3]]); st.AddVertex(p[f[2]]);
        }
    }

    private void BuildFeatures()
    {
        _bldObs.Clear();
        StaticBody3D bodyShapes = new StaticBody3D { CollisionLayer = 1 | WallLayer };
        AddChild(bodyShapes);
        SurfaceTool st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        void Building(Vector3 at, Vector3 size, Color col)
        {
            st.SetColor(col);
            Vector3 c = at + new Vector3(0, size.Y / 2 - 1, 0);
            _bldObs.Add(new Obs(true, c.X, c.Z, size.X / 2, size.Z / 2, c.Y - size.Y / 2, c.Y + size.Y / 2));
            AddBox(st, c, size);
            CollisionShape3D cs = new CollisionShape3D { Shape = new BoxShape3D { Size = size }, Position = c };
            bodyShapes.AddChild(cs);
        }
        for (int t = 0; t < Map.W * Map.H; t++)
        {
            Vector3 c = HexCenter(t);
            switch (Map.Feat[t])
            {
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
                float y = Map.Elev[t] * LevelHeight + 0.3f;
                st.SetColor(new Color(0.45f, 0.33f, 0.2f));
                AddBox(st, new Vector3(c.X, y, c.Z), new Vector3(14, 0.8f, 70));
            }
        }
        st.GenerateNormals();
        AddChild(new MeshInstance3D { Mesh = st.Commit(), MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.9f } });
        int lone = _bldObs.Count;
        BuildTowns(bodyShapes);
        _loneBuildings = lone;
        IndexObstacles();

        // objective flags (coloured by owner, updated by UpdateOwners)
        _flags = new Node3D();
        AddChild(_flags);
        for (int t = 0; t < Map.W * Map.H; t++)
        {
            string f = Map.Feat[t];
            if (f == "None") continue;
            Vector3 c = HexCenter(t);
            float y = HeightAt(c.X + 20, c.Z + 20);
            MeshInstance3D pole = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.2f, BottomRadius = 0.2f, Height = 22 }, Position = new Vector3(c.X + 20, y + 11, c.Z + 20) };
            pole.MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.8f, 0.8f, 0.8f) };
            _flags.AddChild(pole);
            MeshInstance3D flag = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(7, 4, 0.2f) }, Position = new Vector3(c.X + 23.5f, y + 20, c.Z + 20) };
            flag.MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.9f, 0.9f, 0.9f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
            _flags.AddChild(flag);
            _flagList.Add((t, flag));
        }
    }

    public void UpdateOwners(int[] owner)
    {
        foreach ((int t, MeshInstance3D flag) in _flagList)
        {
            int o = t < owner.Length ? owner[t] : -1;
            Color col = o == 0 ? new Color(0.25f, 0.5f, 1f) : o == 1 ? new Color(1f, 0.3f, 0.25f) : new Color(0.9f, 0.9f, 0.9f);
            ((StandardMaterial3D)flag.MaterialOverride).AlbedoColor = col;
        }
    }
}

public static class MapViewExt
{
    public static int Col(this MapView m, int t) => t % m.W;
    public static int Row(this MapView m, int t) => t / m.W;
}
