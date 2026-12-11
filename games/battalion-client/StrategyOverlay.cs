using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Battalion;

/// <summary>
/// The strategy layer (the server's NetStrategy) drawn over the battlefield: every point worth holding (towns, factories, oil,
/// bridges, crossroads, supply roads, hills) as a ring with its name, its positions to shoot at them from (2nd order) and to attack those from (3rd order), the attacks flowing inward, the starting front (white: where blue's supply and red's are equally easy to reach), and each point's cheapest truck route back to its side's supply (arrows toward supply). Lines keep the same width on screen however far away
/// they are, and show through hills. A button (top right) and F2 show and hide it; a key sits under the button.
/// </summary>
public partial class StrategyOverlay : Node3D
{
    private static readonly Color[] AttackCol = [new(0.35f, 0.85f, 1f), new(1f, 0.55f, 0.1f)]; // cyan and orange: apart from the supply routes
    private static readonly Color FrontCol = new(1f, 1f, 1f, 0.95f);
    private static readonly Color FireCol = new(1f, 0.95f, 0.55f), StagingCol = new(0.8f, 0.82f, 0.88f);
    private static readonly Color[] SideCol = [new(0.15f, 0.4f, 1f), new(1f, 0.18f, 0.12f)];

    private sealed class Point
    {
        public Vector3 At;
        public float Radius;
        public Color Col;
        public string Text = "";
        public int Lean = -1;
        public int Tier;
    }

    private ImmediateMesh _mesh;
    private readonly List<Label3D> _labels = new();
    private readonly List<(Vector3[] Line, Color Col, float Px)> _paths = new();
    private readonly List<(Vector3 Tip, Vector3 Dir, Color Col)> _arrows = new();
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
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, NoDepthTest = true,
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
        _key = new PanelContainer { AnchorLeft = 1, AnchorRight = 1, OffsetLeft = -560, OffsetRight = -12, OffsetTop = 52, Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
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
            if (p.Lean >= 0) Ring(cam, p.At, p.Radius * 0.6f, SideCol[p.Lean], p.Tier >= 2 ? 3 : 5); // the side it starts on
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
        // the attacks, flowing inward: from each staging position to its fire position (dotted), from each fire position to
        // its point (dashed); each the approach that keeps most out of sight of where it goes, in the colour of the side it
        // starts on, with an arrowhead short of it
        foreach (StrategyAttackView at in _net.StrategyAttacks)
        {
            if (at.Side < 0 || at.Side > 1) continue;
            bool assault = at.Kind == "assault";
            Color col = assault ? AttackCol[at.Side] : AttackCol[at.Side] with { A = 0.75f };
            (float from, float to, float px) = assault ? (0.1f, 0.6f, 3.5f) : (0.3f, 0.5f, 2.5f); // assaults dashed, approaches dotted
            for (int i = 1; i < at.Path.Length; i++)
            {
                int a = at.Path[i - 1], b = at.Path[i];
                if (a < 0 || a >= n || b < 0 || b >= n) continue;
                Vector3 ca = _terrain.HexCenter(a), cb = _terrain.HexCenter(b);
                _paths.Add(([Ground(ca.Lerp(cb, from), 5), Ground(ca.Lerp(cb, (from + to) / 2), 5), Ground(ca.Lerp(cb, to), 5)], col, px)); // a dash a hex
                if (i == Math.Max(1, at.Path.Length - 3)) _arrows.Add((Ground(ca.Lerp(cb, 0.5f), 5), (cb - ca).Normalized(), col));
            }
        }
        // each 1st-order point's cheapest truck route back to supply, for the side whose supply is easier to reach (the side it starts
        // on), in that side's colour, with arrowheads toward supply every 10 hexes; routes that share road are drawn once
        HashSet<(int, int)> drawn = new();
        HashSet<int> arrowAt = new();
        foreach (StrategyNodeView p in _net.StrategyNodes)
        {
            if (p.Tier != 1 || p.Lean < 0 || p.Lean >= p.SupplyPath.Length) continue;
            int[] path = p.SupplyPath[p.Lean];
            Color col = SideCol[p.Lean];
            for (int i = 1; i < path.Length; i++)
            {
                int a = path[i - 1], b = path[i];
                if (a < 0 || a >= n || b < 0 || b >= n || !drawn.Add((a, b))) continue;
                Vector3 ca = _terrain.HexCenter(a), cb = _terrain.HexCenter(b);
                Vector3[] seg = new Vector3[5];
                for (int s = 0; s < seg.Length; s++) seg[s] = Ground(ca.Lerp(cb, s / 4f), 4);
                _paths.Add((seg, col, 4.5f));
                if (i % 10 == 5 && arrowAt.Add(a)) _arrows.Add((Ground(ca.Lerp(cb, 0.5f), 4), (cb - ca).Normalized(), col));
            }
        }
        // the starting front: the hex edges between ground nearer blue's supply and ground nearer red's
        float edgeHalf = m.HexMeters / (2 * MathF.Sqrt(3));
        int[] front = _net.StrategyFront;
        for (int i = 0; i + 1 < front.Length; i += 2)
        {
            if (front[i] < 0 || front[i] >= n || front[i + 1] < 0 || front[i + 1] >= n) continue;
            Vector3 ca = _terrain.HexCenter(front[i]), cb = _terrain.HexCenter(front[i + 1]);
            Vector3 mid = (ca + cb) / 2, along = (cb - ca).Normalized(), across = new Vector3(-along.Z, 0, along.X);
            _paths.Add(([Ground(mid - across * edgeHalf, 5), Ground(mid, 5), Ground(mid + across * edgeHalf, 5)], FrontCol, 6f));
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
                _ => (Colors.White, p.Kind.ToUpperInvariant(), hexR),
            };
            Vector3 c = _terrain.HexCenter(p.Tile);
            _points.Add(new Point { At = Ground(c, 3), Radius = Math.Max(r, p.Tier >= 2 ? 12 : 20), Col = col, Text = text, Lean = p.Lean, Tier = p.Tier });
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
        }
        for (int i = _points.Count; i < _labels.Count; i++) _labels[i].Visible = false;
        Dictionary<string, int> kinds = _net.StrategyNodes.GroupBy(p => p.Kind).ToDictionary(g => g.Key, g => g.Count());
        int K(string k) => kinds.TryGetValue(k, out int c) ? c : 0;
        _keyText.Text = $"STRATEGY LAYER   {_net.StrategyNodes.Count(p => p.Tier == 1)} points, {K("fire")} fire positions{(K("staging") > 0 ? $", {K("staging")} staging positions" : "")}\n" +
            $"1st: towns {K("town")}   factories {K("factory")}   oil {K("oil")}   bridges {K("bridge")}   crossroads {K("crossroads")}\n" +
            "2nd (yellow, height above the point): positions to shoot at a point from\n" +
            (K("staging") > 0 ? "3rd (grey): positions to attack a 2nd-order position from\n" : "") +
            "cyan / orange: attacks flowing inward, out of sight where they can be;\n" +
            (K("staging") > 0 ? "    dotted 3rd to 2nd, dashed 2nd to 1st\n" : "    dashed 2nd to 1st\n") +
            "white: the starting front (which side's supply is easier to reach)\n" +
            "blue / red: each point's cheapest truck route back to its side's supply\n" +
            "    (arrows toward supply); inner ring: the side a point starts on";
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
