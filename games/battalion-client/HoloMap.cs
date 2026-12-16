using System.Collections.Generic;
using Godot;
using Battalion.Logic;

namespace Battalion;

/// <summary>
/// The hologram map (key 4): a small emitter in the soldier's hand projects the battlefield as glowing blue relief, tilted toward him like a
/// table, north away from him. The relief shows the lie of the land: contour lines every 10 m (brighter every 50 m), water in deep blue and a
/// 250 m grid; standing on it, the trees as little green cones, the buildings as boxes, the great gun, and the roads as amber ribbons. The wheel zooms (up to eight times, about the cursor) and pushing the cursor off the edge
/// pans; the right button held orbits it (across turns it, up and down tilts it). On it: him, his squad (the leader in amber, the downed in red), the IFV and the gunship, the enemies spotted, the great gun, pings
/// and lases, and the lines everyone drew; the program moves its cursor (a click pings there, the left button held draws).
/// </summary>
public partial class HoloMap : Node3D
{
    private const float Long = 0.62f, Lift = 3.5f; // the map's longer side (m); heights exaggerated this much (less when zoomed in)
    private const int Grid = 110;
    private const float PingLife = 10;

    private NetClient _net;
    private Terrain _terrain;
    private UnitsView _units;
    private MeshInstance3D _relief, _lines, _cone, _roads;
    private MeshInstance3D _treeMesh, _bldMesh;
    private Node3D _gunModel;
    private Node3D _table, _spin;
    private readonly List<Label3D> _labels = new();
    private int _used, _builtFor = -1, _linesFor = -1;
    private float _w = 1, _d = 1, _sw, _sd, _minH, _scale, _lift;
    // the part of the battlefield shown (m): its corner and size, and what it was built for
    private float _x0, _z0, _winW = 1, _winD = 1;
    private Vector2 _builtCenter = new(-1, -1);
    private float _builtZoom = -1;
    private readonly Dictionary<int, (int Seq, float Age)> _pings = new();
    private Label3D _cursor, _cursorInfo;
    private MeshInstance3D _tail;
    private float _k = 1;
    private ShaderMaterial _mat;
    private StandardMaterial3D _lineMat;

