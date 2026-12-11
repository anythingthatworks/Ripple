using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Battalion;

/// <summary>
/// The strategy layer (the server's NetStrategy) drawn over the battlefield: every point worth holding (towns, factories, oil,
/// bridges, crossroads, supply roads, hills) as a ring with its name, the positions to shoot at them from (2nd order, each with a thin line to its point), and each point's cheapest truck route to each side's supply (arrows toward supply). Lines keep the same width on screen however far away
/// they are, and show through hills. F2 shows and hides it, with a key at the top right.
/// </summary>
public partial class StrategyOverlay : Node3D
{
    private static readonly Color FireLineCol = new(1f, 0.95f, 0.55f, 0.6f);
    private static readonly Color AssaultCol = new(0.35f, 1f, 0.45f);
    private static readonly Color FireCol = new(1f, 0.95f, 0.55f), StagingCol = new(0.8f, 0.82f, 0.88f);
    private static readonly Color[] SideCol = [new(0.15f, 0.4f, 1f), new(1f, 0.18f, 0.12f)];

    private sealed class Point
    {
        public Vector3 At;
        public float Radius;
        public Color Col;
        public string Text = "";
        public int Tier;
    }

    private ImmediateMesh _mesh;
    private MeshInstance3D _tint; // the territory: each hex washed in its side's colour, built once per strategy layer
    private static readonly Color FrontCol = new(1f, 1f, 1f, 0.95f);
    private readonly List<Label3D> _labels = new();
    private readonly List<(Vector3[] Line, Color Col, float Px)> _paths = new();
    private readonly List<(Vector3 Tip, Vector3 Dir, Color Col)> _arrows = new();
    private readonly List<Point> _points = new();
    private int _builtVersion = -1, _builtMap = -1;
    private NetClient _net;
    private Terrain _terrain;
    private PanelContainer _key;
    private Label _keyText;

    public bool Shown { get; private set; }

    public void Init(NetClient net, Terrain terrain)
    {
        _net = net;
        _terrain = terrain;
    }

