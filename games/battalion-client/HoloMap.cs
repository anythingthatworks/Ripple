using System.Collections.Generic;
using Godot;
using Battalion.Logic;

namespace Battalion;

/// <summary>
/// The hologram map (key 4): a small emitter in the soldier's hand projects the battlefield as glowing blue relief, tilted toward him like a
/// table, north away from him. On it: him, his squad (the leader in amber, the downed in red), the enemies spotted, the great gun, the
/// gunship, pings and lases, and the lines everyone drew; the program moves its cursor (a click pings there, the right button draws).
/// </summary>
public partial class HoloMap : Node3D
{
    private const float Long = 0.44f, Lift = 3.5f; // the map's longer side (m); heights exaggerated this much
    private const int Grid = 72;
    private const float PingLife = 10;

    private NetClient _net;
    private Terrain _terrain;
    private UnitsView _units;
    private MeshInstance3D _relief, _lines, _cone;
    private Node3D _table;
    private readonly List<Label3D> _labels = new();
    private int _used, _builtFor = -1, _linesFor = -1;
    private float _w = 1, _d = 1, _sw, _sd, _minH;
    private readonly Dictionary<int, (int Seq, float Age)> _pings = new();
    private Label3D _cursor;
    private ShaderMaterial _mat;
    private StandardMaterial3D _lineMat;

    private const string Shader = @"
shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never, depth_test_disabled;
uniform vec4 tint : source_color = vec4(0.22, 0.7, 1.0, 1.0);
uniform float lines = 22.0;
varying float h;
void vertex() { h = VERTEX.y; }
void fragment() {
    vec2 g = abs(fract(UV * vec2(lines, lines * 1.5)) - 0.5);
    float grid = 1.0 - smoothstep(0.0, 0.05, min(g.x, g.y));
    float scan = 0.75 + 0.25 * sin(TIME * 4.0 + FRAGCOORD.y * 0.35);
    float edge = smoothstep(0.0, 0.02, min(min(UV.x, 1.0 - UV.x), min(UV.y, 1.0 - UV.y)));
    ALBEDO = tint.rgb * (0.10 + 0.55 * grid + h * 9.0) * scan * edge;
}";