    // CUSTOM0: (height m, forest, water, road); UV: across the shown part (for its glowing edge); UV2: the battlefield (m), for the grid.
    private const string Shader = @"
shader_type spatial;
render_mode unshaded, blend_mix, cull_disabled, depth_prepass_alpha;
uniform vec4 tint : source_color = vec4(0.22, 0.7, 1.0, 1.0);
varying vec4 info;
varying vec2 world;
varying float lift;
void vertex() { info = CUSTOM0; world = UV2; lift = VERTEX.y; }
float iso(float v, float every) {
    float x = v / every;
    float d = abs(fract(x + 0.5) - 0.5) / max(fwidth(x), 1e-4);
    return 1.0 - clamp(d, 0.0, 1.0);
}
void fragment() {
    float c10 = iso(info.x, 10.0), c50 = iso(info.x, 50.0);
    float g = max(iso(world.x, 250.0), iso(world.y, 250.0));
    float scan = 0.78 + 0.22 * sin(TIME * 4.0 + FRAGCOORD.y * 0.35);
    float edge = smoothstep(0.0, 0.015, min(min(UV.x, 1.0 - UV.x), min(UV.y, 1.0 - UV.y)));
    // a dark glass base (so it reads in daylight) that brightens with height, the ground in colour, and the glowing lines
    vec3 col = vec3(0.01, 0.05, 0.1) + tint.rgb * (0.04 + lift * 3.0);
    col = mix(col, vec3(0.05, 0.3, 0.12), info.y * 0.25);
    col = mix(col, vec3(0.05, 0.2, 0.75), info.z * 0.8);
    float ln = 0.45 * c10 + 0.9 * c50 + 0.3 * g;
    col += tint.rgb * ln;
    ALBEDO = col * scan;
    ALPHA = clamp(0.72 + ln * 0.3, 0.0, 1.0) * edge;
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
        _table = new Node3D { Position = new Vector3(0, -0.14f, -0.62f), Rotation = new Vector3(0.75f, 0, 0) };
        AddChild(_table);
        _spin = new Node3D(); // turned about the table's upright when orbited
        _table.AddChild(_spin);
        _cone = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.3f, BottomRadius = 0.008f, Height = 0.24f, RadialSegments = 24, Rings = 1, CapTop = false, CapBottom = false },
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
        _spin.AddChild(_relief);
        _lineMat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, NoDepthTest = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled, RenderPriority = 5,
        };
        _lines = new MeshInstance3D { MaterialOverride = _lineMat };
        _spin.AddChild(_lines);
        _tail = new MeshInstance3D { MaterialOverride = _lineMat };
        _spin.AddChild(_tail);
        StandardMaterial3D Glow(Color c) => new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = c, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
        _treeMesh = new MeshInstance3D { MaterialOverride = Glow(new Color(0.2f, 0.8f, 0.4f)), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _spin.AddChild(_treeMesh);
        _bldMesh = new MeshInstance3D { MaterialOverride = Glow(new Color(0.7f, 0.92f, 1f)), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _spin.AddChild(_bldMesh);
        _roads = new MeshInstance3D { MaterialOverride = Glow(new Color(1f, 0.7f, 0.25f)), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _spin.AddChild(_roads);
        // the great gun: its turntable and the long barrel, raised
        _gunModel = new Node3D { Visible = false };
        StandardMaterial3D orange = Glow(new Color(1f, 0.55f, 0.2f));
        _gunModel.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.6f, Height = 0.3f, Material = orange } });
        _gunModel.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.5f, 0.6f, 0.8f), Material = orange }, Position = new Vector3(0, 0.4f, 0.1f) });
        _gunModel.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.14f, 0.14f, 2.6f), Material = orange }, Position = new Vector3(0, 1.1f, -1.0f), Rotation = new Vector3(0.6f, 0, 0) });
        _spin.AddChild(_gunModel);
        _cursor = NewLabel();
        _cursorInfo = NewLabel();
        _cursorInfo.VerticalAlignment = VerticalAlignment.Top;
    }

    private Label3D NewLabel()
    {
        Label3D l = new Label3D
        {
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, PixelSize = 0.0006f, FontSize = 30, OutlineSize = 8,
            OutlineModulate = new Color(0, 0.05f, 0.1f, 0.7f), Shaded = false, DoubleSided = true, RenderPriority = 10, OutlineRenderPriority = 9,
        };
        _spin.AddChild(l);
        return l;
    }

    /// <summary>Whether a point of the battlefield is on the part shown.</summary>
    private bool Shown(float x, float z) => x >= _x0 && x <= _x0 + _winW && z >= _z0 && z <= _z0 + _winD;

    /// <summary>A label for this frame, from the pool (none for a point off the part shown).</summary>
    private void Mark(Vector3 world, string text, Color c, float lift = 0.012f)
    {
        if (!Shown(world.X, world.Z)) return;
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
        float h = (_terrain.HeightAt(x, z) - _minH) * _scale * _lift;
        return new Vector3(((x - _x0) / _winW - 0.5f) * _sw, h, ((z - _z0) / _winD - 0.5f) * _sd);
    }

    /// <summary>The relief of the part shown: around center (0..1 of the battlefield), zoom times closer than the whole.</summary>
    private void Build(Vector2 center, float zoom)
    {
        _w = Mathf.Max(1, _terrain.Width);
        _d = Mathf.Max(1, _terrain.Depth);
        if (_builtZoom < 0)
        {
            // the lowest ground of the whole battlefield, so heights keep their place as the map pans
            _minH = float.MaxValue;
            for (int i = 0; i <= 64; i++)
                for (int j = 0; j <= 64; j++) _minH = Mathf.Min(_minH, _terrain.HeightAt(_w * i / 64, _d * j / 64));
        }
        _builtCenter = center;
        _builtZoom = zoom;
        _winW = _w / zoom;
        _winD = _d / zoom;
        _x0 = Mathf.Clamp(center.X * _w - _winW / 2, 0, _w - _winW);
        _z0 = Mathf.Clamp(center.Y * _d - _winD / 2, 0, _d - _winD);
        _scale = Long / Mathf.Max(_winW, _winD);
        _lift = Lift / Mathf.Pow(zoom, 0.55f);
        _sw = _winW * _scale;
        _sd = _winD * _scale;
        int nx = _winW >= _winD ? Grid : Mathf.Max(8, (int)(Grid * _winW / _winD));
        int nz = _winD >= _winW ? Grid : Mathf.Max(8, (int)(Grid * _winD / _winW));
        MapView map = _terrain.Map;
        SurfaceTool st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetCustomFormat(0, SurfaceTool.CustomFormat.RgbaFloat);
        for (int j = 0; j <= nz; j++)
            for (int i = 0; i <= nx; i++)
            {
                float x = _x0 + _winW * i / nx, z = _z0 + _winD * j / nz;
                float h = _terrain.HeightAt(x, z);
                int t = map != null ? _terrain.HexAt(x, z) : -1;
                bool inMap = t >= 0 && t < map.Forest.Length;
                float forest = inMap && map.Forest[t] ? 1 : 0;
                float water = inMap && ((map.River[t] && !map.Bridge[t]) || map.Lake[t]) ? 1 : 0;
                float road = map != null ? _terrain.RoadFlat(x, z) : 0;
                st.SetUV(new Vector2((float)i / nx, (float)j / nz));
                st.SetUV2(new Vector2(x, z));
                st.SetCustom(0, new Color(h, forest, water, road));
                st.AddVertex(new Vector3((float)i / nx * _sw - _sw / 2, (h - _minH) * _scale * _lift, (float)j / nz * _sd - _sd / 2));
            }
        for (int j = 0; j < nz; j++)
            for (int i = 0; i < nx; i++)
            {
                int a = j * (nx + 1) + i, b = a + 1, c = a + nx + 1, d = c + 1;
                st.AddIndex(a); st.AddIndex(b); st.AddIndex(d);
                st.AddIndex(a); st.AddIndex(d); st.AddIndex(c);
            }
        _relief.Mesh = st.Commit();
        _linesFor = -1;
        Features(zoom);
    }

    /// <summary>What stands on the part shown: trees (a sample, when there are very many), buildings (a little bigger than they are, to be seen),
    /// the roads as ribbons laid over the relief, and the great gun.</summary>
    private void Features(float zoom)
    {
        float k = 1 / Mathf.Pow(zoom, 0.35f); // marks grow less than the land when zoomed in
        _k = k;
        List<Vector2> trees = new();
        foreach (Vector2 p in _terrain.Trees()) if (Shown(p.X, p.Y)) trees.Add(p);
        int stride = Mathf.Max(1, trees.Count / 2500);
        // each a little three-sided spike, all in one mesh
        SurfaceTool ts = new SurfaceTool();
        ts.Begin(Mesh.PrimitiveType.Triangles);
        float th = 0.01f * k, tr = 0.0025f * k;
        for (int i = 0; i * stride < trees.Count; i++)
        {
            Vector2 p = trees[i * stride];
            Vector3 b = Local(p.X, p.Y), top = b + new Vector3(0, th, 0);
            Vector3 c0 = b + new Vector3(0, 0, -tr), c1 = b + new Vector3(tr * 0.87f, 0, tr * 0.5f), c2 = b + new Vector3(-tr * 0.87f, 0, tr * 0.5f);
            ts.AddVertex(c0); ts.AddVertex(c1); ts.AddVertex(top);
            ts.AddVertex(c1); ts.AddVertex(c2); ts.AddVertex(top);
            ts.AddVertex(c2); ts.AddVertex(c0); ts.AddVertex(top);
        }
        _treeMesh.Mesh = trees.Count > 0 ? ts.Commit() : null;
        List<(float X, float Z, float HX, float HZ, float H)> blds = new();
        foreach ((float X, float Z, float HX, float HZ, float H) b in _terrain.Buildings()) if (Shown(b.X, b.Z)) blds.Add(b);
        SurfaceTool bs = new SurfaceTool();
        bs.Begin(Mesh.PrimitiveType.Triangles);
        foreach ((float x, float z, float hx, float hz, float hh) in blds)
        {
            Vector3 size = new Vector3(Mathf.Max(hx * 2 * _scale * 1.5f, 0.003f * k), Mathf.Max(hh * _scale * _lift * 0.5f, 0.004f * k), Mathf.Max(hz * 2 * _scale * 1.5f, 0.003f * k));
            Vector3 o = Local(x, z), a = new Vector3(size.X / 2, 0, 0), c = new Vector3(0, 0, size.Z / 2), up = new Vector3(0, size.Y, 0);
            Vector3[] q = [o - a - c, o + a - c, o + a + c, o - a + c]; // the footprint's corners, round
            for (int s = 0; s < 4; s++)
            {
                Vector3 p0 = q[s], p1 = q[(s + 1) % 4];
                bs.AddVertex(p0); bs.AddVertex(p1); bs.AddVertex(p1 + up);
                bs.AddVertex(p0); bs.AddVertex(p1 + up); bs.AddVertex(p0 + up);
            }
            bs.AddVertex(q[0] + up); bs.AddVertex(q[1] + up); bs.AddVertex(q[2] + up);
            bs.AddVertex(q[0] + up); bs.AddVertex(q[2] + up); bs.AddVertex(q[3] + up);
        }
        _bldMesh.Mesh = blds.Count > 0 ? bs.Commit() : null;
        // the roads: ribbons along each stretch, cut where they leave the part shown
        SurfaceTool st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        float w = 0.0022f * k;
        bool any = false;
        foreach ((Vector2 a, Vector2 b) in _terrain.RoadSegments())
        {
            int n = Mathf.Max(1, Mathf.CeilToInt(a.DistanceTo(b) / 10));
            for (int i = 0; i < n; i++)
            {
                Vector2 p0 = a.Lerp(b, (float)i / n), p1 = a.Lerp(b, (float)(i + 1) / n);
                if (!Shown(p0.X, p0.Y) || !Shown(p1.X, p1.Y)) continue;
                Vector3 q0 = Local(p0.X, p0.Y) + new Vector3(0, 0.003f, 0), q1 = Local(p1.X, p1.Y) + new Vector3(0, 0.003f, 0);
                Vector3 along = new Vector3(q1.X - q0.X, 0, q1.Z - q0.Z).Normalized();
                Vector3 side = new Vector3(-along.Z, 0, along.X) * (w / 2);
                q0 -= along * (w / 2);
                q1 += along * (w / 2);
                st.AddVertex(q0 - side); st.AddVertex(q1 - side); st.AddVertex(q1 + side);
                st.AddVertex(q0 - side); st.AddVertex(q1 + side); st.AddVertex(q0 + side);
                any = true;
            }
        }
        _roads.Mesh = any ? st.Commit() : null;
        if (_net.Gun is { } g && Shown(g.X, g.Z))
        {
            _gunModel.Visible = true;
            _gunModel.Position = Local(g.X, g.Z);
            _gunModel.Rotation = new Vector3(0, -g.Yaw, 0);
            _gunModel.Scale = Vector3.One * Mathf.Max(30 * _scale * 1.8f, 0.006f * k);
        }
        else _gunModel.Visible = false;
    }

    /// <summary>Every frame: shown while the program says the map is out, with this frame's marks.</summary>
    public void Show(HoloCmd cmd, float dt)
    {
        Visible = cmd.Out;
        int seed = _net.Map?.Seed ?? -1;
        float zoom = Mathf.Max(1, cmd.Zoom);
        Vector2 center = cmd.Center.X == 0 && cmd.Center.Y == 0 ? new Vector2(0.5f, 0.5f) : new Vector2(cmd.Center.X, cmd.Center.Y);
        if (seed != _builtFor && _terrain.Width > 1) { _builtFor = seed; _builtZoom = -1; Build(center, zoom); }
        foreach ((int id, (int seq, float age)) in new List<KeyValuePair<int, (int, float)>>(_pings)) _pings[id] = (seq, age + dt);
        foreach (PlayerView p in _net.Players.Values)
        {
            if (p.PingSeq <= 0) continue;
            if (!_pings.TryGetValue(p.Id, out (int Seq, float Age) was)) _pings[p.Id] = (p.PingSeq, PingLife); // from before we joined: hidden
            else if (was.Seq != p.PingSeq) _pings[p.Id] = (p.PingSeq, 0);
        }
        if (!cmd.Out || _builtFor < 0) return;
        _table.Rotation = new Vector3(cmd.Tilt, 0, 0);
        _spin.Rotation = new Vector3(0, cmd.Yaw, 0);
        if (zoom != _builtZoom || center.DistanceTo(_builtCenter) > 0.002f / zoom) Build(center, zoom);
        if (_linesFor != _net.MarksVersion) { _linesFor = _net.MarksVersion; Lines(); }
        _used = 0;
        float t = Time.GetTicksMsec() / 1000f;
        Color cyan = new(0.5f, 0.9f, 1f), amber = new(1f, 0.75f, 0.25f), red = new(1f, 0.3f, 0.25f), yellow = new(1f, 0.92f, 0.35f);
        if (_net.Gun is { } g) Mark(new Vector3(g.X, 0, g.Z), "✦ GUN", new Color(1f, 0.55f, 0.2f), 0.02f);
        if (_units.Craft != null && _units.Craft.Visible) Mark(_units.Craft.GlobalPosition, "▼ GUNSHIP", new Color(0.85f, 0.95f, 1f), 0.03f);
        foreach (VehicleView v in _net.Vehicles.Values)
            if (!v.Down) Mark(new Vector3(v.X, 0, v.Z), "▣ IFV", cyan, 0.015f);
        // friendly squads (Blue's own units, when it has any) and the enemies spotted
        foreach (BodyView b in _net.Bodies.Values)
            if (b.Alive && b.Side == 0 && b.Ride < 0 && _units.Locate(b.Id) is Vector3 fp) Mark(fp, b.Kind == "Inf" ? "□" : "△", cyan, 0.006f);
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
        // the cursor: where a click pings, how far that is from him, and the zoom
        Vector3 me = _units.LocalPlayer ?? Vector3.Zero;
        float cx = cmd.Cursor.X * _w, cz = cmd.Cursor.Y * _d;
        _cursor.Visible = Shown(cx, cz);
        // the + alone, centred on the point (the distance under it), so what is drawn starts exactly there
        _cursor.Text = "+";
        _cursor.Modulate = cmd.Drawing ? yellow : Colors.White;
        _cursor.Position = Local(cx, cz) + new Vector3(0, 0.004f, 0);
        _cursorInfo.Visible = _cursor.Visible;
        _cursorInfo.Text = $"\n{new Vector2(cx - me.X, cz - me.Z).Length():0} m" + (zoom > 1.05f ? $"   x{zoom:0.#}" : "");
        _cursorInfo.Modulate = _cursor.Modulate;
        _cursorInfo.Position = _cursor.Position;
        // while he draws: his line from its last point the server has to the cursor, at once
        Vector3 tailFrom = Vector3.Zero;
        bool tail = false;
        if (cmd.Drawing)
            foreach ((int client, int _, List<Vector3> pts) in _net.Strokes)
                if (client == _net.MyId && pts.Count > 0) { tailFrom = pts[^1]; tail = true; }
        if (tail && Shown(tailFrom.X, tailFrom.Z) && _cursor.Visible) { SurfaceTool ts = new SurfaceTool(); ts.Begin(Mesh.PrimitiveType.Triangles); Ribbon(ts, [tailFrom, new Vector3(cx, 0, cz)], new Color(1f, 0.95f, 0.5f)); _tail.Mesh = ts.Commit(); }
        else _tail.Mesh = null;
        for (int i = _used; i < _labels.Count; i++) _labels[i].Visible = false;
    }

    /// <summary>The lines everyone drew, as glowing strips just over the relief (cut where they leave the part shown).</summary>
    private void Lines()
    {
        SurfaceTool m = new SurfaceTool();
        m.Begin(Mesh.PrimitiveType.Triangles);
        bool any = false;
        foreach ((int client, int _, List<Vector3> pts) in _net.Strokes)
        {
            if (pts.Count < 2) continue;
            Color c = client == _net.MyId ? new Color(1f, 0.95f, 0.5f) : new Color(1f, 0.85f, 0.3f);
            List<Vector3> run = new();
            void Flush()
            {
                if (run.Count >= 2) { Ribbon(m, run, c); any = true; }
                run.Clear();
            }
            foreach (Vector3 p in pts)
            {
                if (Shown(p.X, p.Z)) run.Add(p);
                else Flush();
            }
            Flush();
        }
        _lines.Mesh = any ? m.Commit() : null;
    }

    /// <summary>A drawn line (world points) as a flat strip over the relief: a dark edge under a bright core, to be seen on any colour.</summary>
    private void Ribbon(SurfaceTool st, List<Vector3> world, Color c)
    {
        List<Vector3> q = new();
        foreach (Vector3 p in world) q.Add(Local(p.X, p.Z) + new Vector3(0, 0.005f, 0));
        foreach ((float w, Color col) in new[] { (0.009f * _k, new Color(0.05f, 0.03f, 0f, 0.8f)), (0.005f * _k, c) })
            for (int i = 0; i + 1 < q.Count; i++)
            {
                Vector3 a = q[i], b = q[i + 1];
                Vector3 along = new Vector3(b.X - a.X, 0, b.Z - a.Z);
                if (along.LengthSquared() < 1e-10f) continue;
                along = along.Normalized();
                Vector3 side = new Vector3(-along.Z, 0, along.X) * (w / 2), up = new Vector3(0, w > 0.007f * _k ? 0 : 0.0005f, 0);
                a -= along * (w / 2); b += along * (w / 2); // overlapping ends join the bends
                st.SetColor(col); st.AddVertex(a - side + up); st.SetColor(col); st.AddVertex(b - side + up); st.SetColor(col); st.AddVertex(b + side + up);
                st.SetColor(col); st.AddVertex(a - side + up); st.SetColor(col); st.AddVertex(b + side + up); st.SetColor(col); st.AddVertex(a + side + up);
            }
    }
}
