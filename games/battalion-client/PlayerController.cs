using Godot;

namespace Battalion;

/// <summary>The local soldier: walk (WASD), sprint (Shift), jump (Space), look (mouse). The client owns its position.</summary>
public partial class PlayerController : CharacterBody3D
{
    public Camera3D Camera;
    public float Pitch;
    public bool Controlled = true;
    private const float Walk = 5f, Sprint = 8.5f, JumpSpeed = 4.8f, Gravity = 9.8f, Sens = 0.0025f;

    public override void _Ready()
    {
        AddChild(new CollisionShape3D { Shape = new CapsuleShape3D { Radius = 0.35f, Height = 1.8f }, Position = new Vector3(0, 0.9f, 0) });
        Camera = new Camera3D { Position = new Vector3(0, 1.62f, 0), Fov = 75, Near = 0.05f, Far = 6000 };
        AddChild(Camera);
        // the rifle, seen in first person
        var gun = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.05f, 0.07f, 0.7f) }, Position = new Vector3(0.28f, -0.3f, -0.95f) };
        gun.MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.15f, 0.15f, 0.15f) };
        Camera.AddChild(gun);
        FloorMaxAngle = Mathf.DegToRad(50);
    }

    /// <summary>Heading as the server counts it: radians clockwise from north.</summary>
    public float Yaw => -Rotation.Y;

    public void Look(Vector2 rel)
    {
        RotateY(-rel.X * Sens);
        Pitch = Mathf.Clamp(Pitch - rel.Y * Sens, -1.45f, 1.45f);
        Camera.Rotation = new Vector3(Pitch, 0, 0);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!Visible) return;
        var dt = (float)delta;
        var v = Velocity;
        if (!IsOnFloor()) v.Y -= Gravity * dt;
        var dir = Vector3.Zero;
        if (Controlled)
        {
            if (Input.IsKeyPressed(Key.W)) dir.Z -= 1;
            if (Input.IsKeyPressed(Key.S)) dir.Z += 1;
            if (Input.IsKeyPressed(Key.A)) dir.X -= 1;
            if (Input.IsKeyPressed(Key.D)) dir.X += 1;
            if (Input.IsKeyPressed(Key.Space) && IsOnFloor()) v.Y = JumpSpeed;
        }
        dir = (Transform.Basis * dir.Normalized()) with { Y = 0 };
        var speed = Input.IsKeyPressed(Key.Shift) ? Sprint : Walk;
        var target = dir.Normalized() * speed;
        var accel = IsOnFloor() ? 12f : 2f;
        v.X = Mathf.MoveToward(v.X, target.X, accel * speed * dt);
        v.Z = Mathf.MoveToward(v.Z, target.Z, accel * speed * dt);
        Velocity = v;
        MoveAndSlide();
    }
}
