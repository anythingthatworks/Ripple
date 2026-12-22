using System.Collections.Generic;
using Godot;

namespace Battalion;

/// <summary>One of the escort's rounds as the server sends it: when, from where to where it strikes, a rocket or a chin gun round, when it gets there.</summary>
public sealed record EscortShotInfo(float T, Vector3 From, Vector3 To, bool Rocket, float Arrive);

/// <summary>The escort as the server sends it: where (zero: not out), heading, the spot it fires on, whether it is firing, its rounds.</summary>
public sealed record EscortInfo(Vector3 P, float Yaw, Vector3 Aim, bool Engaging, List<EscortShotInfo> Shots);

/// <summary>
/// The escort: a second Heron (the same model, "HERON 08", only to look at: nothing collides with it) that keeps by the players and fires on
/// what they lase with the Heron's weapons (the server's EscortStep): chin gun rounds as bright tracers at 300 m/s, rockets at 160 m/s trailing
/// smoke, each striking where the server says, with a puff of dust (a round) or a burst (a rocket).
/// </summary>
public partial class EscortView : Node3D
{
    private NetClient _net;
    private Smoke _smoke;
    private CraftController _craft;
    private readonly List<MeshInstance3D> _tracers = new(), _rockets = new();
    private readonly HashSet<(float, float)> _struck = new();
    private float _lastSim;
    private double _shotsAt;
    private Vector3 _was;

    public void Init(NetClient net, Terrain terrain, Smoke smoke)
    {
        (_net, _smoke) = (net, smoke);
        _craft = new CraftController();
        AddChild(_craft);
        _craft.Init(terrain, ghost: true, name: "HERON 08");
    }

    private MeshInstance3D Glow(List<MeshInstance3D> pool, int i, bool rocket)
    {
        if (i < pool.Count) return pool[i];
        StandardMaterial3D glow = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = rocket ? new Color(1f, 0.75f, 0.4f) : new Color(1f, 0.9f, 0.5f),
            EmissionEnabled = true, Emission = rocket ? new Color(1f, 0.6f, 0.25f) : new Color(1f, 0.85f, 0.4f), EmissionEnergyMultiplier = rocket ? 5 : 8,
        };
        MeshInstance3D m = new MeshInstance3D { Mesh = new BoxMesh { Size = rocket ? new Vector3(0.25f, 0.25f, 1.6f) : new Vector3(0.12f, 0.12f, 1) }, MaterialOverride = glow, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(m);
        pool.Add(m);
        return m;
    }

    public override void _Process(double delta)
    {
        EscortInfo e = _net.Escort;
        float dt = (float)delta;
        _craft.Visible = e != null && e.P != Vector3.Zero;
        if (!_craft.Visible) return;
        Vector3 at = _craft.GlobalPosition.DistanceTo(e.P) > 60 ? e.P : _craft.GlobalPosition.Lerp(e.P, Mathf.Min(1, dt * 8));
        _craft.Velocity = dt > 0 ? (at - _was) / dt : Vector3.Zero;
        _was = at;
        float bank = Mathf.Clamp(_craft.Velocity.Dot(new Vector3(Mathf.Cos(e.Yaw), 0, Mathf.Sin(e.Yaw))) * -0.01f, -0.3f, 0.3f);
        float pitch = Mathf.Clamp(_craft.Velocity.Dot(new Vector3(Mathf.Sin(e.Yaw), 0, -Mathf.Cos(e.Yaw))) * -0.004f, -0.2f, 0.2f);
        _craft.GlobalPosition = at;
        _craft.Rotation = new Vector3(pitch, -e.Yaw, bank);
        _craft.GhostAim = e.Engaging ? e.Aim : Vector3.Zero;

        // the rounds: from the gun or the pod to where they strike, at their speeds
        float now = _net.SimTime + (float)(Time.GetTicksMsec() / 1000.0 - _shotsAt);
        if (_net.SimTime != _lastSim) { _lastSim = _net.SimTime; _shotsAt = Time.GetTicksMsec() / 1000.0; now = _net.SimTime; }
        int tracers = 0, rockets = 0;
        foreach (EscortShotInfo s in e.Shots)
        {
            float len = s.From.DistanceTo(s.To), speed = s.Rocket ? 160 : 300, tail = s.Rocket ? 1.6f : 9;
            float head = (now - s.T) * speed;
            if (head >= len)
            {
                if (_struck.Add((s.T, s.From.X)) && now - s.Arrive < 1)
                {
                    if (s.Rocket) _smoke?.Burst(s.To, 4);
                    else _smoke?.Puff(s.To, new Vector3(0, 2.5f, 0), 0.3f, 1.4f, 1.2f, new Color(0.4f, 0.35f, 0.28f, 0.7f));
                }
                continue;
            }
            if (head < 0) continue;
            Vector3 dir = (s.To - s.From).Normalized();
            float h = head, t = Mathf.Max(0, head - tail);
            if (h <= t) continue;
            MeshInstance3D m = s.Rocket ? Glow(_rockets, rockets++, true) : Glow(_tracers, tracers++, false);
            m.Visible = true;
            m.GlobalTransform = new Transform3D(Basis.LookingAt(dir, Mathf.Abs(dir.Y) > 0.99f ? Vector3.Right : Vector3.Up).Scaled(new Vector3(1, 1, s.Rocket ? 1 : h - t)), s.From + dir * ((h + t) / 2));
            if (s.Rocket && GD.Randf() < dt * 40) _smoke?.Puff(s.From + dir * t, Vector3.Up * 0.3f, 0.3f, 1.2f, 1.5f, new Color(0.85f, 0.85f, 0.85f, 0.5f));
        }
        for (int i = tracers; i < _tracers.Count; i++) _tracers[i].Visible = false;
        for (int i = rockets; i < _rockets.Count; i++) _rockets[i].Visible = false;
        if (_struck.Count > 400) _struck.Clear();
    }
}
