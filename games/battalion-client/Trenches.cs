using System;
using System.Collections.Generic;
using Godot;

namespace Battalion;

/// <summary>A trench as the server sends it (Dugout): its line of posts, which of them are joined to the next, and how far it is dug (1 to 3).</summary>
public sealed record DugoutView(int Tile, int Stage, Vector2[] Posts, bool[] Joined)
{
    /// <summary>The server's TrenchDepth.</summary>
    public float Depth => Stage switch { 0 => 0, 1 => 0.45f, 2 => 0.8f, _ => 1.0f };

    /// <summary>How far (x, z) is from the trench's line.</summary>
    public float Distance(Vector2 p)
    {
        float best = float.MaxValue;
        for (int i = 0; i < Posts.Length; i++)
        {
            Vector2 a = Posts[i], d = Joined[i] ? Posts[i + 1] - a : Vector2.Zero;
            float s = d.LengthSquared() < 1e-6f ? 0 : Math.Clamp((p - a).Dot(d) / d.LengthSquared(), 0, 1);
            best = Math.Min(best, p.DistanceSquaredTo(a + d * s));
        }
        return Mathf.Sqrt(best);
    }
}

/// <summary>
/// The trenches in the ground. The ground's own mesh has a hole (its shader leaves the cell out) for every 5 m cell a trench touches, and a fine patch fills
/// it: the floor, the walls and the earth thrown up along the edges. Patches are drawn, and stop people and shots, by blocks of 10 × 10 cells.
/// </summary>
public partial class Terrain
{
    /// <summary>Physics layers: the open ground is on the first alone, walls and trees on the second too, the trenches on the third.</summary>
    public const uint WallLayer = 2, TrenchLayer = 4;
    /// <summary>How high the earth thrown up beside a trench stands (the server's TrenchLip).</summary>
    public const float Lip = 0.2f;
    private const int Fine = 16, BlockCells = 10;
    private readonly Dictionary<int, DugoutView> _dugouts = new();
    private readonly Dictionary<int, List<DugoutView>> _dugCells = new();
    private readonly HashSet<int> _openCells = new(); // cells whose patch is up
    private readonly Dictionary<int, (MeshInstance3D Mesh, StaticBody3D Body)> _blocks = new();
    private readonly Queue<int> _dirtyBlocks = new();
    private Image _holes;
    private ImageTexture _holesTexture;
    private StaticBody3D _groundBody;

    /// <summary>The open ground, for shots that go on into a trench.</summary>
    public Rid GroundRid => _groundBody.GetRid();

    private const string GroundShader = """
        shader_type spatial;
        uniform sampler2D holes : filter_nearest, repeat_disable;
        uniform float cell = 5.0;
        varying vec3 at;
        void vertex() { at = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; }
        void fragment() {
            if (texelFetch(holes, ivec2(floor(at.xz / cell)), 0).r > 0.5) discard;
            ALBEDO = pow(COLOR.rgb, vec3(2.2));
            ROUGHNESS = 1.0;
        }
        """;

    private Material GroundMaterial()
    {
        _holes = Image.CreateEmpty(_gw, _gd, false, Image.Format.R8);
        _holesTexture = ImageTexture.CreateFromImage(_holes);
        ShaderMaterial m = new ShaderMaterial { Shader = new Shader { Code = GroundShader } };
        m.SetShaderParameter("holes", _holesTexture);
        m.SetShaderParameter("cell", Cell);
        return m;
    }

    private void ForgetTrenches()
    {
        _dugouts.Clear(); _dugCells.Clear(); _openCells.Clear(); _blocks.Clear(); _dirtyBlocks.Clear();
    }

    private int BlockOf(int cell) => cell / _gw / BlockCells * _gw + cell % _gw / BlockCells;

