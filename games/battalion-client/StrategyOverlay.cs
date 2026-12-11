using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Battalion;

/// <summary>
/// The strategy layer (the server's NetStrategy) drawn over the battlefield: every point worth holding (towns, factories, oil,
/// bridges, crossroads, supply roads, hills) as a ring with its name, and every pathway between two points draped over the
/// ground, coloured by what it runs on (road, open ground, forest). Lines keep the same width on screen however far away
/// they are, and show through hills. A button (top right) and F2 show and hide it; a key sits under the button.
/// </summary>
public partial class StrategyOverlay : Node3D
{
    private static readonly Color RoadCol = new(1f, 0.82f, 0.42f, 0.95f);
    private static readonly Color OpenCol = new(0.88f, 0.9f, 0.95f, 0.8f);
    private static readonly Color ForestCol = new(0.45f, 0.85f, 0.45f, 0.9f);
    private static readonly Color[] SideCol = [new(0.36f, 0.55f, 0.94f), new(0.88f, 0.38f, 0.35f)];

    private sealed class Point
    {
        public Vector3 At;
        public float Radius;
        public Color Col;
        public string Text = "";
    }

    private ImmediateMesh _mesh;
    private readonly List<Label3D> _labels = new();
    private readonly List<(Vector3[] Line, Color Col, float Px)> _paths = new();
    private readonly List<Point> _points = new();
    private int _builtVersion = -1, _builtMap = -1;
    private NetClient _net;
    private Terrain _terrain;
    private Button _button;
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
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, NoDepthTest = true,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, RenderPriority = 5,
            },
        });
        CanvasLayer layer = new CanvasLayer { Layer = 7 };
        AddChild(layer);
        _button = new Button
        {
            Text = "Strategy layer (F2)", ToggleMode = true, FocusMode = Control.FocusModeEnum.None,
            AnchorLeft = 1, AnchorRight = 1, OffsetLeft = -200, OffsetRight = -12, OffsetTop = 12, OffsetBottom = 44,
        };
        _button.AddThemeFontSizeOverride("font_size", 16);
        _button.Toggled += on => SetShown(on);
        layer.AddChild(_button);
        _key = new PanelContainer { AnchorLeft = 1, AnchorRight = 1, OffsetLeft = -430, OffsetRight = -12, OffsetTop = 52, Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _key.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0.06f, 0.07f, 0.09f, 0.82f), ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 8, ContentMarginBottom = 8, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6, CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6 });
        _keyText = new Label();
        _keyText.AddThemeFontSizeOverride("font_size", 14);
        _key.AddChild(_keyText);
        layer.AddChild(_key);
    }

    public void Toggle() => _button.ButtonPressed = !_button.ButtonPressed; // its Toggled signal does the rest

    private void SetShown(bool on)
    {
        Shown = on;
        _key.Visible = on;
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
        foreach (Point p in _points)
        {
            Ring(cam, p.At, p.Radius, p.Col, 4);
            Line(cam, p.At, p.At + Vector3.Up * 30, p.Col, 3);
        }
        _mesh.SurfaceEnd();
    }

    /// <summary>Drapes every pathway over the ground and places every point, once per strategy layer (and map).</summary>
    private void Build()
    {
        _builtVersion = _net.StrategyVersion;
        _builtMap = _net.MapVersion;
        _paths.Clear();
        _points.Clear();
        MapView m = _net.Map;
        int n = m.W * m.H;
        Vector3 Ground(Vector3 p, float up) => new(p.X, _terrain.HeightAt(p.X, p.Z) + up, p.Z);
        foreach (StrategyEdgeView e in _net.StrategyEdges)
        {
            List<Vector3> pts = new();
            for (int i = 0; i < e.Path.Length; i++)
            {
                if (e.Path[i] < 0 || e.Path[i] >= n) continue;
                Vector3 c = _terrain.HexCenter(e.Path[i]);
                if (pts.Count > 0)
                {
                    Vector3 a = pts[^1] with { Y = 0 };
                    int steps = Math.Max(1, (int)(a.DistanceTo(c) / 12));
                    for (int s = 1; s < steps; s++) pts.Add(Ground(a.Lerp(c, s / (float)steps), 3));
                }
                pts.Add(Ground(c, 3));
            }
            if (pts.Count < 2) continue;
            (Color col, float px) = e.Kind switch { "road" => (RoadCol, 5f), "forest" => (ForestCol, 3.5f), _ => (OpenCol, 3f) };
            _paths.Add((pts.ToArray(), col, px));
        }
        int half = m.Entries.Length / 2;
        foreach (StrategyNodeView p in _net.StrategyNodes)
        {
            if (p.Tile < 0 || p.Tile >= n) continue;
            float hexR = m.HexMeters * 0.55f;
            int side = Array.IndexOf(m.Entries, p.Tile) is int ei && ei >= 0 ? (ei < half ? 0 : 1) : -1;
            (Color col, string text, float r) = p.Kind switch
            {
                "town" => (new Color(1f, 0.6f, 0.25f), "TOWN", hexR * MathF.Sqrt(p.Size) * 1.1f),
                "factory" => (new Color(0.8f, 0.55f, 1f), "FACTORY", hexR * 1.6f),
                "oil" => (new Color(0.8f, 0.55f, 1f), "OIL", hexR * 1.6f),
                "bridge" => (new Color(0.35f, 0.9f, 1f), "BRIDGE", hexR * 1.4f),
                "crossroads" => (new Color(1f, 0.9f, 0.3f), "CROSSROADS", hexR * 1.2f),
                "supply" => (side >= 0 ? SideCol[side] : Colors.White, side == 0 ? "BLUE SUPPLY" : side == 1 ? "RED SUPPLY" : "SUPPLY", hexR * 1.6f),
                "hill" => (new Color(0.62f, 0.95f, 0.55f), $"HILL {p.Height:0}m", hexR * 1.4f),
                _ => (Colors.White, p.Kind.ToUpperInvariant(), hexR),
            };
            Vector3 c = _terrain.HexCenter(p.Tile);
            _points.Add(new Point { At = Ground(c, 3), Radius = Math.Max(r, 20), Col = col, Text = text });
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
            lab.GlobalPosition = _points[i].At + Vector3.Up * 36;
            lab.Text = _points[i].Text;
            lab.Modulate = _points[i].Col;
        }
        for (int i = _points.Count; i < _labels.Count; i++) _labels[i].Visible = false;
        Dictionary<string, int> kinds = _net.StrategyNodes.GroupBy(p => p.Kind).ToDictionary(g => g.Key, g => g.Count());
        int K(string k) => kinds.TryGetValue(k, out int c) ? c : 0;
        _keyText.Text = $"STRATEGY LAYER   {_net.StrategyNodes.Length} points, {_net.StrategyEdges.Length} pathways\n" +
            $"towns {K("town")}   factories {K("factory")}   oil {K("oil")}   bridges {K("bridge")}\n" +
            $"crossroads {K("crossroads")}   supply roads {K("supply")}   hills {K("hill")}\n" +
            "pathways:  yellow road   white open ground   green forest";
    }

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