    public override void _Ready()
    {
        _mesh = new ImmediateMesh();
        AddChild(new MeshInstance3D
        {
            Mesh = _mesh,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, NoDepthTest = true,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, RenderPriority = 5,
            },
        });
        _tint = new MeshInstance3D
        {
            Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, RenderPriority = 4,
            },
        };
        AddChild(_tint);
        CanvasLayer layer = new CanvasLayer { Layer = 7 };
        AddChild(layer);
        _key = new PanelContainer { AnchorLeft = 1, AnchorRight = 1, OffsetLeft = -560, OffsetRight = -12, OffsetTop = 12, Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _key.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0.06f, 0.07f, 0.09f, 0.82f), ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 8, ContentMarginBottom = 8, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6, CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6 });
        _keyText = new Label();
        _keyText.AddThemeFontSizeOverride("font_size", 14);
        _key.AddChild(_keyText);
        layer.AddChild(_key);
    }

    public void Toggle() => SetShown(!Shown);

    private void SetShown(bool on)
    {
        Shown = on;
        _key.Visible = on;
        _tint.Visible = on;
        if (!on)
        {
            _mesh.ClearSurfaces();
            foreach (Label3D l in _labels) l.Visible = false;
        }
    }

    public override void _Process(double delta)
    {
        if (!Shown || _net?.Map == null || _terrain?.Map == null) return;
        if (_builtVersion != _net.StrategyVersion || _builtMap != _net.MapVersion) Build();
        Camera3D cam = GetViewport().GetCamera3D();
        if (cam == null) return;
        _mesh.ClearSurfaces();
        _mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        for (int i = 0; i < 3; i++) { _mesh.SurfaceSetColor(Colors.Transparent); _mesh.SurfaceAddVertex(Vector3.Zero); } // never an empty surface
        foreach ((Vector3[] line, Color col, float px) in _paths)
            for (int i = 1; i < line.Length; i++) Line(cam, line[i - 1], line[i], col, px);
        foreach ((Vector3 tip, Vector3 dir, Color col) in _arrows)
        {
            float s = PixelMetres(cam, tip) * 16; // arrowheads 16 pixels long wherever they are
            Vector3 across = new Vector3(-dir.Z, 0, dir.X);
            Vector3 t = tip + dir * s * 0.5f;
            Line(cam, t - dir * s + across * s * 0.6f, t, col, 4.5f);
            Line(cam, t - dir * s - across * s * 0.6f, t, col, 4.5f);
        }
        foreach (Point p in _points)
        {
            float stem = p.Tier >= 2 ? 0 : 30;
            Ring(cam, p.At, p.Radius, p.Col, p.Tier >= 2 ? 3 : 4);
            if (stem > 0) Line(cam, p.At, p.At + Vector3.Up * stem, p.Col, 3);
        }
        _mesh.SurfaceEnd();
    }

    /// <summary>Drapes every pathway over the ground and places every point, once per strategy layer (and map).</summary>
    private void Build()
    {
        _builtVersion = _net.StrategyVersion;
        _builtMap = _net.MapVersion;
        _paths.Clear();
        _arrows.Clear();
        _points.Clear();
        MapView m = _net.Map;
        int n = m.W * m.H;
        Vector3 Ground(Vector3 p, float up) => new(p.X, _terrain.HeightAt(p.X, p.Z) + up, p.Z);
        BuildTerritory(m, n, Ground);
        // each 1st-order point's cheapest truck route back to each side's supply, in that side's colour, a little to the left
        // going toward supply (so blue and red on one road run side by side), with arrowheads toward supply every 10 hexes;
        // where routes of one side share road it is drawn once
        HashSet<(int, int, int)> drawn = new();
        HashSet<(int, int)> arrowAt = new();
        foreach (StrategyNodeView p in _net.StrategyNodes)
        {
            if (p.Tier != 1) continue;
            for (int side = 0; side < 2 && side < p.SupplyPath.Length; side++)
            {
                int[] path = p.SupplyPath[side];
                for (int i = 1; i < path.Length; i++)
                {
                    int a = path[i - 1], b = path[i];
                    if (a < 0 || a >= n || b < 0 || b >= n || !drawn.Add((a, b, side))) continue;
                    Vector3 ca = _terrain.HexCenter(a), cb = _terrain.HexCenter(b);
                    Vector3 left = new Vector3((cb - ca).Z, 0, -(cb - ca).X).Normalized() * 5;
                    Vector3[] seg = new Vector3[5];
                    for (int s = 0; s < seg.Length; s++) seg[s] = Ground(ca.Lerp(cb, s / 4f) + left, 4);
                    _paths.Add((seg, SideCol[side], 4f));
                    if (i % 10 == 5 && arrowAt.Add((a, side))) _arrows.Add((Ground(ca.Lerp(cb, 0.5f) + left, 4), (cb - ca).Normalized(), SideCol[side]));
                }
            }
        }
        Dictionary<int, StrategyNodeView> byId = _net.StrategyNodes.ToDictionary(p => p.Id);
        // a position aimed at a point its own side holds is faded: nothing to take there
        bool Friendly(StrategyNodeView p) => p.Owner >= 0 && byId.TryGetValue(p.Target, out StrategyNodeView t) && t.Owner == p.Owner;
        // each assault point: its shortest walk in to its point, green, with an arrowhead short of the point
        foreach (StrategyNodeView p in _net.StrategyNodes)
        {
            if (p.Kind != "assault") continue;
            Color ac = Friendly(p) ? AssaultCol with { A = 0.12f } : AssaultCol;
            for (int i = 1; i < p.Approach.Length; i++)
            {
                int a = p.Approach[i - 1], b = p.Approach[i];
                if (a < 0 || a >= n || b < 0 || b >= n) continue;
                Vector3 ca = _terrain.HexCenter(a), cb = _terrain.HexCenter(b);
                Vector3[] seg = new Vector3[5];
                for (int s = 0; s < seg.Length; s++) seg[s] = Ground(ca.Lerp(cb, s / 4f), 4);
                _paths.Add((seg, ac, 3f));
                if (i == Math.Max(1, p.Approach.Length - 2)) _arrows.Add((Ground(ca.Lerp(cb, 0.5f), 4), (cb - ca).Normalized(), ac));
            }
        }
        // each 2nd-order position: a thin straight line to the point it shoots at
        foreach (StrategyNodeView p in _net.StrategyNodes)
        {
            if (p.Kind != "fire" || !byId.TryGetValue(p.Target, out StrategyNodeView t) || p.Tile < 0 || p.Tile >= n || t.Tile < 0 || t.Tile >= n) continue;
            Color lc = p.Owner >= 0 ? SideCol[p.Owner] with { A = 0.6f } : FireLineCol; // in its owner's colour
            if (Friendly(p)) lc.A = 0.1f;
            _paths.Add(([Ground(_terrain.HexCenter(p.Tile), 4), Ground(_terrain.HexCenter(t.Tile), 4)], lc, 1.5f));
        }
        foreach (StrategyNodeView p in _net.StrategyNodes)
        {
            if (p.Tile < 0 || p.Tile >= n) continue;
            float hexR = m.HexMeters * 0.55f;
            int side = p.Side;
            (Color col, string text, float r) = p.Kind switch
            {
                "town" => (new Color(1f, 0.6f, 0.25f), "TOWN", hexR * MathF.Sqrt(p.Size) * 1.1f),
                "factory" => (new Color(0.8f, 0.55f, 1f), "FACTORY", hexR * 1.6f),
                "oil" => (new Color(0.8f, 0.55f, 1f), "OIL", hexR * 1.6f),
                "bridge" => (new Color(0.35f, 0.9f, 1f), "BRIDGE", hexR * 1.4f),
                "crossroads" => (new Color(1f, 0.9f, 0.3f), "CROSSROADS", hexR * 1.2f),
                "supply" => (side >= 0 ? SideCol[side] : Colors.White, side == 0 ? "BLUE SUPPLY" : side == 1 ? "RED SUPPLY" : "SUPPLY", hexR * 1.6f),
                "fire" => (FireCol, p.Cover == "forest edge" ? "forest edge" : $"{p.Above:+0;-0}m", hexR * 0.9f),
                "staging" => (StagingCol, "", hexR * 0.6f),
                "assault" => (AssaultCol, $"assault: {p.Cover}", hexR * 0.9f),
                _ => (Colors.White, p.Kind.ToUpperInvariant(), hexR),
            };
            if ((p.Tier == 1 || p.Kind == "fire") && p.Owner >= 0) col = SideCol[p.Owner].Lightened(0.25f); // its owner's
            if ((p.Kind == "fire" || p.Kind == "assault") && Friendly(p)) col.A = 0.2f;
            Vector3 c = _terrain.HexCenter(p.Tile);
            _points.Add(new Point { At = Ground(c, 3), Radius = Math.Max(r, p.Tier >= 2 ? 12 : 20), Col = col, Text = text, Tier = p.Tier });
        }
        // labels: one per point, above its stem
        for (int i = 0; i < _points.Count; i++)
        {
            if (i == _labels.Count)
            {
                Label3D l = new Label3D
                {
                    Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, FixedSize = true, PixelSize = 0.0011f,
                    OutlineSize = 10, OutlineModulate = Colors.Black, RenderPriority = 10, OutlineRenderPriority = 9, FontSize = 22,
                };
                AddChild(l);
                _labels.Add(l);
            }
            Label3D lab = _labels[i];
            lab.Visible = true;
            lab.GlobalPosition = _points[i].At + Vector3.Up * (_points[i].Tier >= 2 ? 14 : 36);
            lab.FontSize = _points[i].Tier >= 2 ? 15 : 22;
            lab.Text = _points[i].Text;
            lab.Modulate = _points[i].Col;
            lab.OutlineModulate = Colors.Black with { A = _points[i].Col.A }; // a faded point's label fades whole
        }
        for (int i = _points.Count; i < _labels.Count; i++) _labels[i].Visible = false;
        Dictionary<string, int> kinds = _net.StrategyNodes.GroupBy(p => p.Kind).ToDictionary(g => g.Key, g => g.Count());
        int K(string k) => kinds.TryGetValue(k, out int c) ? c : 0;
        _keyText.Text = $"STRATEGY LAYER   {_net.StrategyNodes.Count(p => p.Tier == 1)} points, {K("fire")} fire positions, {K("assault")} assault points\n" +
            $"1st: towns {K("town")}   factories {K("factory")}   oil {K("oil")}   bridges {K("bridge")}   crossroads {K("crossroads")}\n" +
            "territory: blue and red, each hex to the side whose supply a truck reaches more\n    easily; white: the front. Points and fire positions in their side's colour\n    (positions aimed at their own side's points are faded)\n" +
            "2nd (height above the point): positions to shoot at a point from,\n" +
            "    a thin line to the point\n" +
            "green: assault points: the closest hex of each forest and each stretch of\n    ground a terrain level up, within 20 hexes, with the shortest way in\n" +
            "blue / red: each point's cheapest truck route to each side's supply\n" +
            "    (arrows toward supply)";
    }

    /// <summary>The territory: each hex washed in its side's colour (a mesh draped over the ground, built once), and the
    /// front, a white line along every hex edge where blue territory meets red.</summary>
    private void BuildTerritory(MapView m, int n, Func<Vector3, float, Vector3> ground)
    {
        int[] terr = _net.StrategyTerritory;
        if (terr.Length != n) { _tint.Mesh = null; return; }
        float hm = m.HexMeters, r = hm / MathF.Sqrt(3); // pointy-top hexes: a corner every 60 degrees from +z
        List<Vector3> verts = new List<Vector3>(n * 18);
        List<Color> cols = new List<Color>(n * 18);
        Vector3[] corner = new Vector3[6];
        for (int t = 0; t < n; t++)
        {
            if (terr[t] < 0) continue;
            Color col = SideCol[terr[t]] with { A = 0.11f };
            Vector3 c = _terrain.HexCenter(t), mid = ground(c, 3);
            for (int k = 0; k < 6; k++) corner[k] = ground(c + new Vector3(MathF.Sin(k * MathF.PI / 3), 0, MathF.Cos(k * MathF.PI / 3)) * r, 3);
            for (int k = 0; k < 6; k++)
            {
                verts.Add(mid); verts.Add(corner[k]); verts.Add(corner[(k + 1) % 6]);
                cols.Add(col); cols.Add(col); cols.Add(col);
            }
        }
        ArrayMesh mesh = new ArrayMesh();
        if (verts.Count > 0)
        {
            Godot.Collections.Array arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = cols.ToArray();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        }
        _tint.Mesh = mesh;
        // the front: the edge two hexes share wherever their sides differ (each pair once: east, and the row below)
        for (int t = 0; t < n; t++)
        {
            if (terr[t] < 0) continue;
            int col0 = m.Col(t), row = m.Row(t);
            int[] next = [col0 + 1 < m.W ? t + 1 : -1, row + 1 < m.H && col0 > 0 ? t + m.W - 1 : -1, row + 1 < m.H ? t + m.W : -1,
                row + 1 < m.H && col0 + 1 < m.W ? t + m.W + 1 : -1];
            Vector3 a = _terrain.HexCenter(t);
            foreach (int u in next)
            {
                if (u < 0 || terr[u] < 0 || terr[u] == terr[t]) continue;
                Vector3 b = _terrain.HexCenter(u);
                if (a.DistanceTo(b) > hm * 1.1f) continue; // not a neighbour (odd-r rows)
                Vector3 half = new Vector3(-(b - a).Z, 0, (b - a).X).Normalized() * r / 2, mid = (a + b) / 2;
                _paths.Add(([ground(mid - half, 5), ground(mid + half, 5)], FrontCol, 5f));
            }
        }
    }

    /// <summary>How many metres one pixel of the screen covers at p.</summary>
    private float PixelMetres(Camera3D cam, Vector3 p) =>
        Mathf.Tan(Mathf.DegToRad(cam.Fov) / 2) * 2 / Math.Max(1, GetViewport().GetVisibleRect().Size.Y) * p.DistanceTo(cam.GlobalPosition);

    /// <summary>A flat ribbon from a to b facing the camera, about px pixels wide wherever it is.</summary>
    private void Line(Camera3D cam, Vector3 a, Vector3 b, Color c, float px)
    {
        Vector3 eye = cam.GlobalPosition;
        float k = Mathf.Tan(Mathf.DegToRad(cam.Fov) / 2) * 2 / Math.Max(1, GetViewport().GetVisibleRect().Size.Y) * px / 2;
        Vector3 dir = b - a;
        if (dir.LengthSquared() < 1e-6f) return;
        Vector3 sa = dir.Cross(a - eye).Normalized() * (a.DistanceTo(eye) * k);
        Vector3 sb = dir.Cross(b - eye).Normalized() * (b.DistanceTo(eye) * k);
        _mesh.SurfaceSetColor(c); _mesh.SurfaceAddVertex(a - sa);
        _mesh.SurfaceSetColor(c); _mesh.SurfaceAddVertex(a + sa);
        _mesh.SurfaceSetColor(c); _mesh.SurfaceAddVertex(b + sb);
        _mesh.SurfaceSetColor(c); _mesh.SurfaceAddVertex(a - sa);
        _mesh.SurfaceSetColor(c); _mesh.SurfaceAddVertex(b + sb);
        _mesh.SurfaceSetColor(c); _mesh.SurfaceAddVertex(b - sb);
    }

    private void Ring(Camera3D cam, Vector3 at, float r, Color c, float px)
    {
        const int seg = 28;
        for (int i = 0; i < seg; i++)
        {
            float a0 = Mathf.Tau * i / seg, a1 = Mathf.Tau * (i + 1) / seg;
            Line(cam, at + new Vector3(Mathf.Cos(a0) * r, 0, Mathf.Sin(a0) * r), at + new Vector3(Mathf.Cos(a1) * r, 0, Mathf.Sin(a1) * r), c, px);
        }
    }
}
