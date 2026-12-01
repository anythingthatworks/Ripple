using System;
using Godot;

namespace Battalion;

/// <summary>
/// The players' IFV (a Bradley-type programmer-art box): its driver's client drives it (W/S throttle, A/D steer, arcade
/// handling, rivers impassable), its gunner's client aims the turret with the mouse and fires the 25 mm cannon. Everyone
/// else sees it where the server says.
/// </summary>
public partial class VehicleController : CharacterBody3D
{
    public int UnitId = -1;
    public Node3D Hull, Turret, Gun;
    public Camera3D ChaseCam, GunnerCam;
    public bool LocalDriver, LocalGunner;
    public float Speed, TurretYaw, TurretPitch;
    private Terrain _terrain;
    private Vector3 _netTarget;
    private float _netYaw;
    private bool _placed;
    private float _chaseYaw;
    private StandardMaterial3D _paint;
    private static readonly Color Olive = new(0.36f, 0.42f, 0.3f), Burnt = new(0.08f, 0.07f, 0.06f);
    public bool Down;
    public bool BotDrive;
    public float BotThrottle, BotSteer;
    private const float MaxFwd = 18f, MaxBack = 6f, Accel = 6f, Brake = 14f, TurnRate = 0.9f, Gravity = 9.8f, Sens = 0.0025f;

