using System;
using Godot;

namespace Battalion;

/// <summary>The great gun as the server reports it (NetGun): where, which way it fires, when it last fired and how often, its health.</summary>
public sealed record GunInfo(float X, float Z, float Yaw, float Last, int Shots, float Hp);

/// <summary>
/// The mission's great gun, a railway-gun sized monster on a turntable: a 70 m barrel raised high toward the players' side, which fires over them every minute
/// or so. Each shot: the barrel kicks back, a flash that lights the battlefield, a ring of smoke, the shell flying off up into the sky, and a boom heard
/// when the sound gets there (a shake too, near it).
/// </summary>
public partial class GunView : Node3D
{
    private Terrain _terrain;
    private Sounds _sounds;
    private Smoke _smoke;
    private Node3D _turret, _barrel;
    private OmniLight3D _flash;
    private MeshInstance3D _shell;
    private int _shots = -1;
    private float _since = 99, _shake;
    private Vector3 _shellP, _shellV;
    private const float Pitch = 0.75f, Length = 70;

    public void Init(Terrain terrain, Sounds sounds, Smoke smoke)
    {
        (_terrain, _sounds, _smoke) = (terrain, sounds, smoke);
        StandardMaterial3D steel = new StandardMaterial3D { AlbedoColor = new Color(0.27f, 0.28f, 0.26f), Roughness = 0.6f, Metallic = 0.5f };
        StandardMaterial3D concrete = new StandardMaterial3D { AlbedoColor = new Color(0.45f, 0.44f, 0.41f), Roughness = 0.95f };
        void Box(Node3D parent, Vector3 at, Vector3 size, Material m) => parent.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size, Material = m }, Position = at });
        void Drum(Node3D parent, Vector3 at, float r, float h, Material m, Vector3 rot) => parent.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = r, BottomRadius = r, Height = h, Material = m }, Position = at, Rotation = rot });
        // the emplacement: a round concrete pit wall and a turntable
        Drum(this, new Vector3(0, 1.5f, 0), 26, 3, concrete, Vector3.Zero);
        Drum(this, new Vector3(0, 3.2f, 0), 20, 0.6f, steel, Vector3.Zero);
        _turret = new Node3D { Position = new Vector3(0, 3.5f, 0) };
        AddChild(_turret);
        // the carriage: two great side walls, a housing between them
        Box(_turret, new Vector3(-6, 8, 4), new Vector3(2, 16, 26), steel);
        Box(_turret, new Vector3(6, 8, 4), new Vector3(2, 16, 26), steel);
        Box(_turret, new Vector3(0, 4, 12), new Vector3(10, 8, 10), steel);
        // the barrel, on its trunnions, raised toward -Z (forward)
        Node3D cradle = new Node3D { Position = new Vector3(0, 13, 0), Rotation = new Vector3(Pitch, 0, 0) };
        _turret.AddChild(cradle);
        _barrel = new Node3D();
        cradle.AddChild(_barrel);
        Drum(_barrel, new Vector3(0, 0, -Length * 0.5f + 8), 2.2f, Length, steel, new Vector3(Mathf.Pi / 2, 0, 0));
        Drum(_barrel, new Vector3(0, 0, 6), 3.4f, 16, steel, new Vector3(Mathf.Pi / 2, 0, 0)); // the breech
        Drum(_barrel, new Vector3(0, 0, -Length + 9), 2.6f, 3, steel, new Vector3(Mathf.Pi / 2, 0, 0)); // the muzzle band
        _flash = new OmniLight3D { LightColor = new Color(1, 0.8f, 0.5f), OmniRange = 900, LightEnergy = 0, ShadowEnabled = false };
        AddChild(_flash);
        _shell = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 2.5f, Height = 5, Material = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1, 0.7f, 0.3f), EmissionEnabled = true, Emission = new Color(1, 0.6f, 0.2f), EmissionEnergyMultiplier = 6 } },
            Visible = false,
        };
        AddChild(_shell);
        Scale = Vector3.One * 2.2f; // a monster: seen from the staging area, 2 km off
        Visible = false;
    }

    /// <summary>The muzzle, in the world.</summary>
    private Vector3 Muzzle => _barrel.GlobalTransform * new Vector3(0, 0, -Length + 8);

    public void SetNet(GunInfo g)
    {
        if (g == null || (g.X == 0 && g.Z == 0)) { Visible = false; _shots = -1; return; }
        Vector3 at = new Vector3(g.X, _terrain.HeightAt(g.X, g.Z) - 1, g.Z);
        if (!Visible || Position.DistanceTo(at) > 1) Position = at;
        Visible = true;
        _turret.Rotation = new Vector3(0, -g.Yaw, 0);
        if (_shots < 0) _shots = g.Shots; // joined late: no shot from before
        if (g.Shots > _shots)
        {
            _shots = g.Shots;
            Fire();
        }
    }

    private void Fire()
    {
        _since = 0;
        Vector3 m = Muzzle;
        Vector3 dir = (_barrel.GlobalTransform.Basis * Vector3.Forward).Normalized();
        _flash.GlobalPosition = m;
        _shellP = m;
        _shellV = dir * 700;
        _shell.Visible = true;
        for (int i = 0; i < 14; i++)
        {
            float a = i / 14f * Mathf.Tau;
            Vector3 side = new Vector3(MathF.Cos(a), 0.3f * MathF.Sin(a * 3), MathF.Sin(a));
            _smoke.Puff(m + dir * 6, dir * 30 + side * 18, 6, 26, 9, new Color(0.7f, 0.68f, 0.64f, 0.6f));
        }
        _smoke.Puff(m, dir * 50, 10, 40, 12, new Color(0.8f, 0.76f, 0.7f, 0.5f));
        _sounds.Play("gun", m);
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        float dt = (float)delta;
        _since += dt;
        // the barrel kicks back 4 m and runs out again over 3 s
        _barrel.Position = new Vector3(0, 0, 4 * MathF.Max(0, 1 - _since / 3f) * MathF.Min(1, _since * 20));
        _flash.LightEnergy = _since < 1.5f ? 60 * MathF.Exp(-_since * 5) : 0;
        if (_shell.Visible)
        {
            _shellP += _shellV * dt;
            _shell.GlobalPosition = _shellP;
            if (_since > 6) _shell.Visible = false;
        }
        // a shake when the sound arrives: hard near it, a tremor 3 km off
        if (GetViewport().GetCamera3D() is { } cam)
        {
            float d = cam.GlobalPosition.DistanceTo(GlobalPosition);
            float heard = d / 343f;
            if (_since >= heard && _since < heard + dt + 0.001f) _shake = Math.Clamp(1.2f - d / 2500f, 0.05f, 1);
            _shake = MathF.Max(0, _shake - dt * 0.8f);
            cam.HOffset = _shake * 0.25f * MathF.Sin(_since * 61);
            cam.VOffset = _shake * 0.25f * MathF.Sin(_since * 47 + 1);
        }
    }
}
