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
        public float T0;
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
    private sealed class Tracer { public Vector3 A, B; public float T0, Life; public Color C; public bool Arc; }
    private readonly List<Tracer> _tracers = new();
    private ImmediateMesh _lines;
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

    private const float Interp = 0.5f;

    public override void _Process(double delta)
    {
        if (_net == null || _terrain?.Map == null) return;
        _clock += (float)delta;
        if (_seenTables != _net.TablesVersion)
        {
            _seenTables = _net.TablesVersion;
            foreach (var b in _net.Bodies.Values)
            {
                var to = new Vector3(b.X, 0, b.Z);
                if (!_tracks.TryGetValue(b.Id, out var tr))
                {
                    _tracks[b.Id] = tr = new Track { From = to, To = to, Now = to, YawFrom = b.Yaw, YawTo = b.Yaw, Yaw = b.Yaw, T0 = _clock };
                }
                else if (tr.To != to || tr.YawTo != b.Yaw)
                {
                    tr.From = tr.Now; tr.YawFrom = tr.Yaw; tr.To = to; tr.YawTo = b.Yaw; tr.T0 = _clock;
                }
                tr.Alive = b.Alive; tr.Kind = b.Kind; tr.Side = b.Side; tr.Platoon = b.Platoon;
            }
            foreach (var id in new List<int>(_tracks.Keys)) if (!_net.Bodies.ContainsKey(id)) _tracks.Remove(id);
        }

        var count = new Dictionary<string, int>();
        var countDead = new Dictionary<string, int>();
        foreach (var k in Kinds) { count[k] = 0; countDead[k] = 0; }
        foreach (var tr in _tracks.Values)
        {
            var f = Math.Clamp((_clock - tr.T0) / Interp, 0, 1);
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
                l.Text = mine ? "25bc YOU" : $"25bc {pl.Name}";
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

    /// <summary>Where a platoon (or player, or vehicle) is now, for shots: one of its alive bodies, else its centre.</summary>
    public Vector3? UnitPoint(int unitId, int salt)
    {
        Track best = null;
        var k = 0;
        foreach (var tr in _tracks.Values)
        {
            if (tr.Platoon != unitId || !tr.Alive) continue;
            if (best == null || (salt + k++) % 3 == 0) best = tr;
        }
        if (best != null) return best.Now + new Vector3(0, best.Kind == "Inf" ? 1.3f : 2f, 0);
        foreach (var p in _net.Players.Values) if (p.Id == unitId) return new Vector3(p.X, p.Y + 1.4f, p.Z);
        foreach (var v in _net.Vehicles.Values) if (v.Id == unitId) return new Vector3(v.X, _terrain.HeightAt(v.X, v.Z) + 2.5f, v.Z);
        if (_net.Units.TryGetValue(unitId, out var u)) return new Vector3(u.X, _terrain.HeightAt(u.X, u.Z) + 1.5f, u.Z);
        return null;
    }

    private void UpdateFx()
    {
        foreach (var fx in _net.NewFx)
        {
            var a = UnitPoint(fx.From, (int)(fx.T * 10));
            if (a == null) continue;
            if (fx.Kind == "art")
            {
                var c = _terrain.HexCenter(fx.ToTile);
                var b = new Vector3(c.X, _terrain.HeightAt(c.X, c.Z), c.Z);
                _tracers.Add(new Tracer { A = a.Value, B = b, T0 = _clock, Life = 1.6f, C = new Color(1, 0.8f, 0.5f), Arc = true });
                SpawnBlast(b, 1.0f, 14);
            }
            else
            {
                var b = UnitPoint(fx.To, (int)(fx.T * 7) + 1);
                if (b == null) continue;
                var col = fx.Side == 0 ? new Color(0.6f, 0.8f, 1f) : new Color(1f, 0.6f, 0.45f);
                _tracers.Add(new Tracer { A = a.Value, B = b.Value, T0 = _clock, Life = 0.35f, C = col });
                if (fx.Kind == "cannon") SpawnBlast(b.Value, 0f, 3);
            }
        }
        _net.NewFx.Clear();

        _lines.ClearSurfaces();
        _tracers.RemoveAll(t => _clock - t.T0 > t.Life + (t.Arc ? 0.9f : 0));
        if (_tracers.Count > 0)
        {
            _lines.SurfaceBegin(Mesh.PrimitiveType.Lines);
            foreach (var t in _tracers)
            {
                var age = _clock - t.T0;
                var alpha = Math.Clamp(1 - age / (t.Life + 0.001f), 0, 1);
                if (t.Arc)
                {
                    var k = Math.Clamp(age / 0.9f, 0, 1);
                    var steps = 16;
                    for (var i = 0; i < steps; i++)
                    {
                        var u0 = i / (float)steps * k;
                        var u1 = (i + 1) / (float)steps * k;
                        _lines.SurfaceSetColor(new Color(t.C.R, t.C.G, t.C.B, 0.7f * Math.Max(0.2f, alpha)));
                        _lines.SurfaceAddVertex(Arc(t.A, t.B, u0));
                        _lines.SurfaceSetColor(new Color(t.C.R, t.C.G, t.C.B, 0.7f * Math.Max(0.2f, alpha)));
                        _lines.SurfaceAddVertex(Arc(t.A, t.B, u1));
                    }
                }
                else
                {
                    _lines.SurfaceSetColor(new Color(t.C.R, t.C.G, t.C.B, alpha));
                    _lines.SurfaceAddVertex(t.A);
                    _lines.SurfaceSetColor(new Color(t.C.R, t.C.G, t.C.B, alpha * 0.3f));
                    _lines.SurfaceAddVertex(t.B);
                }
            }
            _lines.SurfaceEnd();
        }

        for (var i = _blasts.Count - 1; i >= 0; i--)
        {
            var (m, t0) = _blasts[i];
            var age = _clock - t0;
            if (age < 0) { m.Visible = false; continue; }
            m.Visible = true;
            if (age > 1.2f) { m.QueueFree(); _blasts.RemoveAt(i); continue; }
            var s = 1 + age * 6;
            m.Scale = new Vector3(s, s, s);
            ((StandardMaterial3D)m.MaterialOverride).AlbedoColor = new Color(1, 0.6f, 0.2f, Math.Clamp(1 - age / 1.2f, 0, 1) * 0.8f);
        }
    }

    private static Vector3 Arc(Vector3 a, Vector3 b, float u)
    {
        var p = a.Lerp(b, u);
        p.Y += Mathf.Sin(u * Mathf.Pi) * Math.Max(40, a.DistanceTo(b) * 0.35f);
        return p;
    }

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

    /// <summary>A tracer for a shot fired here (the local player's), shown at once.</summary>
    public void LocalTracer(Vector3 a, Vector3 b, bool cannon)
    {
        _tracers.Add(new Tracer { A = a, B = b, T0 = _clock, Life = cannon ? 0.5f : 0.25f, C = cannon ? new Color(1, 0.9f, 0.4f) : new Color(1, 1, 0.7f) });
        if (cannon) SpawnBlast(b, 0, 4);
    }

    /// <summary>
    /// The nearest enemy body a ray hits within maxDist: soldiers as upright capsules, vehicles as spheres. Returns the body
    /// id (or -1) and the distance.
    /// </summary>
    public (int Body, float Dist) RayHit(Vector3 o, Vector3 dir, float maxDist, int mySide)
    {
        var best = -1;
        var bd = maxDist;
        foreach (var (id, tr) in _tracks)
        {
            if (!tr.Alive || tr.Side == mySide) continue;
            float d;
            if (tr.Kind == "Inf")
            {
                d = RayCapsule(o, dir, tr.Now + new Vector3(0, 0.3f, 0), tr.Now + new Vector3(0, 1.6f, 0), 0.45f);
            }
            else
            {
                d = RaySphere(o, dir, tr.Now + new Vector3(0, 1.5f, 0), 3.2f);
            }
            if (d >= 0 && d < bd) { bd = d; best = id; }
        }
        return (best, bd);
    }

    private static float RaySphere(Vector3 o, Vector3 d, Vector3 c, float r)
    {
        var oc = o - c;
        var b = oc.Dot(d);
        var cc = oc.Dot(oc) - r * r;
        var h = b * b - cc;
        if (h < 0) return -1;
        var t = -b - Mathf.Sqrt(h);
        return t >= 0 ? t : -1;
    }

    private static float RayCapsule(Vector3 o, Vector3 d, Vector3 a, Vector3 b, float r)
    {
        // distance between the ray and the segment ab, sampled: cheap and good enough for programmer art
        var best = -1f;
        for (var i = 0; i <= 4; i++)
        {
            var t = RaySphere(o, d, a.Lerp(b, i / 4f), r);
            if (t >= 0 && (best < 0 || t < best)) best = t;
        }
        return best;
    }
}