    public void Init(NetClient net, Terrain terrain, UnitsView units)
    {
        _net = net;
        _terrain = terrain;
        _units = units;
        Visible = false;
        // the emitter, low in the hand, and the faint cone of light it throws up to the map
        MeshInstance3D emitter = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.016f, BottomRadius = 0.02f, Height = 0.04f },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.15f, 0.16f, 0.18f), Metallic = 0.7f, Roughness = 0.35f },
            Position = new Vector3(0.0f, -0.42f, -0.62f),
        };
        AddChild(emitter);
        emitter.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.009f, BottomRadius = 0.009f, Height = 0.006f },
            Position = new Vector3(0, 0.022f, 0),
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.5f, 0.9f, 1f), EmissionEnabled = true, Emission = new Color(0.4f, 0.85f, 1f), EmissionEnergyMultiplier = 3 },
        });
        _table = new Node3D { Position = new Vector3(0, -0.15f, -0.72f), Rotation = new Vector3(0.8f, 0, 0) };
        AddChild(_table);
        _cone = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.2f, BottomRadius = 0.008f, Height = 0.2f, RadialSegments = 24, Rings = 1, CapTop = false, CapBottom = false },
            Position = new Vector3(0, -0.3f, -0.66f),
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                AlbedoColor = new Color(0.2f, 0.6f, 1f, 0.07f), CullMode = BaseMaterial3D.CullModeEnum.Disabled, NoDepthTest = true,
            },
        };
        AddChild(_cone);
        _mat = new ShaderMaterial { Shader = new Shader { Code = Shader } };
        _relief = new MeshInstance3D { MaterialOverride = _mat };
        _table.AddChild(_relief);
        _lineMat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, NoDepthTest = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BlendMode = BaseMaterial3D.BlendModeEnum.Add,
        };
        _lines = new MeshInstance3D { MaterialOverride = _lineMat };
        _table.AddChild(_lines);
        _cursor = NewLabel();
    }

    private Label3D NewLabel()
    {
        Label3D l = new Label3D
        {
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, PixelSize = 0.0005f, FontSize = 30, OutlineSize = 8,
            OutlineModulate = new Color(0, 0.05f, 0.1f, 0.7f), Shaded = false, DoubleSided = true, RenderPriority = 10, OutlineRenderPriority = 9,
        };
        _table.AddChild(l);
        return l;
    }

    /// <summary>A label for this frame, from the pool.</summary>
    private void Mark(Vector3 world, string text, Color c, float lift = 0.012f)
    {
        if (_used == _labels.Count) _labels.Add(NewLabel());
        Label3D l = _labels[_used++];
        l.Visible = true;
        l.Text = text;
        l.Modulate = c;
        l.Position = Local(world.X, world.Z) + new Vector3(0, lift, 0);
    }

    /// <summary>Where a point of the battlefield is on the map (the table's frame).</summary>
    private Vector3 Local(float x, float z)
    {
        float h = (_terrain.HeightAt(x, z) - _minH) / Mathf.Max(_w, _d) * Long * Lift;
        return new Vector3((x / _w - 0.5f) * _sw, h, (z / _d - 0.5f) * _sd);
    }

    private void Build()
    {
        _w = Mathf.Max(1, _terrain.Width);
        _d = Mathf.Max(1, _terrain.Depth);
        float s = Long / Mathf.Max(_w, _d);
        _sw = _w * s;
        _sd = _d * s;
        int nx = _w >= _d ? Grid : Mathf.Max(8, (int)(Grid * _w / _d));
        int nz = _d >= _w ? Grid : Mathf.Max(8, (int)(Grid * _d / _w));
        _minH = float.MaxValue;
        float[,] h = new float[nx + 1, nz + 1];
        for (int i = 0; i <= nx; i++)
            for (int j = 0; j <= nz; j++)
            {
                h[i, j] = _terrain.HeightAt(_w * i / nx, _d * j / nz);
                _minH = Mathf.Min(_minH, h[i, j]);
            }
        SurfaceTool st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 V(int i, int j) => new((float)i / nx * _sw - _sw / 2, (h[i, j] - _minH) * s * Lift, (float)j / nz * _sd - _sd / 2);
        void P(int i, int j) { st.SetUV(new Vector2((float)i / nx, (float)j / nz)); st.AddVertex(V(i, j)); }
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                P(i, j); P(i + 1, j); P(i + 1, j + 1);
                P(i, j); P(i + 1, j + 1); P(i, j + 1);
            }
        _relief.Mesh = st.Commit();
    }

    /// <summary>Every frame: shown while the program says the map is out, with this frame's marks.</summary>
    public void Show(HoloCmd cmd, float dt)
    {
        Visible = cmd.Out;
        int seed = _net.Map?.Seed ?? -1;
        if (seed != _builtFor && _terrain.Width > 1) { _builtFor = seed; Build(); _linesFor = -1; }
        foreach ((int id, (int seq, float age)) in new List<KeyValuePair<int, (int, float)>>(_pings)) _pings[id] = (seq, age + dt);
        foreach (PlayerView p in _net.Players.Values)
        {
            if (p.PingSeq <= 0) continue;
            if (!_pings.TryGetValue(p.Id, out (int Seq, float Age) was)) _pings[p.Id] = (p.PingSeq, PingLife); // from before we joined: hidden
            else if (was.Seq != p.PingSeq) _pings[p.Id] = (p.PingSeq, 0);
        }
        if (!cmd.Out || _builtFor < 0) return;
        if (_linesFor != _net.MarksVersion) { _linesFor = _net.MarksVersion; Lines(); }
        _used = 0;
        float t = Time.GetTicksMsec() / 1000f;
        Color cyan = new(0.5f, 0.9f, 1f), amber = new(1f, 0.75f, 0.25f), red = new(1f, 0.3f, 0.25f), yellow = new(1f, 0.92f, 0.35f);
        if (_net.Gun is { } g) Mark(new Vector3(g.X, 0, g.Z), "✦ GUN", new Color(1f, 0.55f, 0.2f), 0.02f);
        if (_units.Craft != null && _units.Craft.Visible) Mark(_units.Craft.GlobalPosition, "GUNSHIP", new Color(0.85f, 0.95f, 1f), 0.03f);
        foreach (int id in _net.Spots)
            if (_net.Bodies.TryGetValue(id, out BodyView b) && b.Alive && b.Side == 1 && _units.Locate(id) is Vector3 at)
                Mark(at, b.Kind == "Inf" ? "■" : "▲", red, 0.006f);
        foreach (PlayerView p in _net.Players.Values)
        {
            if (p.Down) continue;
            Vector3 at = p.Seat >= 3 && _units.Craft != null ? _units.Craft.GlobalPosition : (_units.Locate(p.Id) ?? new Vector3(p.X, p.Y, p.Z));
            bool mine = p.Client == _net.MyId;
            if (p.Bleed >= 0) Mark(at, $"+ {p.Name} {p.Bleed:0}s", new Color(red.R, red.G, red.B, 0.6f + 0.4f * Mathf.Sin(t * 6)));
            else if (mine) Mark(at, "● YOU", Colors.White);
            else if (p.Leader) Mark(at, $"◆ {p.Name}", amber);
            else Mark(at, $"● {p.Name}", cyan);
            if (_pings.TryGetValue(p.Id, out (int Seq, float Age) ping) && ping.Age < PingLife)
            {
                Vector3 pp = p.PingPoint;
                Mark(pp, $"◆ {(mine ? "you" : p.Name)}", new Color(yellow.R, yellow.G, yellow.B, Mathf.Clamp((PingLife - ping.Age) / 2, 0, 1)), 0.02f);
            }
            if (p.LaserSeq > 0 && Time.GetTicksMsec() - p.LaserAt < 700) Mark(p.LaserTo, "◎", red, 0.01f);
        }
        // the cursor: where a click pings, and how far that is from him
        Vector3 me = _units.LocalPlayer ?? Vector3.Zero;
        float cx = cmd.Cursor.X * _w, cz = cmd.Cursor.Y * _d;
        _cursor.Visible = true;
        _cursor.Text = $"+\n{new Vector2(cx - me.X, cz - me.Z).Length():0} m";
        _cursor.Modulate = cmd.Drawing ? yellow : Colors.White;
        _cursor.Position = Local(cx, cz) + new Vector3(0, 0.01f, 0);
        for (int i = _used; i < _labels.Count; i++) _labels[i].Visible = false;
    }

    /// <summary>The lines everyone drew, as glowing strips just over the relief.</summary>
    private void Lines()
    {
        ImmediateMesh m = new ImmediateMesh();
        bool any = false;
        foreach ((int client, int _, List<Vector3> pts) in _net.Strokes)
        {
            if (pts.Count < 2) continue;
            Color c = client == _net.MyId ? new Color(1f, 0.95f, 0.5f) : new Color(1f, 0.85f, 0.3f);
            m.SurfaceBegin(Mesh.PrimitiveType.LineStrip);
            foreach (Vector3 p in pts) { m.SurfaceSetColor(c); m.SurfaceAddVertex(Local(p.X, p.Z) + new Vector3(0, 0.004f, 0)); }
            m.SurfaceEnd();
            any = true;
        }
        _lines.Mesh = any ? m : null;
    }
}
