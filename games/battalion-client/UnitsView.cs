using System;
using System.Collections.Generic;
using Godot;

namespace Battalion;

/// <summary>
/// Draws every body the server sends (soldiers, tanks, SPGs, trucks), the other players, and the shots, all programmer art.
/// Bodies move between server ticks by interpolation. Also answers "what does this ray hit" for the local player's weapons.
/// </summary>
public partial class UnitsView : Node3D
{
    private sealed class Track
    {
        public Vector3 From, To, Now;
        public float YawFrom, YawTo, Yaw;
        public bool Alive;
        public string Kind;
        public int Side, Platoon;
    }

    private static readonly string[] Kinds = ["Inf", "Tank", "Art", "Log"];
    private readonly Dictionary<int, Track> _tracks = new();
    private readonly Dictionary<string, MultiMesh> _alive = new();
    private readonly Dictionary<string, MultiMesh> _dead = new();
    private readonly Dictionary<int, (Node3D Node, Label3D Label)> _players = new();
    private Terrain _terrain;
    private NetClient _net;
    private int _seenTables = -1;
    private float _clock;

    // shots
    private ImmediateMesh _lines;
    private MultiMesh _tracerMesh;
    private static readonly (string Cls, Color Col)[] BoltColors =
    [
        ("blue", new Color(0.55f, 0.8f, 1f)), ("red", new Color(1f, 0.45f, 0.3f)), ("art", new Color(1f, 0.7f, 0.25f)), ("local", new Color(1f, 0.95f, 0.6f)),
    ];
    private readonly Dictionary<string, MultiMesh> _boltMesh = new();
    /// <summary>The rounds to draw this frame: where, which way, which colour, how thick and long (metres, before distance scaling).</summary>
    private readonly List<(Vector3 P, Vector3 Dir, string Cls, float W, float L)> _bolts = new();

    /// <summary>How fast the server's battle runs against the wall clock: its time scale, or 0 while it stands still.</summary>
    public float TimeScale => _net == null ? 1 : _net.Clock.Running ? _net.Clock.Speed : 0;

    /// <summary>
    /// The server frame drawn now, with a fraction: the last frame the server sent, plus how far its clock has run since (at
    /// most a few frames). It never runs backwards except when the server's time jumps (its editor sought or stepped back).
    /// </summary>
    public double ShownFrame { get; private set; } = -1;
    private int _seenClock = -1, _seenJumps;
    private float _clockSeenAt;
    /// <summary>Server seconds that passed this frame (what rounds fly).</summary>
    private float _serverStep;
    private readonly List<(MeshInstance3D Mesh, float T0)> _blasts = new();

