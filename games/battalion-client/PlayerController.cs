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
    private PlayerCmd _cmd = new(System.Numerics.Vector3.Zero, false, 0, 0, false);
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
        FloorMaxAngle = Mathf.DegToRad(50);
    }

    /// <summary>This frame's command from the program.</summary>
    public void Command(PlayerCmd cmd)
    {
        _cmd = cmd;
        Rotation = new Vector3(0, cmd.Yaw, 0);
        Camera.Rotation = new Vector3(cmd.Pitch, 0, 0);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!Visible) return;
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