    /// <summary>Takes in the server's trenches: those new or dug deeper have their patches made, a few blocks a frame (DigSome).</summary>
    public void SetTrenches(Dictionary<int, DugoutView> now)
    {
        HashSet<int> dirty = new HashSet<int>();
        foreach (DugoutView was in new List<DugoutView>(_dugouts.Values))
        {
            if (now.TryGetValue(was.Tile, out DugoutView d) && d.Stage == was.Stage && d.Posts[0] == was.Posts[0]) continue;
            foreach (int c in CellsOf(was)) if (_dugCells.TryGetValue(c, out List<DugoutView> l)) { l.Remove(was); dirty.Add(BlockOf(c)); }
            _dugouts.Remove(was.Tile);
        }
        foreach (DugoutView d in now.Values)
        {
            if (d.Stage == 0 || _dugouts.ContainsKey(d.Tile)) continue;
            _dugouts[d.Tile] = d;
            foreach (int c in CellsOf(d))
            {
                if (!_dugCells.TryGetValue(c, out List<DugoutView> l)) _dugCells[c] = l = new List<DugoutView>();
                l.Add(d);
                dirty.Add(BlockOf(c));
            }
        }
        foreach (int b in dirty) if (!_dirtyBlocks.Contains(b)) _dirtyBlocks.Enqueue(b);
    }

    /// <summary>The ground cells a trench or its thrown-up earth reaches into.</summary>
    private IEnumerable<int> CellsOf(DugoutView d)
    {
        Vector2 lo = d.Posts[0], hi = lo;
        foreach (Vector2 p in d.Posts) { lo = lo.Min(p); hi = hi.Max(p); }
        for (int j = Math.Max(0, (int)((lo.Y - 3) / Cell)); j <= Math.Min(_gd - 2, (int)((hi.Y + 3) / Cell)); j++)
            for (int i = Math.Max(0, (int)((lo.X - 3) / Cell)); i <= Math.Min(_gw - 2, (int)((hi.X + 3) / Cell)); i++)
            {
                // near enough to some point of the cell
                bool touches = false;
                for (int k = 0; k < 25 && !touches; k++) touches = d.Distance(new Vector2((i + k % 5 / 4f) * Cell, (j + k / 5 / 4f) * Cell)) < 2.9f;
                if (touches) yield return j * _gw + i;
            }
    }

    /// <summary>Whether (x, z) is in a cell drawn as a patch (the open ground has a hole there).</summary>
    public bool InTrenchCell(float x, float z) => _openCells.Contains((int)(z / Cell) * _gw + (int)(x / Cell));

    /// <summary>How far the ground is dug away (negative) or thrown up at (x, z): the server's TrenchDrop, and the lip beside it.</summary>
    private float Dig(int cell, float x, float z)
    {
        if (!_dugCells.TryGetValue(cell, out List<DugoutView> list)) return 0;
        float deep = 0, high = 0;
        foreach (DugoutView d in list)
        {
            float at = d.Distance(new Vector2(x, z));
            if (at < 1) deep = Math.Min(deep, -d.Depth * Math.Clamp((1 - at) * 2, 0, 1));
            else if (at < 2.3f) high = Math.Max(high, Lip * Math.Min(1, d.Depth + 0.3f) * (at < 1.3f ? (at - 1) / 0.3f : Math.Min(1, (2.3f - at) / 0.8f)));
        }
        return deep < 0 ? deep : high;
    }

    /// <summary>Height of what a man stands on at (x, z): the ground, or the floor of a trench.</summary>
    public float FloorAt(float x, float z)
    {
        float y = HeightAt(x, z);
        if (_dugCells.Count == 0) return y;
        return y + Dig((int)(z / Cell) * _gw + (int)(x / Cell), x, z);
    }

    /// <summary>The server's HitsLip: a round that would hit a man at p, down in a trench, at t along a→b, strikes the trench's edge first.</summary>
    public bool HitsLip(Vector3 p, Vector3 a, Vector3 b, float t)
    {
        if (HeightAt(p.X, p.Z) - p.Y < 0.3f) return false;
        Vector3 d = b - a;
        float flat = new Vector2(d.X, d.Z).Length();
        if (flat < 1e-3f) return false;
        Vector3 q = a + d * t - d / flat * 0.9f;
        return q.Y < HeightAt(q.X, q.Z) + Lip;
    }

