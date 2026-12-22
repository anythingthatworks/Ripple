using System.Collections.Generic;
using Godot;
using Battalion.Logic;

namespace Battalion;

/// <summary>
/// The players' dropship, the Heron: a hover transport carried by a ducted fan at each wingtip, with a cockpit in the nose,
/// an open bay with a wide door on each side, a door gun at each door and four benches at the back.
/// The pilot's client flies it (the program decides how it moves: <see cref="CraftCmd"/>); every other client sees it glide
/// to where the server last put it. Its hull is solid in the world (an AnimatableBody3D on layer 1), so people on the
/// ground walk around it and climb in at a door.
/// Bodies aboard do not ride that moving hull. They walk on a still copy of its inside (<see cref="ProxyOrigin"/>, far
/// outside the map, on its own collision layer), and their camera (<see cref="AboardCam"/>) is that copy's view carried
/// onto the hull wherever it is now, so walking about inside works however fast it flies or hard it banks.
/// Its frame: -Z the nose, Y up from the ground under its middle; the floor's top is 0.6 m up.
/// </summary>
public partial class CraftController : Node3D
{
    /// <summary>Where the still copy of the inside is (the copy's frame origin).</summary>
    public static readonly Vector3 ProxyOrigin = new(-20000, 600, -20000);
    /// <summary>The collision layer of the copy: only bodies aboard collide with it.</summary>
    public const uint ProxyLayer = 8;

    public Camera3D ChaseCam, GunCamL, GunCamR, ChinCam, AboardCam;
    /// <summary>How it moves (m/s, the world), and how high its middle is above the ground under it.</summary>
    public Vector3 Velocity;
    public float Agl;
    /// <summary>This client flies it (the program says so every frame).</summary>
    public bool LocalPilot;
    public int UnitId = -1;
    /// <summary>The camera of the body aboard (on the copy), carried onto the hull every frame; null when nobody here is aboard.</summary>
    public Camera3D Rider;
    public Rid ShellRid => _shell.GetRid();

    private Terrain _terrain;
    private AnimatableBody3D _shell;
    private StaticBody3D _proxy;
    private Node3D _gunL, _gunR, _barrelL, _barrelR, _muzzleL, _muzzleR, _chin, _chinBarrel, _chinMuzzle;
    private readonly List<Node3D> _ducts = new();
    private readonly List<Node3D> _rotors = new();
    private CraftCmd _cmd = new(false, System.Numerics.Vector3.Zero, 0, 0, 0, 0, 0, 0);
    private CraftView _net;
    private bool _seen;
    private float _spin;

    /// <summary>The solid parts of the hull (centre, size, look: 0 hull, 1 floor, 2 glass), in its frame.</summary>
    private static readonly (Vector3 C, Vector3 S, int Look)[] Solid =
    {
        (new Vector3(0, 0.45f, 0.5f), new Vector3(4.9f, 0.3f, 8.2f), 1),          // bay floor: z -3.6 .. 4.6
        (new Vector3(0, 0.45f, -5.4f), new Vector3(3.2f, 0.3f, 3.6f), 1),         // cockpit floor: z -7.2 .. -3.6
        (new Vector3(-2.375f, 2.0f, -3.1f), new Vector3(0.15f, 2.8f, 1.0f), 0),   // left wall ahead of the door
        (new Vector3(-2.375f, 2.0f, 3.5f), new Vector3(0.15f, 2.8f, 2.2f), 0),    // left wall behind the door
        (new Vector3(2.375f, 2.0f, -3.1f), new Vector3(0.15f, 2.8f, 1.0f), 0),
        (new Vector3(2.375f, 2.0f, 3.5f), new Vector3(0.15f, 2.8f, 2.2f), 0),
        (new Vector3(0, 2.0f, 4.525f), new Vector3(4.9f, 2.8f, 0.15f), 0),        // rear wall
        (new Vector3(-1.95f, 2.0f, -3.6f), new Vector3(0.85f, 2.8f, 0.15f), 0),   // bulkhead either side of the cockpit's opening
        (new Vector3(1.95f, 2.0f, -3.6f), new Vector3(0.85f, 2.8f, 0.15f), 0),
        (new Vector3(-1.6f, 1.9f, -5.4f), new Vector3(0.15f, 2.6f, 3.6f), 0),     // cockpit sides
        (new Vector3(1.6f, 1.9f, -5.4f), new Vector3(0.15f, 2.6f, 3.6f), 0),
        (new Vector3(0, 1.9f, -7.2f), new Vector3(3.2f, 2.6f, 0.15f), 2),         // windscreen
        (new Vector3(0, 3.55f, 0.5f), new Vector3(4.9f, 0.3f, 8.2f), 0),          // bay roof: 2.8 m of headroom
        (new Vector3(0, 3.35f, -5.4f), new Vector3(3.2f, 0.3f, 3.6f), 0),         // cockpit roof
    };