    public void Init(Terrain terrain, NetClient net)
    {
        _terrain = terrain;
        _net = net;
        foreach (var k in Kinds)
        {
            _alive[k] = AddMulti(MeshFor(k), false);
            _dead[k] = AddMulti(MeshFor(k), true);
        }
        // trails: thin glowing tubes along the last stretch of each round's flight
        _tracerMesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 1, RadialSegments = 6, Rings = 1 }, InstanceCount = 4096, VisibleInstanceCount = 0 };
        AddChild(new MultiMeshInstance3D
        {
            Multimesh = _tracerMesh,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha },
        });
        // the rounds themselves: bright, glowing, stretched along their flight, larger the further off they are
        foreach (var (cls, col) in BoltColors)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new SphereMesh { Radius = 0.5f, Height = 1, RadialSegments = 8, Rings = 4 }, InstanceCount = 2048, VisibleInstanceCount = 0 };
            AddChild(new MultiMeshInstance3D
            {
                Multimesh = mm,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D { AlbedoColor = col, EmissionEnabled = true, Emission = col, EmissionEnergyMultiplier = 6 },
            });
            _boltMesh[cls] = mm;
        }
        _lines = new ImmediateMesh();
        AddChild(new MeshInstance3D
        {
            Mesh = _lines,
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha },
        });
    }

    private MultiMesh AddMulti(Mesh mesh, bool dead)
    {
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mesh, InstanceCount = 2048, VisibleInstanceCount = 0 };
        AddChild(new MultiMeshInstance3D
        {
            Multimesh = mm,
            MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.8f },
        });
        return mm;
    }

    public static Mesh MeshFor(string kind)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetColor(Colors.White);
        switch (kind)
        {
            case "Inf":
                Terrain.AddBox(st, new Vector3(-0.13f, 0.45f, 0), new Vector3(0.2f, 0.9f, 0.25f));
                Terrain.AddBox(st, new Vector3(0.13f, 0.45f, 0), new Vector3(0.2f, 0.9f, 0.25f));
                Terrain.AddBox(st, new Vector3(0, 1.2f, 0), new Vector3(0.52f, 0.62f, 0.3f));
                Terrain.AddBox(st, new Vector3(0, 1.65f, 0), new Vector3(0.26f, 0.28f, 0.28f));
                st.SetColor(new Color(0.25f, 0.25f, 0.25f));
                Terrain.AddBox(st, new Vector3(0.2f, 1.3f, -0.45f), new Vector3(0.08f, 0.1f, 0.9f));
                break;
            case "Tank":
                Terrain.AddBox(st, new Vector3(0, 0.9f, 0), new Vector3(3.4f, 1.3f, 6.6f));
                Terrain.AddBox(st, new Vector3(0, 1.95f, 0.3f), new Vector3(2.2f, 0.85f, 2.6f));
                Terrain.AddBox(st, new Vector3(0, 2.0f, -2.6f), new Vector3(0.22f, 0.22f, 4.2f));
                break;
            case "Art":
                Terrain.AddBox(st, new Vector3(0, 0.9f, 0), new Vector3(3.2f, 1.4f, 6.8f));
                Terrain.AddBox(st, new Vector3(0, 2.2f, 1.2f), new Vector3(2.8f, 1.3f, 3.2f));
                Terrain.AddBox(st, new Vector3(0, 2.6f, -2.8f), new Vector3(0.3f, 0.3f, 6.5f));
                break;
            default: // supply truck
                Terrain.AddBox(st, new Vector3(0, 1.4f, -2.2f), new Vector3(2.3f, 2.0f, 1.8f));
                Terrain.AddBox(st, new Vector3(0, 1.2f, 1.0f), new Vector3(2.4f, 1.6f, 4.4f));
                break;
        }
        st.GenerateNormals();
        return st.Commit();
    }

    private static Color SideColor(int side) => side == 0 ? new Color(0.3f, 0.5f, 0.95f) : new Color(0.9f, 0.28f, 0.22f);

    public override void _Process(double delta)
    {
        if (_net == null || _terrain?.Map == null) return;
        _clock += (float)delta;

        // which server frame to draw: the one it sent, run on by its clock until the next arrives
        var c = _net.Clock;
        var before = ShownFrame;
        if (_seenClock != _net.ClockVersion) { _seenClock = _net.ClockVersion; _clockSeenAt = _clock; }
        if (c.Cursor >= 0)
        {
            var est = c.Running ? c.Cursor + Math.Min((_clock - _clockSeenAt) / c.DeltaTime * c.Speed, 4) : c.Cursor;
            var jumped = _seenJumps != c.Jumps;
            ShownFrame = jumped || ShownFrame < 0 || Math.Abs(est - ShownFrame) > 8 || !c.Running ? est : Math.Max(ShownFrame, est);
            if (jumped)
            {
                // the server's time jumped (its editor sought or stepped back): what was flying is gone
                _seenJumps = c.Jumps;
                _shells.Clear();
                _streaks.Clear();
                before = ShownFrame;
            }
        }
        _serverStep = before < 0 || ShownFrame < before ? 0 : (float)(ShownFrame - before) * c.DeltaTime;

        if (_seenTables != _net.TablesVersion)
        {
            _seenTables = _net.TablesVersion;
            foreach (var b in _net.Bodies.Values)
            {
                if (!_tracks.TryGetValue(b.Id, out var tr)) _tracks[b.Id] = tr = new Track();
                tr.From = new Vector3(b.FromX, 0, b.FromZ); tr.To = new Vector3(b.X, 0, b.Z); tr.YawFrom = b.FromYaw; tr.YawTo = b.Yaw;
                tr.Alive = b.Alive; tr.Kind = b.Kind; tr.Side = b.Side; tr.Platoon = b.Platoon;
            }
            foreach (var id in new List<int>(_tracks.Keys)) if (!_net.Bodies.ContainsKey(id)) _tracks.Remove(id);
        }
        // how far into the tick the bodies are, as the server has them: (phase + 1) / 10, from 0 right after a tick
        var sinceTick = _net.Phase == 9 ? 0 : _net.Phase + 1;
        var slide = Math.Clamp((float)(sinceTick + (ShownFrame - Math.Max(c.Cursor, 0))) / 10f, 0, 1);

        var count = new Dictionary<string, int>();
        var countDead = new Dictionary<string, int>();
        foreach (var k in Kinds) { count[k] = 0; countDead[k] = 0; }
        foreach (var tr in _tracks.Values)
        {
            var f = slide;
            var p = tr.From.Lerp(tr.To, f);
            tr.Yaw = Mathf.LerpAngle(tr.YawFrom, tr.YawTo, f);
            p.Y = _terrain.HeightAt(p.X, p.Z);
            tr.Now = p;
            if (!_alive.ContainsKey(tr.Kind)) continue;
            var basis = new Basis(Vector3.Up, -tr.Yaw);
            if (tr.Alive)
            {
                var mm = _alive[tr.Kind];
                var i = count[tr.Kind]++;
                if (i >= mm.InstanceCount) continue;
                mm.SetInstanceTransform(i, new Transform3D(basis, p));
                mm.SetInstanceColor(i, SideColor(tr.Side));
            }
            else
            {
                var mm = _dead[tr.Kind];
                var i = countDead[tr.Kind]++;
                if (i >= mm.InstanceCount) continue;
                if (tr.Kind == "Inf") basis = basis * new Basis(Vector3.Right, Mathf.Pi / 2);
                mm.SetInstanceTransform(i, new Transform3D(basis, p + (tr.Kind == "Inf" ? new Vector3(0, 0.25f, 0) : Vector3.Zero)));
                mm.SetInstanceColor(i, new Color(0.18f, 0.17f, 0.16f));
            }
        }
        foreach (var k in Kinds)
        {
            _alive[k].VisibleInstanceCount = Math.Min(count[k], _alive[k].InstanceCount);
            _dead[k].VisibleInstanceCount = Math.Min(countDead[k], _dead[k].InstanceCount);
        }

        UpdatePlayers();
        UpdateFx();
        UpdateMarkers();
    }

    /// <summary>True while the overview camera is on: every platoon gets a label you can read from 3 km up.</summary>
    public bool Overview;
    private readonly Dictionary<int, Label3D> _markers = new();

    private void UpdateMarkers()
    {
        var seen = new HashSet<int>();
        if (Overview)
        {
            var sum = new Dictionary<int, (Vector3 P, int N)>();
            foreach (var tr in _tracks.Values)
                if (tr.Alive) { sum.TryGetValue(tr.Platoon, out var s); sum[tr.Platoon] = (s.P + tr.Now, s.N + 1); }
            foreach (var u in _net.Units.Values)
            {
                if (u.Kind is "Player" or "Ifv") continue;
                var p = sum.TryGetValue(u.Id, out var s) && s.N > 0 ? s.P / s.N : new Vector3(u.X, _terrain.HeightAt(u.X, u.Z), u.Z);
                if (!_markers.TryGetValue(u.Id, out var l))
                {
                    l = new Label3D { Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true, PixelSize = 0.0012f, FontSize = 22,
                        NoDepthTest = true, OutlineSize = 8, OutlineModulate = new Color(0, 0, 0, 0.8f), RenderPriority = 10 };
                    AddChild(l);
                    _markers[u.Id] = l;
                }
                l.Text = $"{u.Kind.ToUpperInvariant()} {u.Strength:0}";
                l.Modulate = SideColor(u.Side).Lightened(0.25f);
                l.GlobalPosition = p + new Vector3(0, 25, 0);
                seen.Add(u.Id);
            }
            foreach (var pl in _net.Players.Values)
            {
                var key = -1000 - pl.Id;
                if (!_markers.TryGetValue(key, out var l))
                {
                    l = new Label3D { Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true, PixelSize = 0.0012f, FontSize = 24,
                        NoDepthTest = true, OutlineSize = 8, OutlineModulate = new Color(0, 0, 0, 0.8f), RenderPriority = 11 };
                    AddChild(l);
                    _markers[key] = l;
                }
                var mine = pl.Client == _net.MyId;
                l.Text = mine ? "▼ YOU" : $"▼ {pl.Name}";
                l.Modulate = mine ? new Color(1f, 0.9f, 0.3f) : new Color(0.7f, 0.9f, 1f);
                l.GlobalPosition = new Vector3(pl.X, _terrain.HeightAt(pl.X, pl.Z) + 25, pl.Z);
                seen.Add(key);
            }
        }
        foreach (var id in new List<int>(_markers.Keys))
            if (!seen.Contains(id)) { _markers[id].QueueFree(); _markers.Remove(id); }
    }

    private void UpdatePlayers()
    {
        var seen = new HashSet<int>();
        foreach (var p in _net.Players.Values)
        {
            if (p.Client == _net.MyId || p.Seat != 0) continue;
            seen.Add(p.Id);
            if (!_players.TryGetValue(p.Id, out var v))
            {
                var node = new MeshInstance3D { Mesh = MeshFor("Inf"), MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.4f, 0.75f, 1f) } };
                var label = new Label3D { Text = p.Name, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Position = new Vector3(0, 2.4f, 0), FontSize = 48, PixelSize = 0.01f };
                node.AddChild(label);
                AddChild(node);
                _players[p.Id] = v = (node, label);
            }
            var target = new Vector3(p.X, p.Y, p.Z);
            v.Node.Position = v.Node.Position.DistanceTo(target) > 20 ? target : v.Node.Position.Lerp(target, 0.3f);
            v.Node.Rotation = new Vector3(0, -p.Yaw, p.Down ? Mathf.Pi / 2 : 0);
            v.Label.Text = p.Down ? $"{p.Name} (down)" : p.Name;
        }
        foreach (var id in new List<int>(_players.Keys))
            if (!seen.Contains(id)) { _players[id].Node.QueueFree(); _players.Remove(id); }
    }

    // ------------------------------------------------------------------ hit boxes (the server's SegHit, same shapes)

    private readonly List<(int Id, int Side, string Kind, Vector3 P, float Yaw)> _boxes = new();

    /// <summary>The local player's feet (null while mounted or down) and the players' vehicle (position, yaw clockwise from north).</summary>
    public Vector3? LocalPlayer;
    public (Vector3 P, float Yaw)? LocalVehicle;

    /// <summary>Draws every hit box (F3).</summary>
    public bool ShowHitboxes;

    /// <summary>Everything a round can hit, where it is drawn this frame: bodies (by body id), players and the vehicle (-1).</summary>
    private void CollectBoxes()
    {
        _boxes.Clear();
        foreach (var (id, tr) in _tracks) if (tr.Alive) _boxes.Add((id, tr.Side, tr.Kind, tr.Now, tr.Yaw));
        foreach (var p in _net.Players.Values)
            if (p.Client != _net.MyId && p.Seat == 0 && !p.Down) _boxes.Add((-1, 0, "Player", new Vector3(p.X, p.Y, p.Z), 0));
        if (LocalPlayer is { } me) _boxes.Add((-1, 0, "Player", me, 0));
        if (LocalVehicle is { } v) _boxes.Add((-1, 0, "Ifv", v.P, v.Yaw));
    }

    /// <summary>
    /// What a ray from o along dir first meets, for picking (the debug camera): any body, alive or fallen, any player on
    /// foot, or the vehicle, by its server entity id, and where. Null when it meets nothing within range.
    /// </summary>
    public (int Entity, Vector3 At)? Pick(Vector3 o, Vector3 dir, float range = 6000)
    {
        var b = o + dir * range;
        var best = 2f;
        var id = -1;
        void Try(int entity, string kind, Vector3 p, float yaw)
        {
            var t = SegHit(kind, p, yaw, o, b);
            if (t >= 0 && t < best) (best, id) = (t, entity);
        }
        foreach (var (bid, tr) in _tracks) Try(bid, tr.Kind, tr.Now, tr.Yaw);
        foreach (var p in _net.Players.Values)
        {
            if (p.Seat != 0 || p.Down) continue;
            Try(p.Id, "Player", p.Client == _net.MyId && LocalPlayer is { } mine ? mine : new Vector3(p.X, p.Y, p.Z), 0);
        }
        foreach (var veh in _net.Vehicles.Values)
            Try(veh.Id, "Ifv", LocalVehicle?.P ?? new Vector3(veh.X, veh.Y, veh.Z), LocalVehicle?.Yaw ?? veh.Yaw);
        return id < 0 ? null : (id, o.Lerp(b, best));
    }

    /// <summary>Where an entity Pick can return is drawn now (on the ground under it), or null when it is gone.</summary>
    public Vector3? Locate(int entity)
    {
        if (_tracks.TryGetValue(entity, out var tr)) return tr.Now;
        if (_net.Players.TryGetValue(entity, out var p))
            return p.Client == _net.MyId && LocalPlayer is { } mine ? mine : new Vector3(p.X, p.Y, p.Z);
        if (_net.Vehicles.TryGetValue(entity, out var veh)) return LocalVehicle?.P ?? new Vector3(veh.X, veh.Y, veh.Z);
        return null;
    }

    private static (Vector3 Half, float Up) BoxOf(string kind) => kind switch
    {
        "Tank" => (new Vector3(1.7f, 1.2f, 3.3f), 1.2f),
        "Art" => (new Vector3(1.6f, 1.5f, 3.4f), 1.5f),
        "Ifv" => (new Vector3(1.75f, 1.05f, 3.3f), 1.3f),
        _ => (new Vector3(1.2f, 1.2f, 3.1f), 1.2f),
    };

    private static bool IsSoldier(string kind) => kind is "Inf" or "Player";

    /// <summary>Where along a→b (0..1) it first enters the hit box of kind at p facing yaw, or -1 (the server's SegHit).</summary>
    public static float SegHit(string kind, Vector3 p, float yaw, Vector3 a, Vector3 b)
    {
        if (IsSoldier(kind)) return SegCapsule(a, b, p + new Vector3(0, 0.25f, 0), p + new Vector3(0, 1.6f, 0), 0.4f);
        var (h, up) = BoxOf(kind);
        float s = Mathf.Sin(yaw), c = Mathf.Cos(yaw);
        Vector3 L(Vector3 q)
        {
            var r = q - p;
            return new Vector3(r.X * c + r.Z * s, r.Y - up, -r.X * s + r.Z * c);
        }
        return SegBox(L(a), L(b), h);
    }

    private static float SegBox(Vector3 a, Vector3 b, Vector3 h)
    {
        float t0 = 0, t1 = 1;
        var d = b - a;
        for (var k = 0; k < 3; k++)
        {
            var o = a[k];
            var v = d[k];
            var e = h[k];
            if (Math.Abs(v) < 1e-6f)
            {
                if (o < -e || o > e) return -1;
                continue;
            }
            var ta = (-e - o) / v;
            var tb = (e - o) / v;
            if (ta > tb) (ta, tb) = (tb, ta);
            t0 = Math.Max(t0, ta);
            t1 = Math.Min(t1, tb);
            if (t0 > t1) return -1;
        }
        return t0;
    }

    private static float SegCapsule(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, float r)
    {
        var d1 = q1 - p1;
        var d2 = q2 - p2;
        var rr = p1 - p2;
        var a = d1.Dot(d1);
        var e = d2.Dot(d2);
        var f = d2.Dot(rr);
        if (a < 1e-9f) return p1.DistanceSquaredTo(p2 + d2 * Math.Clamp(f / e, 0, 1)) <= r * r ? 0 : -1;
        var c = d1.Dot(rr);
        var b = d1.Dot(d2);
        var den = a * e - b * b;
        var s = den > 1e-9f ? Math.Clamp((b * f - c * e) / den, 0, 1) : 0;
        var t = (b * s + f) / e;
        if (t < 0) { t = 0; s = Math.Clamp(-c / a, 0, 1); }
        else if (t > 1) { t = 1; s = Math.Clamp((b - c) / a, 0, 1); }
        var dist2 = (p1 + d1 * s).DistanceSquaredTo(p2 + d2 * t);
        if (dist2 > r * r) return -1;
        return Math.Max(0, s - Mathf.Sqrt(r * r - dist2) / Mathf.Sqrt(a));
    }

    /// <summary>
    /// The nearest enemy body a ray hits within maxDist, by the hit boxes: soldiers as upright capsules, vehicles as boxes the
    /// size of their models. Returns the body id (or -1) and the distance.
    /// </summary>
    public (int Body, float Dist) RayHit(Vector3 o, Vector3 dir, float maxDist, int mySide)
    {
        var best = -1;
        var bt = 2f;
        var b = o + dir * maxDist;
        foreach (var (id, tr) in _tracks)
        {
            if (!tr.Alive || tr.Side == mySide) continue;
            var t = SegHit(tr.Kind, tr.Now, tr.Yaw, o, b);
            if (t >= 0 && t < bt) { bt = t; best = id; }
        }
        return (best, best >= 0 ? bt * maxDist : maxDist);
    }

    // ------------------------------------------------------------------ rounds

    /// <summary>A stretch of a round's flight to draw for a moment (Life seconds).</summary>
    private sealed class Streak { public Vector3 A, B; public float T0, Life, Width; public Color C; }
    private readonly List<Streak> _streaks = new();

    /// <summary>A round the server fired (an AI's), flown here too so it can be seen: it stops at the ground or a hit box.</summary>
    private sealed class Shell { public Vector3 P, V; public float Age; public string Kind; public int Side; }
    private readonly List<Shell> _shells = new();

    /// <summary>Where the newest round the server fired left from, and where it was headed (for the harness camera).</summary>
    public (Vector3 From, Vector3 Toward)? LastLaunch;

    /// <summary>Rounds in flight and tracer streaks drawn this frame (for the harness log).</summary>
    public int ShellsInFlight => _shells.Count;
    public int TracersDrawn => _tracerMesh.VisibleInstanceCount;
    private static readonly Vector3 Gravity = new(0, -9.8f, 0);

    private void UpdateFx()
    {
        var dt = _serverStep; // server time: stands still while it is paused, moves by a frame per step
        foreach (var fx in _net.NewFx)
        {
            // it went off fx.Lead before the newest round of its message: it has flown that far already
            var lead = Math.Clamp(fx.Lead, 0, 1);
            _shells.Add(new Shell { P = fx.P + fx.V * lead + Gravity * (0.5f * lead * lead), V = fx.V + Gravity * lead, Age = lead, Kind = fx.Kind, Side = fx.Side });
            if (fx.Kind != "art") LastLaunch = (fx.P, fx.P + fx.V * 0.4f);
        }
        _net.NewFx.Clear();
        CollectBoxes();
        for (var i = _shells.Count - 1; i >= 0; i--)
        {
            var s = _shells[i];
            var a = s.P;
            var b = a + s.V * dt + Gravity * (0.5f * dt * dt);
            var len = a.DistanceTo(b);
            var best = 2f;
            var n = Math.Max(1, (int)Math.Ceiling(len / 8));
            for (var k = 1; k <= n; k++)
            {
                var q = a.Lerp(b, k / (float)n);
                if (q.Y < _terrain.HeightAt(q.X, q.Z)) { best = (k - 0.5f) / n; break; }
            }
            var mid = (a + b) * 0.5f;
            var reach = len * 0.5f + 8;
            foreach (var box in _boxes)
            {
                if (box.Side == s.Side || box.P.DistanceSquaredTo(mid) > reach * reach) continue;
                var t = SegHit(box.Kind, box.P, box.Yaw, a, b);
                if (t >= 0 && t < best) best = t;
            }
            var wall = _terrain.SegObstacle(a, b);
            if (wall >= 0 && wall < best) best = wall;
            s.Age += dt;
            var end = best <= 1 ? a.Lerp(b, best) : b;
            var col = s.Kind == "art" ? new Color(1f, 0.75f, 0.35f) : s.Side == 0 ? new Color(0.6f, 0.8f, 1f) : new Color(1f, 0.55f, 0.4f);
            _streaks.Add(new Streak { A = a, B = end, T0 = _clock, Life = s.Kind == "art" ? 0.5f : s.Kind == "tank" ? 0.25f : 0.15f, Width = s.Kind == "art" ? 0.3f : s.Kind == "tank" ? 0.12f : 0.05f, C = col });
            if (best > 1)
            {
                var (w, l) = s.Kind == "art" ? (0.7f, 2.2f) : s.Kind == "tank" ? (0.35f, 3f) : (0.12f, 1.8f);
                _bolts.Add((b, s.V, s.Kind == "art" ? "art" : s.Side == 0 ? "blue" : "red", w, l));
            }
            if (best <= 1)
            {
                if (s.Kind == "art") SpawnBlast(end, 0, 14);
                else if (s.Kind == "tank") SpawnBlast(end, 0, 4);
                _shells.RemoveAt(i);
                continue;
            }
            s.P = b;
            s.V += Gravity * dt;
            if (s.Age > 15 || s.P.Y < -100) _shells.RemoveAt(i);
        }

        // trails: tubes that fade, and the rounds: glowing slugs; both grow with distance so they can be seen from far off
        var cam = GetViewport().GetCamera3D();
        var eye = cam?.GlobalPosition ?? Vector3.Zero;
        float Far(Vector3 p) => Math.Max(1, eye.DistanceTo(p) / 60);
        _streaks.RemoveAll(t => _clock - t.T0 > t.Life);
        var shown = 0;
        foreach (var t in _streaks)
        {
            if (shown >= _tracerMesh.InstanceCount) break;
            var d = t.B - t.A;
            var len = d.Length();
            if (len < 0.01f) continue;
            var mid = (t.A + t.B) * 0.5f;
            var alpha = Math.Clamp(1 - (_clock - t.T0) / (t.Life + 0.001f), 0, 1);
            _tracerMesh.SetInstanceTransform(shown, new Transform3D(Along(d / len, t.Width * Far(mid), len), mid));
            _tracerMesh.SetInstanceColor(shown++, new Color(t.C.R, t.C.G, t.C.B, 0.7f * alpha));
        }
        _tracerMesh.VisibleInstanceCount = shown;
        var bolts = new Dictionary<string, int>();
        foreach (var (cls, _) in BoltColors) bolts[cls] = 0;
        foreach (var (p, v, cls, w, l) in _bolts)
        {
            var mm = _boltMesh[cls];
            var i = bolts[cls];
            if (i >= mm.InstanceCount || v.LengthSquared() < 1e-6f) continue;
            var k = Far(p);
            var dir = v.Normalized();
            mm.SetInstanceTransform(i, new Transform3D(Along(dir, w * k, l * k), p - dir * (l * k * 0.5f)));
            bolts[cls] = i + 1;
        }
        foreach (var (cls, n) in bolts) _boltMesh[cls].VisibleInstanceCount = n;
        BoltsDrawn = _bolts.Count;
        _bolts.Clear();

        _lines.ClearSurfaces();
        if (ShowHitboxes)
        {
            _lines.SurfaceBegin(Mesh.PrimitiveType.Lines);
            foreach (var box in _boxes) DrawBox(box.Kind, box.P, box.Yaw, box.Side == 0 ? new Color(0.4f, 0.7f, 1f) : new Color(1f, 0.45f, 0.35f));
            _lines.SurfaceEnd();
        }

        for (var i = _blasts.Count - 1; i >= 0; i--)
        {
            var (m, t0) = _blasts[i];
            var age = _clock - t0;
            if (age < 0) { m.Visible = false; continue; }
            m.Visible = true;
            if (age > 1.2f) { m.QueueFree(); _blasts.RemoveAt(i); continue; }
            var sc = 1 + age * 6;
            m.Scale = new Vector3(sc, sc, sc);
            ((StandardMaterial3D)m.MaterialOverride).AlbedoColor = new Color(1, 0.6f, 0.2f, Math.Clamp(1 - age / 1.2f, 0, 1) * 0.8f);
        }
    }

    /// <summary>A hit box as lines: the box of a vehicle, or a soldier's capsule as a box around it.</summary>
    private void DrawBox(string kind, Vector3 p, float yaw, Color col)
    {
        var (h, up) = IsSoldier(kind) ? (new Vector3(0.4f, 0.875f, 0.4f), 0.925f) : BoxOf(kind);
        float s = Mathf.Sin(yaw), c = Mathf.Cos(yaw);
        Vector3 W(float x, float y, float z) => p + new Vector3(x * c - z * s, y + up, x * s + z * c);
        var corners = new Vector3[8];
        for (var k = 0; k < 8; k++) corners[k] = W((k & 1) == 0 ? -h.X : h.X, (k & 2) == 0 ? -h.Y : h.Y, (k & 4) == 0 ? -h.Z : h.Z);
        _lines.SurfaceSetColor(col);
        foreach (var (i, j) in Edges)
        {
            _lines.SurfaceSetColor(col);
            _lines.SurfaceAddVertex(corners[i]);
            _lines.SurfaceSetColor(col);
            _lines.SurfaceAddVertex(corners[j]);
        }
    }

    private static readonly (int, int)[] Edges = [(0, 1), (2, 3), (4, 5), (6, 7), (0, 2), (1, 3), (4, 6), (5, 7), (0, 4), (1, 5), (2, 6), (3, 7)];

    /// <summary>A flash and fireball at p, delay seconds from now.</summary>
    public void SpawnBlast(Vector3 p, float delay, float radius)
    {
        var m = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = radius / 4, Height = radius / 2 },
            Position = p,
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, AlbedoColor = new Color(1, 0.6f, 0.2f, 0.8f) },
            Visible = false,
        };
        AddChild(m);
        _blasts.Add((m, _clock + delay));
    }

    /// <summary>A stretch of one of the local player's rounds, drawn for a moment; where it hit something, the cannon flashes.</summary>
    public void LocalTracer(Vector3 a, Vector3 b, bool cannon, bool impact)
    {
        _streaks.Add(new Streak { A = a, B = b, T0 = _clock, Life = cannon ? 0.25f : 0.15f, Width = cannon ? 0.12f : 0.05f, C = cannon ? new Color(1, 0.9f, 0.4f) : new Color(1, 1, 0.7f) });
        if (!impact) _bolts.Add((b, b - a, "local", cannon ? 0.35f : 0.12f, cannon ? 3f : 1.8f));
        if (cannon && impact) SpawnBlast(b, 0, 4);
    }

    /// <summary>A basis that lays a unit mesh standing on Y (a cylinder or sphere) along dir: width w, length l.</summary>
    private static Basis Along(Vector3 dir, float w, float l)
    {
        var side = dir.Cross(Math.Abs(dir.Y) > 0.99f ? Vector3.Right : Vector3.Up).Normalized();
        var up = side.Cross(dir);
        return new Basis(side * w, dir * l, up * w);
    }

    /// <summary>Rounds drawn as glowing slugs last frame (for the harness log).</summary>
    public int BoltsDrawn { get; private set; }
}
