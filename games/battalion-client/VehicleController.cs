using Godot;
using Battalion.Logic;

namespace Battalion;

/// <summary>
/// The players' IFV (a Bradley-type programmer-art box): Godot physics and visuals only. When this client drives, the
/// client's Ripple program gives the speed and heading (<see cref="VehicleCmd"/>) and this moves the body with collisions;
/// when it is the gunner, the program gives the turret angles. Otherwise the vehicle follows the server.
/// </summary>
public partial class VehicleController : CharacterBody3D
{
    public int UnitId = -1;
    public Node3D Hull, Turret, Gun;
    public Camera3D ChaseCam, GunnerCam;
    public bool LocalDriver, LocalGunner;
    public float Speed, TurretYaw, TurretPitch;
    private float _driveYaw, _chaseYaw;
    private Terrain _terrain;
    private Vector3 _netTarget;
    private float _netYaw;
    private bool _placed;
    private StandardMaterial3D _paint;
    private static readonly Color Olive = new(0.36f, 0.42f, 0.3f), Burnt = new(0.08f, 0.07f, 0.06f);
    public bool Down;
    private const float Gravity = 9.8f;

    public void Init(Terrain terrain)
    {
        _terrain = terrain;
        AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(3.3f, 2.0f, 6.4f) }, Position = new Vector3(0, 1.25f, 0) });
        Hull = new Node3D();
        AddChild(Hull);
        StandardMaterial3D mat = _paint = new StandardMaterial3D { AlbedoColor = Olive, Roughness = 0.8f };
        StandardMaterial3D dark = new StandardMaterial3D { AlbedoColor = new Color(0.12f, 0.12f, 0.12f) };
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
        // the gunner's sight sits just past the muzzle, so the barrel does not fill the view
        GunnerCam = new Camera3D { Position = new Vector3(0, 0.3f, -2.7f), Fov = 55, Near = 0.05f, Far = 6000 };
        Gun.AddChild(GunnerCam);
        FloorMaxAngle = Mathf.DegToRad(40);
    }

    /// <summary>Godot's rotation about Y.</summary>
    public float Yaw => Rotation.Y;

    /// <summary>This frame's command from the program.</summary>
    public void Command(VehicleCmd cmd, float chaseYaw)
    {
        LocalDriver = cmd.Drive;
        LocalGunner = cmd.Gun;
        Speed = cmd.Speed;
        _driveYaw = cmd.Yaw;
        _chaseYaw = chaseYaw;
        if (cmd.Gun) { TurretYaw = cmd.TurretYaw; TurretPitch = cmd.TurretPitch; }
    }

    /// <summary>The server's view (used unless this client drives / aims).</summary>
    public void SetNet(VehicleView v)
    {
        _netTarget = new Vector3(v.X, v.Y, v.Z);
        _netYaw = v.Yaw;
        Down = v.Down;
        _paint.AlbedoColor = v.Down ? Burnt : Olive;
        if (!LocalGunner) { TurretYaw = v.TurretYaw; TurretPitch = v.TurretPitch; }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_terrain?.Map == null) return;
        float dt = (float)delta;
        if (!_placed && _netTarget != Vector3.Zero)
        {
            float y = _netTarget.Y == 0 ? _terrain.HeightAt(_netTarget.X, _netTarget.Z) + 0.5f : _netTarget.Y;
            GlobalPosition = new Vector3(_netTarget.X, y, _netTarget.Z);
            Rotation = new Vector3(0, -_netYaw, 0);
            _placed = true;
        }
        if (LocalDriver)
        {
            Rotation = new Vector3(0, _driveYaw, 0);
            Vector3 fwd = -Transform.Basis.Z;
            Vector3 v = Velocity;
            v.X = fwd.X * Speed;
            v.Z = fwd.Z * Speed;
            v.Y = IsOnFloor() ? -1 : v.Y - Gravity * dt;
            Velocity = v;
            MoveAndSlide();
            float ground = _terrain.HeightAt(GlobalPosition.X, GlobalPosition.Z);
            if (GlobalPosition.Y < ground - 0.5f) GlobalPosition = GlobalPosition with { Y = ground + 0.2f };
        }
        else if (_placed)
        {
            float y = _netTarget.Y == 0 ? _terrain.HeightAt(_netTarget.X, _netTarget.Z) : _netTarget.Y;
            Vector3 target = new Vector3(_netTarget.X, y, _netTarget.Z);
            GlobalPosition = GlobalPosition.DistanceTo(target) > 30 ? target : GlobalPosition.Lerp(target, 0.2f);
            Rotation = new Vector3(0, Mathf.LerpAngle(Rotation.Y, -_netYaw, 0.2f), 0);
            Velocity = Vector3.Zero;
        }
        // hull follows the ground slope (visual only)
        Vector3 p = GlobalPosition;
        Vector3 f = -Transform.Basis.Z;
        Vector3 r = Transform.Basis.X;
        float hf = _terrain.HeightAt(p.X + f.X * 3, p.Z + f.Z * 3) - _terrain.HeightAt(p.X - f.X * 3, p.Z - f.Z * 3);
        float hr = _terrain.HeightAt(p.X + r.X * 1.6f, p.Z + r.Z * 1.6f) - _terrain.HeightAt(p.X - r.X * 1.6f, p.Z - r.Z * 1.6f);
        Hull.Rotation = new Vector3(Mathf.Atan2(hf, 6), 0, -Mathf.Atan2(hr, 3.2f));
        Turret.Rotation = new Vector3(0, TurretYaw, 0);
        Gun.Rotation = new Vector3(TurretPitch, 0, 0);
        ChaseCam.Position = new Vector3(Mathf.Sin(_chaseYaw) * 13f, 6.5f, Mathf.Cos(_chaseYaw) * 13f);
        ChaseCam.Rotation = new Vector3(-0.32f, _chaseYaw, 0);
    }

    /// <summary>Where the gun points: muzzle position and direction.</summary>
    public (Vector3 From, Vector3 Dir) Muzzle()
    {
        Transform3D t = Gun.GlobalTransform;
        return (t.Origin + -t.Basis.Z * 2.6f, -t.Basis.Z);
    }
}
