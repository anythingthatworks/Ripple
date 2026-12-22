using System.Collections.Generic;
using Godot;

namespace Battalion;

/// <summary>The escort dropship as the server sends it: where (zero: not out), heading, the spot it fires on, whether it is firing, its rounds.</summary>
public sealed record EscortInfo(Vector3 P, float Yaw, Vector3 Aim, bool Engaging, List<DrillShotInfo> Shots);

/// <summary>
/// The escort: a friendly dropship that keeps by the players and fires on what they lase (the server's EscortStep). Programmer art: a fuselage
/// with stub wings, a rotor in a ring on each wingtip, a chin gun that turns to its target, blue-grey with a pale stripe; its rounds as bright tracers.
/// </summary>
public partial class EscortView : Node3D
{
    private NetClient _net;
    private Node3D _craft, _gun;
    private readonly List<Node3D> _rotors = new();
    private readonly List<MeshInstance3D> _tracers = new();
    private float _lastSim;
    private double _shotsAt;

    public void Init(NetClient net)
    {
        _net = net;
        _craft = new Node3D { Visible = false };
        AddChild(_craft);
        StandardMaterial3D hull = new StandardMaterial3D { AlbedoColor = new Color(0.3f, 0.36f, 0.42f), Roughness = 0.6f, Metallic = 0.3f };
        StandardMaterial3D dark = new StandardMaterial3D { AlbedoColor = new Color(0.12f, 0.13f, 0.15f), Roughness = 0.5f };
        StandardMaterial3D stripe = new StandardMaterial3D { AlbedoColor = new Color(0.75f, 0.85f, 0.9f) };
        StandardMaterial3D glass = new StandardMaterial3D { AlbedoColor = new Color(0.2f, 0.35f, 0.45f, 0.7f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Metallic = 0.7f, Roughness = 0.05f };
        void Box(Vector3 size, Vector3 at, Material m, Node3D to = null) => (to ?? _craft).AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, Position = at, MaterialOverride = m });
        Box(new Vector3(2.6f, 2.4f, 11), new Vector3(0, 0, 0), hull); // the fuselage
        Box(new Vector3(2.2f, 1.4f, 2.4f), new Vector3(0, 0.2f, -6.3f), glass); // the cockpit
        Box(new Vector3(1.2f, 1.2f, 6), new Vector3(0, 0.5f, 8), hull); // the tail boom
        Box(new Vector3(0.3f, 2.6f, 1.8f), new Vector3(0, 1.8f, 10.4f), hull); // the fin
        Box(new Vector3(4.5f, 0.15f, 1.3f), new Vector3(0, 1.4f, 10.4f), hull); // the tailplane
        Box(new Vector3(2.62f, 0.3f, 8), new Vector3(0, -0.2f, 0.5f), stripe); // the stripe
        Box(new Vector3(12, 0.35f, 2.2f), new Vector3(0, 0.9f, 0), hull); // the stub wings
        foreach (int s in new[] { -1, 1 })
        {
            Box(new Vector3(1.2f, 1.4f, 3.2f), new Vector3(s * 6.4f, 1.2f, 0), dark); // the engine
            Node3D rotor = new Node3D { Position = new Vector3(s * 6.4f, 2.1f, 0) };
            _craft.AddChild(rotor);
            for (int b = 0; b < 3; b++)
            {
                Node3D arm = new Node3D { Rotation = new Vector3(0, b * Mathf.Tau / 3, 0) };
                rotor.AddChild(arm);
                Box(new Vector3(0.4f, 0.06f, 4.2f), new Vector3(0, 0, 2.1f), dark, arm);
            }
            _rotors.Add(rotor);
            _craft.AddChild(new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = 4.4f, OuterRadius = 4.8f }, Position = new Vector3(s * 6.4f, 2.1f, 0), MaterialOverride = hull }); // the ring round it
        }
        _gun = new Node3D { Position = new Vector3(0, -1.5f, -4.5f) };
        _craft.AddChild(_gun);
        Box(new Vector3(0.8f, 0.7f, 0.8f), Vector3.Zero, dark, _gun);
        Box(new Vector3(0.15f, 0.15f, 2.2f), new Vector3(0, 0, -1.3f), dark, _gun);
    }

    public override void _Process(double delta)
    {
        EscortInfo e = _net.Escort;
        float dt = (float)delta;
        _craft.Visible = e != null && e.P != Vector3.Zero;
        if (!_craft.Visible) return;
        Vector3 want = e.P;
        _craft.Position = _craft.Position.DistanceTo(want) > 60 ? want : _craft.Position.Lerp(want, Mathf.Min(1, dt * 8));
        Vector3 vel = (want - _craft.Position);
        float bank = Mathf.Clamp(vel.Dot(new Vector3(Mathf.Cos(e.Yaw), 0, Mathf.Sin(e.Yaw))) * -0.02f, -0.3f, 0.3f);
        _craft.Rotation = new Vector3(0, -e.Yaw, bank);
        foreach (Node3D r in _rotors) r.RotateY(dt * 25);
        if (e.Engaging) _gun.LookAt(e.Aim, Vector3.Up);
        else _gun.Rotation = Vector3.Zero;
        // the rounds: tracers flying at 500 m/s from the gun to where they struck
        float now = _net.SimTime + (float)(Time.GetTicksMsec() / 1000.0 - _shotsAt);
        if (_net.SimTime != _lastSim) { _lastSim = _net.SimTime; _shotsAt = Time.GetTicksMsec() / 1000.0; now = _net.SimTime; }
        int used = 0;
        foreach (DrillShotInfo s in e.Shots)
        {
            float len = s.From.DistanceTo(s.To), head = (now - s.T) * 500;
            if (head < 0 || head - 7 > len) continue;
            if (used == _tracers.Count)
            {
                StandardMaterial3D glow = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1f, 0.9f, 0.5f), EmissionEnabled = true, Emission = new Color(1f, 0.85f, 0.4f), EmissionEnergyMultiplier = 8 };
                MeshInstance3D m = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.12f, 0.12f, 1) }, MaterialOverride = glow, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                AddChild(m);
                _tracers.Add(m);
            }
            Vector3 dir = (s.To - s.From).Normalized();
            float h = Mathf.Min(head, len), t = Mathf.Max(0, head - 7);
            MeshInstance3D tr = _tracers[used++];
            tr.Visible = h > t;
            if (h <= t) continue;
            tr.GlobalTransform = new Transform3D(Basis.LookingAt(dir, Mathf.Abs(dir.Y) > 0.99f ? Vector3.Right : Vector3.Up).Scaled(new Vector3(1, 1, h - t)), s.From + dir * ((h + t) / 2));
        }
        for (int i = used; i < _tracers.Count; i++) _tracers[i].Visible = false;
    }
}