    public override void _Process(double delta)
    {
        if (_dirtyBlocks.Count == 0) return;
        for (int k = 0; k < 3 && _dirtyBlocks.Count > 0; k++) BuildBlock(_dirtyBlocks.Dequeue());
        _holesTexture.Update(_holes);
    }

    private void BuildBlock(int block)
    {
        if (_blocks.Remove(block, out (MeshInstance3D Mesh, StaticBody3D Body) old)) { old.Mesh.QueueFree(); old.Body.QueueFree(); }
        int bi = block % _gw * BlockCells, bj = block / _gw * BlockCells;
        List<Vector3> verts = new List<Vector3>(), norms = new List<Vector3>(), faces = new List<Vector3>();
        List<Color> cols = new List<Color>();
        List<int> idx = new List<int>();
        Color earth = new Color(0.43f, 0.33f, 0.22f), floor = new Color(0.3f, 0.23f, 0.16f);
        const int N = Fine + 1;
        float step = Cell / Fine;
        float[,] y = new float[N + 2, N + 2], dig = new float[N + 2, N + 2];
        for (int j = bj; j < Math.Min(_gd - 1, bj + BlockCells); j++)
            for (int i = bi; i < Math.Min(_gw - 1, bi + BlockCells); i++)
            {
                int cell = j * _gw + i;
                bool open = _dugCells.TryGetValue(cell, out List<DugoutView> list) && list.Count > 0;
                if (open != _openCells.Contains(cell))
                {
                    _holes.SetPixel(i, j, open ? Colors.White : Colors.Black);
                    if (open) _openCells.Add(cell); else _openCells.Remove(cell);
                }
                if (!open) continue;
                for (int v = 0; v < N + 2; v++)
                    for (int u = 0; u < N + 2; u++)
                    {
                        float x = i * Cell + (u - 1) * step, z = j * Cell + (v - 1) * step;
                        dig[u, v] = Dig(cell, x, z);
                        y[u, v] = HeightAt(x, z) + dig[u, v];
                    }
                Color c00 = GroundColor(i, j, _grid[cell]), c10 = GroundColor(i + 1, j, _grid[cell + 1]), c01 = GroundColor(i, j + 1, _grid[cell + _gw]), c11 = GroundColor(i + 1, j + 1, _grid[cell + _gw + 1]);
                int first = verts.Count;
                for (int v = 1; v <= N; v++)
                    for (int u = 1; u <= N; u++)
                    {
                        float fu = (u - 1) / (float)Fine, fv = (v - 1) / (float)Fine, d = dig[u, v];
                        float bare = 0; // no grass where the earth was moved, nor right beside it
                        for (int k = 0; k < 9; k++) bare = Math.Max(bare, Math.Abs(dig[u - 1 + k % 3, v - 1 + k / 3]));
                        verts.Add(new Vector3(i * Cell + (u - 1) * step, y[u, v], j * Cell + (v - 1) * step));
                        norms.Add(new Vector3(y[u - 1, v] - y[u + 1, v], 2 * step, y[u, v - 1] - y[u, v + 1]).Normalized());
                        Color ground = c00.Lerp(c10, fu).Lerp(c01.Lerp(c11, fu), fv);
                        cols.Add(d < -0.02f ? earth.Lerp(floor, Math.Min(1, -d)) : ground.Lerp(earth, Math.Min(1, bare / 0.08f)));
                    }
                for (int v = 0; v < Fine; v++)
                    for (int u = 0; u < Fine; u++)
                    {
                        int a = first + v * N + u, b = a + 1, c = a + N, e = c + 1;
                        foreach (int k in new[] { a, b, c, b, e, c }) { idx.Add(k); faces.Add(verts[k]); }
                    }
            }
        if (idx.Count == 0) return;
        Godot.Collections.Array arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = norms.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = cols.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
        ArrayMesh mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        MeshInstance3D mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 1 } };
        AddChild(mi);
        StaticBody3D body = new StaticBody3D { CollisionLayer = TrenchLayer, CollisionMask = 0 };
        body.AddChild(new CollisionShape3D { Shape = new ConcavePolygonShape3D { Data = faces.ToArray() } });
        AddChild(body);
        _blocks[block] = (mi, body);
    }
}