    /// <summary>Where a body is held at a station (the program's StationSpot): the cockpit (3) and the door guns (4, 5).</summary>
    public static Vector3 Station(int seat) => seat switch
    {
        3 => new Vector3(0, 0.6f, -5.4f),
        4 => new Vector3(-1.75f, 0.6f, -1.9f),
        5 => new Vector3(1.75f, 0.6f, -1.9f),
        8 => new Vector3(0.95f, 0.6f, -5.4f),
        _ => Vector3.Zero,
    };

    /// <summary>Only the look of it (the escort): nothing collides with it, nobody boards it; whoever owns it places it, and its chin gun turns to GhostAim (zero: ahead).</summary>
    public bool Ghost;
    public Vector3 GhostAim;

    public void Init(Terrain terrain, bool ghost = false, string name = "HERON 07")
    {
        _terrain = terrain;
        Ghost = ghost;
        Visible = false;
        StandardMaterial3D hull = new StandardMaterial3D { AlbedoColor = new Color(0.36f, 0.4f, 0.35f), Roughness = 0.7f, Metallic = 0.25f };
        StandardMaterial3D dark = new StandardMaterial3D { AlbedoColor = new Color(0.14f, 0.15f, 0.15f), Roughness = 0.6f, Metallic = 0.4f };
        StandardMaterial3D floor = new StandardMaterial3D { AlbedoColor = new Color(0.22f, 0.23f, 0.22f), Roughness = 0.95f };
        StandardMaterial3D glass = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.45f, 0.65f, 0.8f, 0.28f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Roughness = 0.05f, Metallic = 0.5f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        StandardMaterial3D stripe = new StandardMaterial3D { AlbedoColor = new Color(0.85f, 0.62f, 0.12f), Roughness = 0.6f };
        StandardMaterial3D seat = new StandardMaterial3D { AlbedoColor = new Color(0.3f, 0.22f, 0.15f), Roughness = 0.9f };

        _shell = new AnimatableBody3D { CollisionLayer = 1 | Terrain.WallLayer, CollisionMask = 0, SyncToPhysics = false };
        AddChild(_shell);
        _proxy = new StaticBody3D { CollisionLayer = ProxyLayer, CollisionMask = 0, TopLevel = true };
        AddChild(_proxy);
        _proxy.GlobalTransform = new Transform3D(Basis.Identity, ProxyOrigin);
        foreach ((Vector3 c, Vector3 s, int look) in Solid)
        {
            Box(this, c, s, look == 1 ? floor : look == 2 ? glass : hull);
            if (ghost) continue;
            _shell.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = s }, Position = c });
            _proxy.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = s }, Position = c });
        }

        // outside: the nose under the windscreen, the spine, the wing and its fans, the tail, the skids
        Box(this, new Vector3(0, 0.95f, -7.75f), new Vector3(3.0f, 1.0f, 1.0f), hull);
        Box(this, new Vector3(0, 0.95f, -8.35f), new Vector3(2.2f, 0.7f, 0.4f), dark);
        Box(this, new Vector3(0, 3.35f, -7.45f), new Vector3(3.2f, 0.25f, 0.5f), hull, new Vector3(-0.4f, 0, 0));
        Box(this, new Vector3(0, 4.05f, 1.5f), new Vector3(2.4f, 0.7f, 5.0f), hull);
        Box(this, new Vector3(0, 4.45f, 0.3f), new Vector3(1.0f, 0.35f, 1.6f), dark);
        Box(this, new Vector3(0, 3.9f, -0.6f), new Vector3(10.8f, 0.22f, 2.2f), hull); // the wing, out to the ducts
        Box(this, new Vector3(0, 3.65f, 4.9f), new Vector3(4.6f, 0.5f, 0.6f), hull);
        for (int side = -1; side <= 1; side += 2)
        {
            Node3D duct = new Node3D { Position = new Vector3(side * 8.0f, 3.9f, -0.6f), Scale = new Vector3(2, 1.25f, 2) }; // big fans, out past the wing tips
            AddChild(duct);
            duct.AddChild(new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = 1.2f, OuterRadius = 1.5f, Rings = 24, RingSegments = 8 }, Scale = new Vector3(1, 2.4f, 1), MaterialOverride = hull });
            duct.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.22f, BottomRadius = 0.28f, Height = 0.6f }, MaterialOverride = dark });
            Box(duct, new Vector3(0, 0, 0), new Vector3(2.5f, 0.06f, 0.12f), dark); // struts holding the hub
            Node3D rotor = new Node3D { Position = new Vector3(0, 0.05f, 0) };
            duct.AddChild(rotor);
            for (int b = 0; b < 5; b++)
                Box(rotor, Vector3.Zero, new Vector3(1.15f, 0.03f, 0.22f), dark, new Vector3(0.25f, b * Mathf.Tau / 5, 0), new Vector3(0.6f, 0, 0).Rotated(Vector3.Up, b * Mathf.Tau / 5));
            _rotors.Add(rotor);
            _ducts.Add(duct);
            Box(this, new Vector3(side * 5.0f, 3.9f, -0.6f), new Vector3(0.35f, 0.24f, 2.25f), stripe); // a band where the wing meets the duct
            Box(this, new Vector3(side * 2.45f, 1.7f, -3.1f), new Vector3(0.04f, 0.25f, 1.0f), stripe);
            Box(this, new Vector3(side * 2.45f, 1.7f, 3.5f), new Vector3(0.04f, 0.25f, 2.2f), stripe);
            Box(this, new Vector3(side * 1.9f, 0.08f, -1.0f), new Vector3(0.16f, 0.16f, 8.5f), dark);    // skid
            Box(this, new Vector3(side * 1.9f, 0.3f, -4.0f), new Vector3(0.12f, 0.45f, 0.12f), dark);
            Box(this, new Vector3(side * 1.9f, 0.3f, 2.0f), new Vector3(0.12f, 0.45f, 0.12f), dark);
            Box(this, new Vector3(side * 0.9f, 4.3f, 10.3f), new Vector3(0.14f, 2.0f, 1.5f), hull, new Vector3(0, 0, side * -0.25f)); // canted fins
        }
        Box(this, new Vector3(0, 3.3f, 7.7f), new Vector3(1.0f, 0.9f, 6.5f), hull); // tail boom
        Box(this, new Vector3(0, 3.4f, 10.4f), new Vector3(3.4f, 0.12f, 1.1f), hull);
        AddChild(new Label3D { Text = name, Position = new Vector3(0.52f, 3.3f, 8.5f), Rotation = new Vector3(0, Mathf.Pi / 2, 0), FontSize = 64, PixelSize = 0.006f, Modulate = new Color(0.9f, 0.9f, 0.85f) });
        AddChild(new Label3D { Text = name, Position = new Vector3(-0.52f, 3.3f, 8.5f), Rotation = new Vector3(0, -Mathf.Pi / 2, 0), FontSize = 64, PixelSize = 0.006f, Modulate = new Color(0.9f, 0.9f, 0.85f) });

        // inside: the pilot's seat and console, the benches, rails to hold on to, a light
        Box(this, new Vector3(0, 0.85f, -5.2f), new Vector3(0.7f, 0.5f, 0.6f), seat);
        Box(this, new Vector3(0, 1.45f, -4.85f), new Vector3(0.7f, 1.0f, 0.12f), seat);
        Box(this, new Vector3(0.95f, 0.85f, -5.2f), new Vector3(0.6f, 0.5f, 0.6f), seat); // the chin gunner's, beside the pilot
        Box(this, new Vector3(0.95f, 1.45f, -4.85f), new Vector3(0.6f, 1.0f, 0.12f), seat);
        Box(this, new Vector3(0, 1.05f, -6.75f), new Vector3(2.6f, 0.9f, 0.6f), dark);
        AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(1.6f, 0.02f, 0.35f) }, Position = new Vector3(0, 1.52f, -6.7f), Rotation = new Vector3(0.5f, 0, 0),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.1f, 0.3f, 0.2f), EmissionEnabled = true, Emission = new Color(0.15f, 0.6f, 0.35f), EmissionEnergyMultiplier = 0.6f } });
        for (int side = -1; side <= 1; side += 2)
        {
            Box(this, new Vector3(side * 2.0f, 0.82f, 3.5f), new Vector3(0.45f, 0.44f, 2.0f), seat);
            Box(this, new Vector3(side * 2.22f, 1.5f, 3.5f), new Vector3(0.1f, 0.6f, 2.0f), seat);
            Box(this, new Vector3(side * 0.8f, 3.25f, 0.5f), new Vector3(0.05f, 0.05f, 7.6f), dark);
        }
        AddChild(new OmniLight3D { Position = new Vector3(0, 3.1f, 0.5f), LightColor = new Color(1f, 0.85f, 0.65f), LightEnergy = 0.8f, OmniRange = 7 });
        AddChild(new OmniLight3D { Position = new Vector3(0, 2.6f, -6.0f), LightColor = new Color(0.5f, 0.9f, 0.7f), LightEnergy = 0.4f, OmniRange = 3 });

        // the door guns: a post at the front edge of each door, the gun on top turning out of the door
        (_gunL, _barrelL, _muzzleL, GunCamL) = DoorGun(-1, dark, hull);
        (_gunR, _barrelR, _muzzleR, GunCamR) = DoorGun(1, dark, hull);

        // the chin turret under the nose: twin barrels that turn with the chin gunner's aim, the gunner's sight on them
        _chin = new Node3D { Position = new Vector3(0, 0.3f, -7.9f) }; // under the nose
        AddChild(_chin);
        Box(_chin, new Vector3(0, -0.1f, 0), new Vector3(0.65f, 0.35f, 0.65f), dark);
        _chinBarrel = new Node3D { Position = new Vector3(0, -0.2f, 0) };
        _chin.AddChild(_chinBarrel);
        Box(_chinBarrel, new Vector3(0, 0, -0.25f), new Vector3(0.42f, 0.22f, 0.5f), dark);
        for (int b = -1; b <= 1; b += 2)
            _chinBarrel.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.045f, BottomRadius = 0.06f, Height = 1.3f }, Position = new Vector3(b * 0.13f, 0, -1.1f), Rotation = new Vector3(Mathf.Pi / 2, 0, 0), MaterialOverride = dark });
        _chinMuzzle = new Node3D { Position = new Vector3(0, 0, -1.8f) };
        _chinBarrel.AddChild(_chinMuzzle);
        ChinCam = new Camera3D { Position = new Vector3(0, 0.32f, -0.35f), Fov = 55, Near = 0.05f, Far = 6000 };
        _chinBarrel.AddChild(ChinCam);

        ChaseCam = new Camera3D { Fov = 70, Far = 9000, TopLevel = true };
        AddChild(ChaseCam);
        AboardCam = new Camera3D { Fov = 75, Near = 0.05f, Far = 6000, TopLevel = true };
        AddChild(AboardCam);
    }

    private (Node3D Yaw, Node3D Pitch, Node3D Muzzle, Camera3D Cam) DoorGun(int side, Material dark, Material hull)
    {
        Vector3 at = new Vector3(side * 2.55f, 1.85f, -1.9f);
        Box(this, new Vector3(side * 2.5f, 1.2f, -1.9f), new Vector3(0.1f, 1.25f, 0.1f), dark);
        Node3D yaw = new Node3D { Position = at, Rotation = new Vector3(0, side < 0 ? Mathf.Pi / 2 : -Mathf.Pi / 2, 0) };
        AddChild(yaw);
        Node3D pitch = new Node3D();
        yaw.AddChild(pitch);
        Box(pitch, new Vector3(0, 0, -0.1f), new Vector3(0.2f, 0.22f, 0.7f), dark);
        Box(pitch, new Vector3(0.18f, -0.05f, 0), new Vector3(0.14f, 0.2f, 0.3f), hull); // ammunition box
        pitch.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.035f, BottomRadius = 0.045f, Height = 1.1f }, Position = new Vector3(0, 0.02f, -0.95f), Rotation = new Vector3(Mathf.Pi / 2, 0, 0), MaterialOverride = dark });
        Box(pitch, new Vector3(0, 0.02f, 0.35f), new Vector3(0.12f, 0.1f, 0.2f), dark); // grips
        Node3D muzzle = new Node3D { Position = new Vector3(0, 0.02f, -1.55f) };
        pitch.AddChild(muzzle);
        Camera3D cam = new Camera3D { Position = new Vector3(0, 0.48f, 0.9f), Fov = 55, Near = 0.05f, Far = 6000 };
        pitch.AddChild(cam);
        return (yaw, pitch, muzzle, cam);
    }

    private static MeshInstance3D Box(Node3D parent, Vector3 c, Vector3 s, Material m, Vector3 rot = default, Vector3 offset = default)
    {
        MeshInstance3D box = new MeshInstance3D { Mesh = new BoxMesh { Size = s }, Position = c + offset, Rotation = rot, MaterialOverride = m };
        parent.AddChild(box);
        return box;
    }

    /// <summary>This frame's command from the program.</summary>
    public void Command(CraftCmd cmd)
    {
        _cmd = cmd;
        LocalPilot = cmd.Fly && Visible;
    }

    /// <summary>What the server last said about it (null: there is none).</summary>
    public void SetNet(CraftView v)
    {
        _net = v;
        if (v == null) { Visible = false; _shell.ProcessMode = ProcessModeEnum.Disabled; return; }
        UnitId = v.Id;
        if (!_seen)
        {
            _seen = true;
            Visible = true;
            _shell.ProcessMode = ProcessModeEnum.Inherit;
            GlobalPosition = v.Position;
            Rotation = new Vector3(v.Pitch, v.Yaw, v.Roll);
        }
    }

    /// <summary>The ground under it: the highest of the ground under its middle and the ends of its skids.</summary>
    private float GroundUnder(Vector3 p, float yaw)
    {
        float best = _terrain.HeightAt(p.X, p.Z);
        foreach (Vector3 o in new[] { new Vector3(1.9f, 0, -5f), new Vector3(-1.9f, 0, -5f), new Vector3(1.9f, 0, 3f), new Vector3(-1.9f, 0, 3f) })
        {
            Vector3 q = p + o.Rotated(Vector3.Up, yaw);
            best = Mathf.Max(best, _terrain.HeightAt(q.X, q.Z));
        }
        return best;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!LocalPilot || _terrain?.Map == null) return;
        float dt = (float)delta;
        Vector3 v = new Vector3(_cmd.Velocity.X, _cmd.Velocity.Y, _cmd.Velocity.Z);
        Vector3 p = GlobalPosition + v * dt;
        p.X = Mathf.Clamp(p.X, 0, _terrain.Width);
        p.Z = Mathf.Clamp(p.Z, 0, _terrain.Depth);
        float ground = GroundUnder(p, _cmd.Yaw);
        if (p.Y < ground)
        {
            p.Y = ground;
            v.Y = Mathf.Max(0, v.Y);
        }
        p.Y = Mathf.Min(p.Y, ground + 600);
        Velocity = (p - GlobalPosition) / dt;
        GlobalPosition = p;
        Rotation = new Vector3(_cmd.Pitch, _cmd.Yaw, _cmd.Roll);
        Agl = p.Y - ground;
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        float dt = (float)delta;
        if (Ghost)
        {
            // the escort: fans spinning, tilted with speed; the chin gun on what it fires at
            _spin += dt * 40;
            float fwdSpeed = Velocity.Dot(-GlobalBasis.Z);
            foreach (Node3D r in _rotors) r.Rotation = new Vector3(0, _spin, 0);
            foreach (Node3D d in _ducts) d.Rotation = new Vector3(-Mathf.Clamp(fwdSpeed / 60, -0.3f, 1) * 0.5f, 0, 0);
            Vector3 l = GhostAim == Vector3.Zero ? new Vector3(0, -0.15f, -1) : ToLocal(GhostAim) - _chin.Position;
            _chin.Rotation = new Vector3(0, Mathf.Clamp(Mathf.Atan2(-l.X, -l.Z), -1.9f, 1.9f), 0);
            _chinBarrel.Rotation = new Vector3(Mathf.Clamp(Mathf.Atan2(l.Y, new Vector2(l.X, l.Z).Length()), -1.3f, 0.2f), 0, 0);
            return;
        }
        // flown here it moves in physics steps, drawn smoothly between them; otherwise it moves every frame
        PhysicsInterpolationModeEnum mode = LocalPilot ? PhysicsInterpolationModeEnum.On : PhysicsInterpolationModeEnum.Off;
        if (PhysicsInterpolationMode != mode) { PhysicsInterpolationMode = mode; ResetPhysicsInterpolation(); }
        if (!LocalPilot && _net != null)
        {
            // where the server last put it, carried on along its velocity for as long ago as that was (at most a quarter second)
            float age = Mathf.Min((Time.GetTicksMsec() - _net.At) / 1000f, 0.25f);
            Vector3 target = _net.Position + _net.Velocity * age;
            float a = 1 - Mathf.Exp(-12 * dt);
            GlobalPosition = GlobalPosition.DistanceTo(target) > 40 ? target : GlobalPosition.Lerp(target, a);
            Rotation = new Vector3(Mathf.LerpAngle(Rotation.X, _net.Pitch, a), Mathf.LerpAngle(Rotation.Y, _net.Yaw, a), Mathf.LerpAngle(Rotation.Z, _net.Roll, a));
            Velocity = _net.Velocity;
            if (_terrain?.Map != null) Agl = GlobalPosition.Y - GroundUnder(GlobalPosition, Rotation.Y);
        }

        // the door guns: this client's own aim at once, the others' as the server has them
        float lYaw = _cmd.Seat == 4 ? _cmd.GunYaw : _net?.GunLYaw ?? 0, lPitch = _cmd.Seat == 4 ? _cmd.GunPitch : _net?.GunLPitch ?? 0;
        float rYaw = _cmd.Seat == 5 ? _cmd.GunYaw : _net?.GunRYaw ?? 0, rPitch = _cmd.Seat == 5 ? _cmd.GunPitch : _net?.GunRPitch ?? 0;
        _gunL.Rotation = new Vector3(0, Mathf.Pi / 2 + lYaw, 0);
        _barrelL.Rotation = new Vector3(lPitch, 0, 0);
        _gunR.Rotation = new Vector3(0, -Mathf.Pi / 2 + rYaw, 0);
        _barrelR.Rotation = new Vector3(rPitch, 0, 0);
        float cYaw = _cmd.Seat == 8 ? _cmd.GunYaw : _net?.ChinYaw ?? 0, cPitch = _cmd.Seat == 8 ? _cmd.GunPitch : _net?.ChinPitch ?? -0.15f;
        _chin.Rotation = new Vector3(0, cYaw, 0);
        _chinBarrel.Rotation = new Vector3(cPitch, 0, 0);

        // the fans spin up in flight and tilt forward with speed
        bool flying = Agl > 0.1f || Velocity.LengthSquared() > 0.5f || (_net != null && _net.Pilot >= 0);
        _spin += dt * (flying ? 40 : 6);
        float ahead = Velocity.Dot(-GlobalBasis.Z);
        foreach (Node3D r in _rotors) r.Rotation = new Vector3(0, _spin, 0);
        foreach (Node3D d in _ducts) d.Rotation = new Vector3(-Mathf.Clamp(ahead / 60, -0.3f, 1) * 0.5f, 0, 0);

        // the pilot's chase view: it looks the way he aims (the heading, and his own pitch up or down), from behind the gunship along that line and
        // 7 m above it, so the hull always sits under the crosshair, never on it
        float yaw = Rotation.Y, vp = _cmd.ViewPitch;
        Vector3 dir = new Vector3(-Mathf.Sin(yaw) * Mathf.Cos(vp), Mathf.Sin(vp), -Mathf.Cos(yaw) * Mathf.Cos(vp));
        Vector3 want = GlobalPosition + new Vector3(0, 3, 0) - dir * 24 + new Vector3(0, 7, 0);
        ChaseCam.GlobalPosition = ChaseCam.GlobalPosition.DistanceTo(want) > 60 ? want : ChaseCam.GlobalPosition.Lerp(want, 1 - Mathf.Exp(-14 * dt));
        ChaseCam.LookAt(ChaseCam.GlobalPosition + dir, Vector3.Up);

        // the view of the body aboard: its camera on the still copy, carried onto the hull
        if (Rider != null)
            AboardCam.GlobalTransform = GlobalTransform * new Transform3D(Basis.Identity, -ProxyOrigin) * Rider.GlobalTransform;
    }

    /// <summary>A gun's muzzle and the way it points: the left door gun (seat 4), the right one (seat 5) or the chin gun (seat 8).</summary>
    public (Vector3 From, Vector3 Dir) Muzzle(int seat)
    {
        Node3D m = seat == 5 ? _muzzleR : seat == 8 ? _chinMuzzle : _muzzleL;
        return (m.GlobalPosition, -m.GlobalBasis.Z);
    }
}
