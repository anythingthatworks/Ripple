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
    private MeshInstance3D _gunMag;
    // R held: the magazine out in the left hand, held up under the view, its rounds written beside it
    private Node3D _held;
    private MeshInstance3D _heldMag;
    private Label3D _heldCount;
    // the chest rig, seen looking down: a plate carrier with a row of pouches, a magazine standing in each that has one
    private Node3D _rig;
    private readonly System.Collections.Generic.List<MeshInstance3D> _rigMags = new();
    private int _rigFor = -1;
    private StandardMaterial3D _olive, _metal;
    private const float JumpSpeed = 4.8f, Gravity = 9.8f;

    public override void _Ready()
    {
        AddChild(new CollisionShape3D { Shape = new CapsuleShape3D { Radius = 0.35f, Height = 1.8f }, Position = new Vector3(0, 0.9f, 0) });
        Camera = new Camera3D { Position = new Vector3(0, 1.62f, 0), Fov = 75, Near = 0.05f, Far = 6000 };
        AddChild(Camera);
        // the kit's weapon, seen in first person (built by SetKit)
        StandardMaterial3D metal = new StandardMaterial3D { AlbedoColor = new Color(0.16f, 0.16f, 0.15f), Roughness = 0.6f };
        Node3D gun = new Node3D { Position = new Vector3(0.17f, -0.17f, -0.5f), Rotation = new Vector3(0.02f, 0.05f, 0), Scale = new Vector3(0.75f, 0.75f, 0.75f) };
        Camera.AddChild(gun);
        _gun = gun;
        _metal = metal;
        SetKit("rifle");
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
        _olive = olive;
        _metal = metal;
        _held = new Node3D { Position = new Vector3(-0.06f, -0.09f, -0.3f), Rotation = new Vector3(0.9f, 0.5f, 0.15f), Visible = false };
        Camera.AddChild(_held);
        _heldMag = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.028f, 0.16f, 0.06f) }, MaterialOverride = metal };
        _held.AddChild(_heldMag);
        _held.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.02f, 0.012f, 0.045f) }, Position = new Vector3(0, 0.085f, 0), MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.75f, 0.6f, 0.25f), Metallic = 0.8f, Roughness = 0.3f } }); // the top round
        _heldCount = new Label3D
        {
            Position = new Vector3(0.022f, 0.01f, 0), FontSize = 64, PixelSize = 0.00022f, OutlineSize = 12, NoDepthTest = true, Shaded = false, // on the magazine's side
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            Modulate = new Color(1f, 0.95f, 0.8f), OutlineModulate = new Color(0, 0, 0, 0.8f), Visible = false, RenderPriority = 10, OutlineRenderPriority = 9,
        };
        _held.AddChild(_heldCount);
        _rig = new Node3D { Position = new Vector3(0, 1.1f, -0.12f), Visible = false };
        AddChild(_rig);
        _rig.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.36f, 0.17f, 0.04f) }, Position = new Vector3(0, -0.03f, 0.025f), MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.2f, 0.22f, 0.15f), Roughness = 0.9f } });
        FloorMaxAngle = Mathf.DegToRad(50);
    }

    private string _kitShown = "";
    private Node3D _shield; // the shield bearer's dome, about his feet (kit "shield"; up on foot whatever he holds)
    /// <summary>Builds the kit's weapon in the hands: the rifleman's rifle, the machine gunner's heavy belt-fed gun (its ammunition box, a bipod folded
    /// under the barrel), the medic's short submachine gun, the leader's rifle with a scope and a grenade launcher under the barrel, the anti-tank
    /// man's short carbine, the sniper's long heavy rifle under a big scope. _gunMag is what comes out at a reload.</summary>
    public void SetKit(string kit)
    {
        if (kit == _kitShown || _gun == null) return;
        _kitShown = kit;
        foreach (Node c in _gun.GetChildren()) c.QueueFree();
        StandardMaterial3D metal = _metal;
        StandardMaterial3D furniture = new StandardMaterial3D { AlbedoColor = new Color(0.3f, 0.27f, 0.2f), Roughness = 0.85f };
        StandardMaterial3D ammo = new StandardMaterial3D { AlbedoColor = new Color(0.3f, 0.34f, 0.18f), Roughness = 0.8f };
        StandardMaterial3D glass = new StandardMaterial3D { AlbedoColor = new Color(0.1f, 0.25f, 0.35f), Metallic = 0.7f, Roughness = 0.1f };
        void Part(Vector3 size, Vector3 at, StandardMaterial3D m) => _gun.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, Position = at, MaterialOverride = m });
        void Tube(float r, float len, Vector3 at, StandardMaterial3D m) => _gun.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = r, BottomRadius = r, Height = len }, Position = at, Rotation = new Vector3(Mathf.Pi / 2, 0, 0), MaterialOverride = m });
        switch (kit)
        {
            case "mg":
                Part(new Vector3(0.07f, 0.1f, 0.42f), Vector3.Zero, metal);                              // the receiver, big and square
                Tube(0.016f, 0.5f, new Vector3(0, 0.015f, -0.45f), metal);                               // the long barrel
                Tube(0.03f, 0.22f, new Vector3(0, 0.015f, -0.33f), metal);                                // its cooling jacket
                Part(new Vector3(0.02f, 0.05f, 0.12f), new Vector3(0, 0.08f, -0.05f), metal);            // the carrying handle
                Part(new Vector3(0.05f, 0.08f, 0.18f), new Vector3(0, -0.02f, 0.26f), furniture);        // the stock
                foreach (float s in new[] { -0.02f, 0.02f }) Part(new Vector3(0.01f, 0.01f, 0.22f), new Vector3(s, -0.02f, -0.55f), metal); // the bipod, folded
                _gunMag = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.1f, 0.1f, 0.12f) }, Position = new Vector3(-0.07f, -0.07f, -0.02f), MaterialOverride = ammo }; // the ammunition box
                break;
            case "medic":
                Part(new Vector3(0.045f, 0.075f, 0.2f), Vector3.Zero, metal);                            // a short boxy body
                Tube(0.014f, 0.1f, new Vector3(0, 0.01f, -0.14f), metal);                                // a stubby barrel
                Part(new Vector3(0.03f, 0.03f, 0.05f), new Vector3(0, 0.01f, -0.21f), metal);            // its suppressor-like muzzle
                Part(new Vector3(0.01f, 0.05f, 0.16f), new Vector3(0, -0.005f, 0.17f), metal);           // the folding wire stock
                Part(new Vector3(0.03f, 0.06f, 0.03f), new Vector3(0, -0.06f, 0.05f), furniture);        // the grip
                _gunMag = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.025f, 0.16f, 0.035f) }, Position = new Vector3(0, -0.11f, -0.04f), MaterialOverride = metal }; // a long straight magazine
                break;
            case "leader":
                Part(new Vector3(0.045f, 0.075f, 0.36f), Vector3.Zero, metal);
                Tube(0.009f, 0.3f, new Vector3(0, 0.01f, -0.32f), metal);
                Tube(0.022f, 0.16f, new Vector3(0, 0.07f, -0.02f), metal);                               // the scope
                Tube(0.024f, 0.012f, new Vector3(0, 0.07f, -0.105f), glass);                             // its lens
                Tube(0.028f, 0.16f, new Vector3(0, -0.05f, -0.24f), furniture);                          // the grenade launcher under the barrel
                Part(new Vector3(0.05f, 0.07f, 0.16f), new Vector3(0, -0.01f, 0.24f), furniture);
                _gunMag = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.03f, 0.11f, 0.05f) }, Position = new Vector3(0, -0.08f, -0.06f), Rotation = new Vector3(0.25f, 0, 0), MaterialOverride = metal };
                break;
            case "shield":
                // a pistol in the right hand, and the dome round him (seen from inside: faint)
                Part(new Vector3(0.035f, 0.05f, 0.16f), new Vector3(0, 0.02f, -0.02f), metal);
                Part(new Vector3(0.03f, 0.09f, 0.04f), new Vector3(0, -0.04f, 0.04f), furniture);
                _gunMag = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.022f, 0.08f, 0.03f) }, Position = new Vector3(0, -0.07f, 0.04f), MaterialOverride = metal };
                if (_shield == null)
                {
                    _shield = ForceField.Make(0.45f);
                    AddChild(_shield); // about his feet
                }
                break;
            case "sniper":
                Part(new Vector3(0.045f, 0.07f, 0.34f), Vector3.Zero, metal);
                Tube(0.013f, 0.62f, new Vector3(0, 0.012f, -0.48f), metal);                              // a long heavy barrel
                Part(new Vector3(0.036f, 0.032f, 0.07f), new Vector3(0, 0.012f, -0.81f), metal);         // the muzzle brake
                Tube(0.026f, 0.24f, new Vector3(0, 0.085f, -0.02f), metal);                              // the big scope
                Tube(0.034f, 0.06f, new Vector3(0, 0.085f, -0.16f), metal);
                Tube(0.031f, 0.01f, new Vector3(0, 0.085f, -0.193f), glass);
                Part(new Vector3(0.05f, 0.09f, 0.24f), new Vector3(0, -0.015f, 0.28f), furniture);       // the stock and its cheek rest
                Part(new Vector3(0.04f, 0.03f, 0.12f), new Vector3(0, 0.045f, 0.27f), furniture);
                Part(new Vector3(0.05f, 0.045f, 0.26f), new Vector3(0, -0.02f, -0.28f), furniture);      // the long forend
                Part(new Vector3(0.06f, 0.014f, 0.014f), new Vector3(0.045f, 0.02f, 0.07f), metal);      // the bolt handle
                foreach (float s in new[] { -0.02f, 0.02f }) Part(new Vector3(0.01f, 0.01f, 0.22f), new Vector3(s, -0.03f, -0.52f), metal); // the bipod, folded
                _gunMag = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.032f, 0.07f, 0.08f) }, Position = new Vector3(0, -0.065f, -0.05f), MaterialOverride = metal }; // a short box magazine
                break;
            case "at":
                Part(new Vector3(0.045f, 0.075f, 0.26f), Vector3.Zero, metal);                           // a short carbine
                Tube(0.009f, 0.16f, new Vector3(0, 0.01f, -0.2f), metal);
                Part(new Vector3(0.02f, 0.06f, 0.14f), new Vector3(0, -0.005f, 0.19f), metal);
                _gunMag = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.03f, 0.1f, 0.05f) }, Position = new Vector3(0, -0.075f, -0.04f), Rotation = new Vector3(0.25f, 0, 0), MaterialOverride = metal };
                break;
            default: // the rifleman's rifle, with a wooden stock
                Part(new Vector3(0.045f, 0.075f, 0.36f), Vector3.Zero, metal);
                Tube(0.009f, 0.3f, new Vector3(0, 0.01f, -0.32f), metal);
                Part(new Vector3(0.05f, 0.07f, 0.16f), new Vector3(0, -0.01f, 0.24f), furniture);
                Part(new Vector3(0.05f, 0.04f, 0.14f), new Vector3(0, -0.02f, -0.12f), furniture);       // the handguard
                _gunMag = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.03f, 0.11f, 0.05f) }, Position = new Vector3(0, -0.08f, -0.06f), Rotation = new Vector3(0.25f, 0, 0), MaterialOverride = metal };
                break;
        }
        _gun.AddChild(_gunMag);
        if (_shield != null) _shield.Visible = kit == "shield";
    }

    /// <summary>This frame's command from the program.</summary>
    public void Command(PlayerCmd cmd)
    {
        _cmd = cmd;
        _gun.Visible = cmd.Tool == 1 && !(_kitShown == "sniper" && Camera.Fov < 45); // his eye at the scope: only what it shows (HelmetHud)
        if (_shield != null) _shield.Visible = _kitShown == "shield" && cmd.OnFoot && cmd.Eye > 0.4f; // dropped while he lies downed, and not up aboard
        _finder.Visible = cmd.Tool == 2;
        _tube.Visible = cmd.Tool == 3;
        Camera.Position = new Vector3(0, Mathf.Lerp(Camera.Position.Y, cmd.Eye, 0.12f), 0); // lower lying downed
        Rotation = new Vector3(0, cmd.Yaw, 0);
        Camera.Rotation = new Vector3(cmd.Pitch, 0, 0);
    }

    /// <summary>The chest rig (on foot): a pouch for each magazine the kit carries, a magazine standing in each that still has one, and a swap
    /// under way (the rifle dips and cants, its magazine out for the middle of it).</summary>
    public void ShowRig(RigView rig, bool onFoot)
    {
        if (rig.Pouches != _rigFor)
        {
            _rigFor = rig.Pouches;
            foreach (MeshInstance3D m in _rigMags) m.GetParent().QueueFree();
            _rigMags.Clear();
            int n = Mathf.Max(1, rig.Pouches);
            float pw = 0.3f / n, belt = rig.Cap > 30 ? 1 : 0;
            for (int i = 0; i < n; i++)
            {
                Node3D pouch = new Node3D { Position = new Vector3(-0.15f + pw * (i + 0.5f), -0.03f, -0.03f) };
                pouch.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(pw * 0.88f, 0.12f, 0.055f) }, MaterialOverride = _olive });
                MeshInstance3D mag = new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = new Vector3(pw * (belt > 0 ? 0.8f : 0.62f), 0.1f, belt > 0 ? 0.045f : 0.028f) },
                    Position = new Vector3(0, 0.035f, 0), Rotation = new Vector3(-0.12f, 0, 0), MaterialOverride = belt > 0 ? _olive : _metal,
                };
                pouch.AddChild(mag);
                _rig.AddChild(pouch);
                _rigMags.Add(mag);
            }
        }
        _rig.Visible = onFoot;
        bool lying = _cmd.Eye < 0.4f || (_cmd.Eye < 0.9f && rig.Check); // downed, the rig is before him; prone, only while he looks at it (else it is under him)
        if (_cmd.Eye >= 0.4f && _cmd.Eye < 0.9f && !rig.Check) _rig.Visible = false; // prone: lying on it
        _rig.Position = lying ? new Vector3(0, Camera.Position.Y - 0.2f, -0.42f) : new Vector3(0, Camera.Position.Y - 0.5f, -0.11f); // close against the belly: seen only looking well down (lying downed: just before his face, above the ground)
        _rig.Rotation = new Vector3(lying ? 0.9f : 0, 0, 0);
        // the magazines fill the pouches from the right (the program keeps them sorted: started ones to the left, full ones to the right), so the empty
        // pouches are on the left; the one a swap takes (the fullest: the rightmost) is out of its pouch from when the hand reaches it
        int empty = _rigMags.Count - rig.Mags.Length, taking = -1;
        if (rig.Reload >= 0.25f)
            for (int i = 0; i < rig.Mags.Length; i++) if (taking < 0 || rig.Mags[i] >= rig.Mags[taking]) taking = i;
        for (int p = 0; p < _rigMags.Count; p++)
        {
            int i = p - empty;
            _rigMags[p].Visible = i >= 0 && i < rig.Mags.Length && rig.Mags[i] > 0 && i != taking;
        }
        float s = rig.Check ? 1 : rig.Reload < 0 ? 0 : Mathf.Min(1, Mathf.Sin(Mathf.Clamp(rig.Reload, 0, 1) * Mathf.Pi) * 1.6f);
        _held.Visible = _heldCount.Visible = rig.Check && onFoot;
        _heldCount.Text = rig.In.ToString();
        _heldMag.Scale = rig.Cap > 30 ? new Vector3(2.2f, 0.8f, 1.6f) : Vector3.One; // a belt box
        _gun.Position = new Vector3(0.17f - 0.05f * s, -0.17f - 0.09f * s, -0.5f + 0.08f * s);
        // the gun points where the crosshair is (Sway), its muzzle carried a little with it
        Vector2 sway = new Vector2(_cmd.Sway.X, _cmd.Sway.Y);
        _gun.Position += new Vector3(sway.X * 0.35f, sway.Y * 0.35f, 0);
        _gun.Rotation = new Vector3(0.02f + 0.3f * s + sway.Y, 0.05f - sway.X, 0.55f * s);
        _gunMag.Visible = !rig.Check && (rig.Reload < 0.3f || rig.Reload > 0.7f);
    }

    /// <summary>Shows the rifle and rangefinder in this camera's view (the body's own, or the dropship's view of a body aboard).</summary>
    public void ViewmodelTo(Camera3D cam)
    {
        if (_gun.GetParent() == cam) return;
        _gun.Reparent(cam, false);
        _finder.Reparent(cam, false);
        _held.Reparent(cam, false);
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
