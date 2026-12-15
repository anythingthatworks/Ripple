using Godot;
using Battalion.Logic;

namespace Battalion;

/// <summary>
/// The local player's body: Godot physics only. The client's Ripple program decides how it should move and where it looks
/// (<see cref="PlayerCmd"/>); this applies that with gravity and collisions, and reports where it ended up.
/// </summary>
public partial class PlayerController : CharacterBody3D
{
    public Camera3D Camera;
    /// <summary>Held where the host puts it (a station aboard the dropship): no gravity, no moving.</summary>
    public bool Pinned;
    private PlayerCmd _cmd = new(System.Numerics.Vector3.Zero, false, 0, 0, false, 1, 0, false, System.Numerics.Vector3.Zero);
    private Node3D _gun, _finder, _tube;
    private const float JumpSpeed = 4.8f, Gravity = 9.8f;

    public override void _Ready()
    {
        AddChild(new CollisionShape3D { Shape = new CapsuleShape3D { Radius = 0.35f, Height = 1.8f }, Position = new Vector3(0, 0.9f, 0) });
        Camera = new Camera3D { Position = new Vector3(0, 1.62f, 0), Fov = 75, Near = 0.05f, Far = 6000 };
        AddChild(Camera);
        // the rifle, seen in first person
        StandardMaterial3D metal = new StandardMaterial3D { AlbedoColor = new Color(0.16f, 0.16f, 0.15f), Roughness = 0.6f };
        Node3D gun = new Node3D { Position = new Vector3(0.17f, -0.17f, -0.5f), Rotation = new Vector3(0.02f, 0.05f, 0), Scale = new Vector3(0.75f, 0.75f, 0.75f) };
        gun.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.045f, 0.075f, 0.36f) }, MaterialOverride = metal });
        gun.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.018f, 0.018f, 0.3f) }, Position = new Vector3(0, 0.01f, -0.32f), MaterialOverride = metal });
        gun.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.03f, 0.11f, 0.05f) }, Position = new Vector3(0, -0.08f, -0.06f), Rotation = new Vector3(0.25f, 0, 0), MaterialOverride = metal });
        Camera.AddChild(gun);
        _gun = gun;
        // the laser rangefinder (key 2): a pair of boxy lenses held up in both hands
        StandardMaterial3D olive = new StandardMaterial3D { AlbedoColor = new Color(0.22f, 0.25f, 0.17f), Roughness = 0.8f };
        StandardMaterial3D glass = new StandardMaterial3D { AlbedoColor = new Color(0.05f, 0.06f, 0.1f), Metallic = 0.6f, Roughness = 0.15f };
        Node3D finder = new Node3D { Position = new Vector3(0.14f, -0.2f, -0.42f), Rotation = new Vector3(0.1f, 0.12f, 0), Scale = new Vector3(0.6f, 0.6f, 0.6f), Visible = false };
        finder.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.16f, 0.07f, 0.12f) }, MaterialOverride = olive });
        finder.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.026f, BottomRadius = 0.026f, Height = 0.03f }, Position = new Vector3(-0.04f, 0, -0.07f), Rotation = new Vector3(Mathf.Pi / 2, 0, 0), MaterialOverride = glass });
        finder.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.026f, BottomRadius = 0.026f, Height = 0.03f }, Position = new Vector3(0.04f, 0, -0.07f), Rotation = new Vector3(Mathf.Pi / 2, 0, 0), MaterialOverride = glass });
        finder.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.03f, 0.02f, 0.02f) }, Position = new Vector3(0.05f, 0.045f, 0.02f), MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.8f, 0.1f, 0.05f), EmissionEnabled = true, Emission = new Color(0.8f, 0.05f, 0.02f) } });
        Camera.AddChild(finder);
        _finder = finder;
        // the anti-tank man's launcher (key 3): a fat olive tube on the shoulder
        Node3D tube = new Node3D { Position = new Vector3(0.2f, -0.12f, -0.35f), Visible = false };
        tube.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.05f, Height = 0.9f }, Rotation = new Vector3(Mathf.Pi / 2, 0, 0), MaterialOverride = olive });
        tube.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.03f, 0.12f, 0.05f) }, Position = new Vector3(0, -0.09f, 0.05f), MaterialOverride = metal });
        Camera.AddChild(tube);
        _tube = tube;
        FloorMaxAngle = Mathf.DegToRad(50);
    }

    /// <summary>This frame's command from the program.</summary>
    public void Command(PlayerCmd cmd)
    {
        _cmd = cmd;
        _gun.Visible = cmd.Tool == 1;
        _finder.Visible = cmd.Tool == 2;
        _tube.Visible = cmd.Tool == 3;
        Camera.Position = new Vector3(0, Mathf.Lerp(Camera.Position.Y, cmd.Eye, 0.12f), 0); // lower lying downed
        Rotation = new Vector3(0, cmd.Yaw, 0);
        Camera.Rotation = new Vector3(cmd.Pitch, 0, 0);
    }

    /// <summary>Shows the rifle and rangefinder in this camera's view (the body's own, or the dropship's view of a body aboard).</summary>
    public void ViewmodelTo(Camera3D cam)
    {
        if (_gun.GetParent() == cam) return;
        _gun.Reparent(cam, false);
        _finder.Reparent(cam, false);
        _tube.Reparent(cam, false);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!Visible || Pinned) return;
        float dt = (float)delta;
        Vector3 v = Velocity;
        if (!IsOnFloor()) v.Y -= Gravity * dt;
        v.X = _cmd.OnFoot ? _cmd.Velocity.X : 0;
        v.Z = _cmd.OnFoot ? _cmd.Velocity.Z : 0;
        if (_cmd.Jump && IsOnFloor()) v.Y = JumpSpeed;
        Velocity = v;
        MoveAndSlide();
    }
}