    public void Init(Terrain terrain)
    {
        _terrain = terrain;
        AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(3.3f, 2.0f, 6.4f) }, Position = new Vector3(0, 1.25f, 0) });
        Hull = new Node3D();
        AddChild(Hull);
        var mat = _paint = new StandardMaterial3D { AlbedoColor = Olive, Roughness = 0.8f };
        var dark = new StandardMaterial3D { AlbedoColor = new Color(0.12f, 0.12f, 0.12f) };
        Hull.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(3.3f, 1.6f, 6.4f) }, Position = new Vector3(0, 1.3f, 0), MaterialOverride = mat });
        Hull.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(3.5f, 0.9f, 6.6f) }, Position = new Vector3(0, 0.55f, 0), MaterialOverride = dark });
        Hull.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(2.9f, 0.5f, 1.2f) }, Position = new Vector3(0, 1.7f, -3.0f), Rotation = new Vector3(0.5f, 0, 0), MaterialOverride = mat });
        Turret = new Node3D { Position = new Vector3(0.3f, 2.1f, 0.2f) };
        Hull.AddChild(Turret);
        Turret.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(2.0f, 0.85f, 2.4f) }, Position = new Vector3(0, 0.42f, 0), MaterialOverride = mat });
        Gun = new Node3D { Position = new Vector3(0, 0.5f, -1.1f) };
        Turret.AddChild(Gun);
        Gun.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.14f, 0.14f, 2.6f) }, Position = new Vector3(0, 0, -1.3f), MaterialOverride = dark });
        ChaseCam = new Camera3D { Position = new Vector3(0, 6.5f, 13f), Rotation = new Vector3(-0.32f, 0, 0), Fov = 75, Far = 6000 };
        AddChild(ChaseCam);
        GunnerCam = new Camera3D { Position = new Vector3(0, 0.3f, -2.7f), Fov = 55, Near = 0.05f, Far = 6000 };
        Gun.AddChild(GunnerCam);
        FloorMaxAngle = Mathf.DegToRad(40);
    }

    public float Yaw => -Rotation.Y;

    public void Aim(Vector2 rel)
    {
        TurretYaw -= rel.X * Sens;
        TurretPitch = Mathf.Clamp(TurretPitch - rel.Y * Sens, -0.15f, 0.9f);
    }

    public void ChaseLook(Vector2 rel) => _chaseYaw -= rel.X * Sens;

    /// <summary>The server's view (used unless this client drives / aims).</summary>
    public void SetNet(VehicleView v)
    {
        _netTarget = new Vector3(v.X, v.Y, v.Z);
        _netYaw = v.Yaw;
        Down = v.Down;
        _paint.AlbedoColor = v.Down ? Burnt : Olive;
        if (!LocalGunner) { TurretYaw = v.TurretYaw; TurretPitch = v.TurretPitch; }
        if (!_placed || LocalDriver) return;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_terrain?.Map == null) return;
        var dt = (float)delta;
        if (!_placed && _netTarget != Vector3.Zero)
        {
            var y = _netTarget.Y == 0 ? _terrain.HeightAt(_netTarget.X, _netTarget.Z) + 0.5f : _netTarget.Y;
            GlobalPosition = new Vector3(_netTarget.X, y, _netTarget.Z);
            Rotation = new Vector3(0, -_netYaw, 0);
            _placed = true;
        }
        if (LocalDriver)
        {
            float throttle = (Input.IsKeyPressed(Key.W) ? 1 : 0) - (Input.IsKeyPressed(Key.S) ? 1 : 0);
            float steer = (Input.IsKeyPressed(Key.A) ? 1 : 0) - (Input.IsKeyPressed(Key.D) ? 1 : 0);
            if (BotDrive) { throttle = BotThrottle; steer = BotSteer; }
            if (throttle > 0) Speed = Mathf.MoveToward(Speed, MaxFwd, (Speed < 0 ? Brake : Accel) * dt);
            else if (throttle < 0) Speed = Mathf.MoveToward(Speed, -MaxBack, (Speed > 0 ? Brake : Accel) * dt);
            else Speed = Mathf.MoveToward(Speed, 0, 3f * dt);
            if (Input.IsKeyPressed(Key.Space)) Speed = Mathf.MoveToward(Speed, 0, Brake * 2 * dt);
            var turn = steer * TurnRate * Mathf.Clamp(Math.Abs(Speed) / 5f, 0.35f, 1f) * (Speed < -0.1f ? -1 : 1);
            RotateY(turn * dt);
            var fwd = -Transform.Basis.Z;
            var v = Velocity;
            var next = GlobalPosition + fwd * Speed * dt * 4;
            // rivers stop the vehicle at the bank; one that ended up in the water anyway can wade out slowly
            var dry = _terrain.Drivable(GlobalPosition.X, GlobalPosition.Z);
            if (dry && !_terrain.Drivable(next.X, next.Z)) Speed = 0;
            if (!dry) Speed = Mathf.Clamp(Speed, -4, 4);
            v.X = fwd.X * Speed;
            v.Z = fwd.Z * Speed;
            v.Y = IsOnFloor() ? -1 : v.Y - Gravity * dt;
            Velocity = v;
            MoveAndSlide();
            var ground = _terrain.HeightAt(GlobalPosition.X, GlobalPosition.Z);
            if (GlobalPosition.Y < ground - 0.5f) GlobalPosition = GlobalPosition with { Y = ground + 0.2f };
        }
        else if (_placed)
        {
            var y = _netTarget.Y == 0 ? _terrain.HeightAt(_netTarget.X, _netTarget.Z) : _netTarget.Y;
            var target = new Vector3(_netTarget.X, y, _netTarget.Z);
            GlobalPosition = GlobalPosition.DistanceTo(target) > 30 ? target : GlobalPosition.Lerp(target, 0.2f);
            Rotation = new Vector3(0, Mathf.LerpAngle(Rotation.Y, -_netYaw, 0.2f), 0);
            Speed = 0;
        }
        // hull follows the ground slope (visual only)
        var p = GlobalPosition;
        var f = -Transform.Basis.Z;
        var r = Transform.Basis.X;
        var hf = _terrain.HeightAt(p.X + f.X * 3, p.Z + f.Z * 3) - _terrain.HeightAt(p.X - f.X * 3, p.Z - f.Z * 3);
        var hr = _terrain.HeightAt(p.X + r.X * 1.6f, p.Z + r.Z * 1.6f) - _terrain.HeightAt(p.X - r.X * 1.6f, p.Z - r.Z * 1.6f);
        Hull.Rotation = new Vector3(Mathf.Atan2(hf, 6), 0, -Mathf.Atan2(hr, 3.2f));
        Turret.Rotation = new Vector3(0, TurretYaw, 0);
        Gun.Rotation = new Vector3(TurretPitch, 0, 0);
        ChaseCam.Rotation = new Vector3(-0.32f, 0, 0);
        ChaseCam.Position = new Vector3(Mathf.Sin(_chaseYaw) * 13f, 6.5f, Mathf.Cos(_chaseYaw) * 13f);
        ChaseCam.Rotation = new Vector3(-0.32f, _chaseYaw, 0);
    }

    /// <summary>Where the gun points: muzzle position and direction.</summary>
    public (Vector3 From, Vector3 Dir) Muzzle()
    {
        var t = Gun.GlobalTransform;
        return (t.Origin + -t.Basis.Z * 2.6f, -t.Basis.Z);
    }
}
