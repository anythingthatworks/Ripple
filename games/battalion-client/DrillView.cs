using System.Collections.Generic;
using Godot;

namespace Battalion;

/// <summary>The practice areas as the server lays them out (NetDrill): the killhouse's middle and walls, the UI area, the gunship's pad.</summary>
public sealed record DrillInfo(int Seed, float Kx, float Kz, float Ux, float Uz, float PadX, float PadZ, List<(float X0, float Z0, float X1, float Z1)> Walls);

/// <summary>A round a killhouse man fired: when (battle time), from, to, and whether it hit.</summary>
public sealed record DrillShotInfo(float T, Vector3 From, Vector3 To, bool Hit);

/// <summary>
/// The practice areas by the start and the gunship's pad: the killhouse (plywood walls 3 m high you can't walk or shoot through, a concrete floor that
/// marks where its men fire at you, and a sign), the UI area's sign, the helipad (a concrete disc with a yellow ring and a white H), and the killhouse
/// men's rounds, drawn as short-lived tracers.
/// </summary>
public partial class DrillView : Node3D
{
    private NetClient _net;
    private Terrain _terrain;
    private Node3D _built;
    private int _builtFor = -1;
    private MeshInstance3D _tracers;
    private StandardMaterial3D _tracerMat;

    public void Init(NetClient net, Terrain terrain)
    {
        (_net, _terrain) = (net, terrain);
        _tracerMat = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true };
        _tracers = new MeshInstance3D { MaterialOverride = _tracerMat };
        AddChild(_tracers);
    }

    public override void _Process(double delta)
    {
        DrillInfo d = _net.Drill;
        if (d != null && d.Seed != _builtFor && _terrain.Map != null && _terrain.Map.Seed == d.Seed && _terrain.Width > 1)
        {
            _builtFor = d.Seed;
            _built?.QueueFree();
            _built = new Node3D();
            AddChild(_built);
            Build(d);
        }
        Tracers();
    }

    private void Build(DrillInfo d)
    {
        StandardMaterial3D ply = new StandardMaterial3D { AlbedoColor = new Color(0.72f, 0.6f, 0.42f), Roughness = 0.9f };
        StandardMaterial3D concrete = new StandardMaterial3D { AlbedoColor = new Color(0.62f, 0.62f, 0.6f), Roughness = 0.95f };
        StandardMaterial3D stripe = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.78f, 0.1f), Roughness = 0.8f };
        StandardMaterial3D white = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.95f, 0.93f), Roughness = 0.8f };
        // the walls: a box along each, from below the lowest ground under it to 3 m over the highest
        foreach ((float x0, float z0, float x1, float z1) in d.Walls)
        {
            Vector3 a = new(x0, 0, z0), b = new(x1, 0, z1);
            float len = a.DistanceTo(b);
            float lo = float.MaxValue, hi = float.MinValue;
            for (int i = 0; i <= 8; i++)
            {
                Vector3 p = a.Lerp(b, i / 8f);
                float h = _terrain.HeightAt(p.X, p.Z);
                lo = Mathf.Min(lo, h);
                hi = Mathf.Max(hi, h);
            }
            float bottom = lo - 0.6f, top = hi + 3;
            Vector3 mid = (a + b) / 2;
            StaticBody3D wall = new StaticBody3D { Position = new Vector3(mid.X, (bottom + top) / 2, mid.Z), Rotation = new Vector3(0, Mathf.Atan2(b.X - a.X, b.Z - a.Z), 0) };
            Vector3 size = new Vector3(0.2f, top - bottom, len + 0.2f);
            wall.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
            wall.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size, Material = ply } });
            _built.AddChild(wall);
        }
        // the floor where its men fire: concrete laid over the ground, a yellow line around its edge
        _built.AddChild(Drape(d.Kx, d.Kz, 25, 17, 1, concrete, 0.05f));
        foreach ((float cx, float cz, float hx, float hz) in new[] { (d.Kx, d.Kz - 17, 25f, 0.25f), (d.Kx, d.Kz + 17, 25f, 0.25f), (d.Kx - 25, d.Kz, 0.25f, 17f), (d.Kx + 25, d.Kz, 0.25f, 17f) })
            _built.AddChild(Drape(cx, cz, hx, hz, 0.5f, stripe, 0.07f));
        Sign("KILLHOUSE", new Vector3(d.Kx + 3, _terrain.HeightAt(d.Kx + 3, d.Kz + 17) + 4.5f, d.Kz + 17.2f)); // over the main door
        Sign("UI TEST AREA", new Vector3(d.Ux, _terrain.HeightAt(d.Ux, d.Uz - 7) + 2.5f, d.Uz - 7)); // the far edge of the pad, ahead of whoever arrives on it
        _built.AddChild(Drape(d.Ux, d.Uz, 6, 6, 1, concrete, 0.05f));
        // the post the area's laser stands on (Main.FixedLase): always on one of its men
        float postY = _terrain.HeightAt(d.Ux + 6, d.Uz - 5);
        _built.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.12f, 1.5f, 0.12f) }, Position = new Vector3(d.Ux + 6, postY + 0.75f, d.Uz - 5), MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.2f, 0.2f, 0.2f) } });
        _built.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.25f, 0.18f, 0.35f) }, Position = new Vector3(d.Ux + 6, postY + 1.6f, d.Uz - 5), MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.25f, 0.28f, 0.2f) } });
        // the helipad: a square of concrete laid over the ground (no step to trip on), a yellow edge, a white H
        _built.AddChild(Drape(d.PadX, d.PadZ, 15, 15, 1, concrete, 0.05f));
        foreach ((float cx, float cz, float hx, float hz) in new[] { (d.PadX, d.PadZ - 14.6f, 15f, 0.35f), (d.PadX, d.PadZ + 14.6f, 15f, 0.35f), (d.PadX - 14.6f, d.PadZ, 0.35f, 15f), (d.PadX + 14.6f, d.PadZ, 0.35f, 15f) })
            _built.AddChild(Drape(cx, cz, hx, hz, 0.5f, stripe, 0.07f));
        foreach ((float cx, float cz, float hx, float hz) in new[] { (d.PadX - 2.2f, d.PadZ, 0.5f, 3.5f), (d.PadX + 2.2f, d.PadZ, 0.5f, 3.5f), (d.PadX, d.PadZ, 1.7f, 0.5f) })
            _built.AddChild(Drape(cx, cz, hx, hz, 0.5f, white, 0.08f));
    }

    private void Sign(string text, Vector3 at)
    {
        _built.AddChild(new Label3D
        {
            Text = text, Position = at, FontSize = 96, PixelSize = 0.006f, OutlineSize = 18, Modulate = new Color(1f, 0.92f, 0.6f),
            OutlineModulate = new Color(0.1f, 0.08f, 0.02f), Billboard = BaseMaterial3D.BillboardModeEnum.FixedY,
        });
    }

    /// <summary>A sheet laid over the ground (a step every m), half-sizes hx by hz around (cx, cz), lift m above it.</summary>
    private MeshInstance3D Drape(float cx, float cz, float hx, float hz, float step, Material m, float lift)
    {
        SurfaceTool st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        int nx = Mathf.Max(1, Mathf.CeilToInt(hx * 2 / step)), nz = Mathf.Max(1, Mathf.CeilToInt(hz * 2 / step));
        for (int j = 0; j <= nz; j++)
            for (int i = 0; i <= nx; i++)
            {
                float x = cx - hx + hx * 2 * i / nx, z = cz - hz + hz * 2 * j / nz;
                st.SetNormal(Vector3.Up);
                st.AddVertex(new Vector3(x, _terrain.HeightAt(x, z) + lift, z));
            }
        for (int j = 0; j < nz; j++)
            for (int i = 0; i < nx; i++)
            {
                int a = j * (nx + 1) + i, b = a + 1, c = a + nx + 1, e = c + 1;
                st.AddIndex(a); st.AddIndex(b); st.AddIndex(e);
                st.AddIndex(a); st.AddIndex(e); st.AddIndex(c);
            }
        return new MeshInstance3D { Mesh = st.Commit(), MaterialOverride = m };
    }

    private readonly List<MeshInstance3D> _bolts = new();

    /// <summary>The killhouse men's bolts: glowing red streaks flying at 120 m/s (the server's speed), gone where they hit.</summary>
    private void Tracers()
    {
        List<DrillShotInfo> shots = _net.DrillShots;
        float now = _net.SimTime + (float)(Time.GetTicksMsec() / 1000.0 - _shotsAt);
        if (_net.SimTime != _lastSim) { _lastSim = _net.SimTime; _shotsAt = Time.GetTicksMsec() / 1000.0; now = _net.SimTime; }
        int used = 0;
        foreach (DrillShotInfo s in shots)
        {
            float head = (now - s.T) * 120, len = s.From.DistanceTo(s.To);
            if (head < 0 || head - 5 > len) continue;
            if (used == _bolts.Count)
            {
                StandardMaterial3D glow = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1f, 0.3f, 0.2f), EmissionEnabled = true, Emission = new Color(1f, 0.25f, 0.15f), EmissionEnergyMultiplier = 10 };
                MeshInstance3D b = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.09f, 0.09f, 1) }, MaterialOverride = glow, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                AddChild(b);
                _bolts.Add(b);
            }
            Vector3 dir = (s.To - s.From).Normalized();
            float h = Mathf.Min(head, len), t = Mathf.Max(0, head - 5);
            MeshInstance3D bolt = _bolts[used++];
            bolt.Visible = h > t;
            if (h <= t) continue;
            Vector3 mid = s.From + dir * ((h + t) / 2);
            Basis basis = Basis.LookingAt(dir, Mathf.Abs(dir.Y) > 0.99f ? Vector3.Right : Vector3.Up).Scaled(new Vector3(1, 1, h - t));
            bolt.GlobalTransform = new Transform3D(basis, mid);
        }
        for (int i = used; i < _bolts.Count; i++) _bolts[i].Visible = false;
    }
    private float _lastSim;
    private double _shotsAt;
}
