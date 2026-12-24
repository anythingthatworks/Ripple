using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Battalion;

/// <summary>
/// Draws every body the server sends (soldiers, tanks, SPGs, trucks), the other players, and the shots, all programmer art.
/// Bodies move between server ticks by interpolation. Also answers "what does this ray hit" for the local player's weapons.
/// </summary>
public partial class UnitsView : Node3D
{
    private sealed class Track
    {
        public Vector3 From, To, Now, PrevFrom;
        public float PrevYaw;
        public float YawFrom, YawTo, Yaw;
        public bool Alive;
        public string Kind;
        public int Side, Platoon, Stance;
        public string Arms = "Rifle";
        public float TurretFrom, TurretTo, GunFrom, GunTo;
        public int Ride = -1, Seat;
        /// <summary>How a vehicle is drawn this frame (its riders sit in it); when a wreck was first seen, and its smoke last rose.</summary>
        public Transform3D Hull;
        public float FellAt, SmokedAt;
        /// <summary>An anti-aircraft gun's barrels as they follow the gunship (yaw clockwise from north, elevation).</summary>
        public float SkyYaw, SkyLift;
        public bool SkyOn;
    }

    /// <summary>The models drawn: soldiers by stance (standing, crouching, prone), with a rifle, a machine gun or the rocket launcher (Tube; Slung: on his back); tanks and SPGs in hull, turret and barrel; trucks.</summary>
    private static readonly string[] Kinds = ["Inf", "Inf1", "Inf2", "Mg", "Mg1", "Mg2", "Slung", "Slung1", "Slung2", "Rocket", "Rocket1", "Rocket2", "Tube", "Tube1", "Tube2", "Tank", "TankTurret", "TankGun", "Gepard", "GepardTurret", "GepardGun", "GepardRadar", "Art", "ArtTurret", "ArtGun", "Flak", "FlakMount", "FlakGun", "Log"];
    private readonly Dictionary<int, Track> _tracks = new();
    private readonly Dictionary<string, MultiMesh> _alive = new();
    private readonly Dictionary<string, MultiMesh> _dead = new();
    private readonly Dictionary<int, (Node3D Node, Label3D Label)> _players = new();
    private readonly Dictionary<int, string> _playerLook = new(); // which kit's model each is drawn with
    /// <summary>Where each other player aboard the dropship is drawn, in its frame (eased toward the server's).</summary>
    private readonly Dictionary<int, Vector3> _aboard = new();
    /// <summary>The players' dropship (players aboard are drawn in its frame).</summary>
    public CraftController Craft;
    private Terrain _terrain;
    private Sounds _sounds;
    private Smoke _smoke;
    public Sounds SoundsNode => _sounds;
    public Smoke SmokeNode => _smoke;
    private NetClient _net;
    private int _seenTables = -1, _seenPlaced = -1;
    private float _clock;
    // the server frame AI bodies are drawn by (BodyClock), and the frames the last two ticks were placed in
    private const double BodyDelay = 5;
    private double _bodyClock = -1;
    private long _placedFrame = -1, _prevPlacedFrame = -1;
    private int _seenArrival = -1;
    private readonly Queue<(float T, long Frame)> _arrivals = new();

    // shots
    private ImmediateMesh _lines;
    private MultiMesh _tracerMesh;
    private static readonly (string Cls, Color Col)[] BoltColors =
    [
        ("blue", new Color(0.55f, 0.8f, 1f)), ("red", new Color(1f, 0.45f, 0.3f)), ("art", new Color(1f, 0.7f, 0.25f)), ("local", new Color(1f, 0.95f, 0.6f)),
    ];
    private readonly Dictionary<string, MultiMesh> _boltMesh = new();
    /// <summary>The rounds to draw this frame: where, which way, which colour, how thick and long (metres, before distance scaling).</summary>
    private readonly List<(Vector3 P, Vector3 Dir, string Cls, float W, float L)> _bolts = new();

    /// <summary>How fast the server's battle runs against the wall clock: its time scale, or 0 while it stands still.</summary>
    public float TimeScale => _net == null ? 1 : _net.Clock.Running ? _net.Clock.Speed : 0;

    /// <summary>
    /// The server frame drawn now, with a fraction: the last frame the server sent, plus how far its clock has run since (at
    /// most a few frames). It never runs backwards except when the server's time jumps (its editor sought or stepped back).
    /// </summary>
    public double ShownFrame { get; private set; } = -1;
    private int _seenClock = -1, _seenJumps;
    private float _clockSeenAt;
    /// <summary>Server seconds that passed this frame (what rounds fly).</summary>
    private float _serverStep;
    private readonly List<(MeshInstance3D Mesh, float T0)> _blasts = new();

    public void Init(Terrain terrain, NetClient net)
    {
        _terrain = terrain;
        _net = net;
        AddChild(_sounds = new Sounds());
        AddChild(_smoke = new Smoke());
        foreach (string k in Kinds)
        {
            _alive[k] = AddMulti(MeshFor(k), false);
            _dead[k] = AddMulti(MeshFor(k), true);
        }
        // trails: thin glowing tubes along the last stretch of each round's flight
        _tracerMesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 1, RadialSegments = 6, Rings = 1 }, InstanceCount = 4096, VisibleInstanceCount = 0 };
        AddChild(new MultiMeshInstance3D
        {
            Multimesh = _tracerMesh,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha },
        });
        // the rounds themselves: bright, glowing, stretched along their flight, larger the further off they are
        foreach ((string cls, Color col) in BoltColors)
        {
            MultiMesh mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new SphereMesh { Radius = 0.5f, Height = 1, RadialSegments = 8, Rings = 4 }, InstanceCount = 2048, VisibleInstanceCount = 0 };
            AddChild(new MultiMeshInstance3D
            {
                Multimesh = mm,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D { AlbedoColor = col, EmissionEnabled = true, Emission = col, EmissionEnergyMultiplier = cls == "red" ? 10 : 6 },
            });
            _boltMesh[cls] = mm;
        }
        _lines = new ImmediateMesh();
        AddChild(new MeshInstance3D
        {
            Mesh = _lines,
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha },
        });
    }

    private MultiMesh AddMulti(Mesh mesh, bool dead)
    {
        MultiMesh mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mesh, InstanceCount = 2048, VisibleInstanceCount = 0 };
        AddChild(new MultiMeshInstance3D
        {
            Multimesh = mm,
            MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.8f },
        });
        return mm;
    }

    public static Mesh MeshFor(string kind)
    {
        SurfaceTool st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetColor(Colors.White);
        switch (kind)
        {
            case "Inf": case "Inf1": case "Inf2": Soldier(st, kind.Length == 3 ? 0 : kind[^1] - '0', 1); break;
            case "Mg": case "Mg1": case "Mg2": Soldier(st, kind.Length == 2 ? 0 : kind[^1] - '0', 2); break;
            case "Medic": Soldier(st, 0, 3); break;   // players' kits (standing)
            case "Leader": Soldier(st, 0, 4); break;
            case "ShieldMan": Soldier(st, 0, 5); break;
            case "Sniper": Soldier(st, 0, 6); break;
            case "AtMan": Soldier(st, 0, 1); st.SetColor(new Color(0.55f, 0.6f, 0.35f)); SlungLauncher(st, 0); break;
            case "Slung": case "Slung1": case "Slung2": SlungLauncher(st, kind.Length == 5 ? 0 : kind[^1] - '0'); break;
            case "Rocket": case "Rocket1": case "Rocket2": Soldier(st, kind.Length == 6 ? 0 : kind[^1] - '0', 0); break;
            case "Tube": case "Tube1": case "Tube2": Launcher(st, kind.Length == 4 ? 0 : kind[^1] - '0'); break;
            case "Tank":
                Terrain.AddBox(st, new Vector3(0, 1.0f, 0.1f), new Vector3(2.3f, 0.9f, 6.2f)); // hull
                Terrain.AddBox(st, new Vector3(0, 1.4f, 0.3f), new Vector3(3.5f, 0.2f, 5.8f)); // deck over the tracks
                Tracks(st, 1.45f, 6.6f, 1.15f);
                break;
            case "TankTurret": // about its ring (TurretAt)
                Terrain.AddBox(st, new Vector3(0, 0.1f, 0.2f), new Vector3(2.3f, 0.75f, 2.8f));
                Terrain.AddBox(st, new Vector3(0, 0.1f, -1.4f), new Vector3(1.4f, 0.6f, 0.6f));
                Terrain.AddBox(st, new Vector3(0.6f, 0.6f, 0.6f), new Vector3(0.7f, 0.3f, 0.7f));
                break;
            case "TankGun": // about its mounting
                st.SetColor(new Color(0.75f, 0.75f, 0.75f));
                Terrain.AddBox(st, new Vector3(0, 0, -2.9f), new Vector3(0.2f, 0.2f, 3.6f));
                Terrain.AddBox(st, new Vector3(0, 0, -4.5f), new Vector3(0.32f, 0.32f, 0.5f));
                break;
            case "Gepard": // the anti-aircraft tank: a tank's hull, longer and higher at the back
                Terrain.AddBox(st, new Vector3(0, 1.0f, 0.1f), new Vector3(2.4f, 1.0f, 6.8f));
                Terrain.AddBox(st, new Vector3(0, 1.45f, 0.3f), new Vector3(3.3f, 0.2f, 6.4f));
                Terrain.AddBox(st, new Vector3(0, 1.3f, -3.0f), new Vector3(2.2f, 0.5f, 1.0f)); // the sloped nose
                Tracks(st, 1.45f, 7.0f, 1.15f);
                break;
            case "GepardTurret": // about its ring: a tall box of a turret, the search radar's mast at the back, the tracking radar's drum at the front
                Terrain.AddBox(st, new Vector3(0, 0.45f, 0.3f), new Vector3(2.5f, 1.2f, 3.2f));
                Terrain.AddBox(st, new Vector3(0, 0.25f, -1.45f), new Vector3(2.1f, 0.8f, 0.5f));
                Terrain.AddBox(st, new Vector3(0, 1.3f, 1.4f), new Vector3(0.25f, 0.6f, 0.25f)); // the mast
                st.SetColor(new Color(0.6f, 0.6f, 0.6f));
                Terrain.AddBox(st, new Vector3(0, 0.75f, -1.8f), new Vector3(0.9f, 0.9f, 0.6f)); // the tracking radar
                break;
            case "GepardGun": // the two 35 mm cannons, one each side of the turret in its housing, about their trunnions
                foreach (float side in new[] { -1.55f, 1.55f })
                {
                    Terrain.AddBox(st, new Vector3(side, 0, -0.2f), new Vector3(0.55f, 0.6f, 1.6f));
                    st.SetColor(new Color(0.7f, 0.7f, 0.7f));
                    Terrain.AddBox(st, new Vector3(side, 0.05f, -2.6f), new Vector3(0.13f, 0.13f, 3.4f));
                    Terrain.AddBox(st, new Vector3(side, 0.05f, -4.35f), new Vector3(0.22f, 0.22f, 0.3f)); // the muzzle brake
                    st.SetColor(Colors.White);
                }
                break;
            case "GepardRadar": // the search radar's dish, turning on its mast
                st.SetColor(new Color(0.8f, 0.8f, 0.8f));
                Terrain.AddBox(st, Vector3.Zero, new Vector3(1.9f, 0.55f, 0.12f));
                Terrain.AddBox(st, new Vector3(0, 0, 0.2f), new Vector3(0.2f, 0.2f, 0.4f));
                break;
            case "Flak": // a flak gun's emplacement: a cross of girders on the ground inside a ring of sandbags, shells stacked beside it
                Terrain.AddBox(st, new Vector3(0, 0.25f, 0), new Vector3(0.5f, 0.3f, 4.4f));
                Terrain.AddBox(st, new Vector3(0, 0.25f, 0), new Vector3(4.4f, 0.3f, 0.5f));
                Terrain.AddBox(st, new Vector3(0, 0.75f, 0), new Vector3(1.1f, 0.9f, 1.1f));
                st.SetColor(new Color(0.62f, 0.55f, 0.4f));
                for (int k = 0; k < 14; k++)
                {
                    float a = k * Mathf.Tau / 14;
                    if (k is 6 or 7 or 8) continue; // the way in, at the back
                    Terrain.AddBox(st, new Vector3(3.1f * Mathf.Sin(a), 0.45f, -3.1f * Mathf.Cos(a)), new Vector3(1.25f, 0.9f, 1.25f));
                }
                st.SetColor(new Color(0.45f, 0.42f, 0.25f));
                Terrain.AddBox(st, new Vector3(1.7f, 0.35f, 1.5f), new Vector3(0.9f, 0.7f, 0.6f));
                st.SetColor(Colors.White);
                break;
            case "FlakMount": // about its pivot: the cradle, a tall shield with a slot for the barrel, the layers' seats
                Terrain.AddBox(st, new Vector3(0, -0.2f, 0.2f), new Vector3(1.3f, 0.7f, 1.6f));
                foreach (float side in new[] { -0.95f, 0.95f })
                {
                    Terrain.AddBox(st, new Vector3(side, 0.35f, -0.9f), new Vector3(1.2f, 1.7f, 0.12f));
                    Terrain.AddBox(st, new Vector3(side, -0.35f, 0.9f), new Vector3(0.45f, 0.12f, 0.45f));
                }
                break;
            case "FlakGun": // one long barrel, its recoil cylinder over it, its breech behind, about the trunnions
                st.SetColor(new Color(0.7f, 0.7f, 0.7f));
                Terrain.AddBox(st, new Vector3(0, 0, -2.6f), new Vector3(0.22f, 0.22f, 5f));
                Terrain.AddBox(st, new Vector3(0, 0, -5.2f), new Vector3(0.36f, 0.36f, 0.5f));
                Terrain.AddBox(st, new Vector3(0, 0.26f, -0.9f), new Vector3(0.2f, 0.2f, 2.2f));
                Terrain.AddBox(st, new Vector3(0, 0, 0.6f), new Vector3(0.5f, 0.5f, 1.1f));
                st.SetColor(Colors.White);
                break;
            case "Art":
                Terrain.AddBox(st, new Vector3(0, 1.0f, 0), new Vector3(2.1f, 1.0f, 6.6f));
                Terrain.AddBox(st, new Vector3(0, 1.55f, 0), new Vector3(3.2f, 0.2f, 6.4f));
                Tracks(st, 1.3f, 6.8f, 1.2f);
                break;
            case "ArtTurret":
                Terrain.AddBox(st, new Vector3(0, -0.1f, 0.4f), new Vector3(2.8f, 1.5f, 3.4f));
                Terrain.AddBox(st, new Vector3(-0.8f, 0.75f, 0.8f), new Vector3(0.8f, 0.25f, 0.8f));
                break;
            case "ArtGun":
                st.SetColor(new Color(0.75f, 0.75f, 0.75f));
                Terrain.AddBox(st, new Vector3(0, 0, -3.4f), new Vector3(0.28f, 0.28f, 5f));
                Terrain.AddBox(st, new Vector3(0, 0, -5.8f), new Vector3(0.45f, 0.4f, 0.6f));
                break;
            default: // supply truck: a cab, and an open bed with low sides, benches and some crates behind the cab
                Terrain.AddBox(st, new Vector3(0, 1.5f, -2.3f), new Vector3(2.3f, 1.9f, 1.7f));
                Terrain.AddBox(st, new Vector3(0, 1.0f, 1.0f), new Vector3(2.5f, 0.12f, 4.5f));
                foreach (float side in new[] { -1.2f, 1.2f }) Terrain.AddBox(st, new Vector3(side, 1.35f, 1.0f), new Vector3(0.08f, 0.6f, 4.5f));
                Terrain.AddBox(st, new Vector3(0, 1.35f, -1.2f), new Vector3(2.4f, 0.7f, 0.1f));
                st.SetColor(new Color(0.6f, 0.5f, 0.35f));
                Terrain.AddBox(st, new Vector3(0, 1.3f, 0.4f), new Vector3(0.6f, 0.45f, 2.2f));
                st.SetColor(new Color(0.15f, 0.15f, 0.15f));
                Terrain.AddBox(st, new Vector3(0, 0.75f, 0.2f), new Vector3(1.0f, 0.3f, 6.0f));
                foreach (float side in new[] { -1.05f, 1.05f })
                    foreach (float axle in new[] { -2.3f, 1.2f, 2.5f }) Terrain.AddBox(st, new Vector3(side, 0.5f, axle), new Vector3(0.35f, 1.0f, 1.0f));
                st.SetColor(Colors.White);
                break;
        }
        st.GenerateNormals();
        return st.Commit();
    }

    /// <summary>The two tracks of a vehicle: dark runs either side, raised and cut back at both ends.</summary>
    private static void Tracks(SurfaceTool st, float x, float length, float height)
    {
        st.SetColor(new Color(0.2f, 0.2f, 0.2f));
        foreach (float side in new[] { -x, x })
        {
            Terrain.AddBox(st, new Vector3(side, height * 0.5f, 0), new Vector3(0.6f, height, length * 0.8f));
            Terrain.AddBox(st, new Vector3(side, height * 0.62f, 0), new Vector3(0.6f, height * 0.6f, length));
        }
        st.SetColor(Colors.White);
    }

    /// <summary>A soldier facing -z, feet at the origin (prone: his middle there): stance 0 standing, 1 crouching on a knee, 2 lying behind his
    /// weapon. Weapon: 0 none (he has the rocket launcher on his shoulder: Launcher, drawn apart), 1 a rifle, 2 a
    /// machine gun: longer and heavier, on a bipod, with its box of ammunition.</summary>
    private static void Soldier(SurfaceTool st, int stance, int weapon)
    {
                void Box(float x, float y, float z, float sx, float sy, float sz) => Terrain.AddBox(st, new Vector3(x, y, z), new Vector3(sx, sy, sz));
        float hold; // how high the weapon is
        float z = 0;
        if (stance == 2)
        {
            Box(-0.14f, 0.13f, 0.55f, 0.2f, 0.2f, 0.85f);
            Box(0.14f, 0.13f, 0.55f, 0.2f, 0.2f, 0.85f);
            Box(0, 0.2f, -0.15f, 0.52f, 0.3f, 0.65f);
            Box(0, 0.36f, -0.62f, 0.26f, 0.28f, 0.28f);
            hold = 0.33f; z = -0.6f;
        }
        else if (stance == 1)
        {
            Box(-0.14f, 0.3f, -0.22f, 0.2f, 0.6f, 0.22f); // the foot forward
            Box(-0.14f, 0.52f, -0.05f, 0.2f, 0.2f, 0.4f);
            Box(0.14f, 0.12f, 0.2f, 0.2f, 0.22f, 0.6f); // the knee down
            Box(0.14f, 0.35f, 0.02f, 0.2f, 0.4f, 0.22f);
            Box(0, 0.83f, -0.04f, 0.5f, 0.52f, 0.3f);
            Box(0, 1.2f, -0.1f, 0.26f, 0.28f, 0.28f);
            hold = 0.95f;
        }
        else
        {
            Box(-0.13f, 0.45f, 0, 0.2f, 0.9f, 0.25f);
            Box(0.13f, 0.45f, 0, 0.2f, 0.9f, 0.25f);
            Box(0, 1.2f, 0, 0.52f, 0.62f, 0.3f);
            Box(0, 1.65f, 0, 0.26f, 0.28f, 0.28f);
            hold = 1.3f;
        }
        if (weapon == 0) return;
        st.SetColor(new Color(0.25f, 0.25f, 0.25f));
        if (weapon == 1) { Box(0.2f, hold, z - 0.45f, 0.08f, 0.1f, 0.9f); return; }
        float back = stance == 2 ? 0.36f : stance == 1 ? 0.83f : 1.2f; // the middle of his back
        float backZ = stance == 2 ? -0.15f : stance == 1 ? 0.14f : 0.2f;
        if (weapon == 3)
        {
            // the medic: a short submachine gun, and a white bag with a red cross on his back
            Box(0.2f, hold, z - 0.3f, 0.08f, 0.11f, 0.5f);
            Box(0.2f, hold - 0.12f, z - 0.32f, 0.05f, 0.18f, 0.06f);
            st.SetColor(new Color(0.95f, 0.95f, 0.92f));
            if (stance == 2) Box(0, back + 0.2f, backZ, 0.42f, 0.14f, 0.4f); else Box(0, back, backZ + 0.08f, 0.42f, 0.4f, 0.16f);
            st.SetColor(new Color(0.85f, 0.08f, 0.06f));
            if (stance == 2) { Box(0, back + 0.28f, backZ, 0.08f, 0.02f, 0.26f); Box(0, back + 0.28f, backZ, 0.26f, 0.02f, 0.08f); }
            else { Box(0, back, backZ + 0.17f, 0.08f, 0.26f, 0.02f); Box(0, back, backZ + 0.17f, 0.26f, 0.08f, 0.02f); }
            st.SetColor(Colors.White);
            return;
        }
        if (weapon == 5)
        {
            // the shield bearer: a pistol, and on his left forearm the field projector (the field itself is its own node: UpdatePlayers)
            Box(0.2f, hold, z - 0.35f, 0.06f, 0.1f, 0.25f);
            st.SetColor(new Color(0.2f, 0.22f, 0.25f));
            Box(-0.24f, 1.05f, -0.2f, 0.12f, 0.1f, 0.3f);
            st.SetColor(new Color(0.3f, 0.85f, 1f));
            Box(-0.24f, 1.11f, -0.2f, 0.06f, 0.03f, 0.2f);
            st.SetColor(Colors.White);
            return;
        }
        if (weapon == 6)
        {
            // the sniper: a long rifle with a big scope, a brimmed cover of rags over head and shoulders
            Box(0.2f, hold, z - 0.35f, 0.08f, 0.11f, 0.8f);
            Box(0.2f, hold + 0.01f, z - 1.1f, 0.045f, 0.045f, 0.9f);
            Box(0.2f, hold + 0.12f, z - 0.3f, 0.08f, 0.08f, 0.36f);
            st.SetColor(new Color(0.34f, 0.4f, 0.2f));
            Box(0, stance == 2 ? 0.5f : stance == 1 ? 1.36f : 1.81f, stance == 2 ? -0.62f : stance == 1 ? -0.1f : 0, 0.4f, 0.07f, 0.42f);
            Box(0, back + 0.12f, backZ - 0.02f, 0.58f, stance == 2 ? 0.1f : 0.4f, stance == 2 ? 0.5f : 0.1f);
            st.SetColor(Colors.White);
            return;
        }
        if (weapon == 4)
        {
            // the leader: a rifle with a scope and a grenade launcher under it, a radio on his back with a tall whip aerial
            Box(0.2f, hold, z - 0.45f, 0.08f, 0.1f, 0.9f);
            Box(0.2f, hold + 0.1f, z - 0.35f, 0.07f, 0.07f, 0.3f);
            Box(0.2f, hold - 0.1f, z - 0.65f, 0.09f, 0.09f, 0.3f);
            st.SetColor(new Color(0.3f, 0.32f, 0.22f));
            if (stance == 2) Box(0, back + 0.18f, backZ, 0.34f, 0.12f, 0.36f); else Box(0, back, backZ + 0.07f, 0.34f, 0.36f, 0.14f);
            st.SetColor(new Color(0.1f, 0.1f, 0.1f));
            if (stance == 2) Box(0.12f, back + 0.25f, backZ + 0.7f, 0.025f, 0.025f, 1.1f); else Box(0.12f, back + 0.75f, backZ + 0.07f, 0.025f, 1.2f, 0.025f);
            st.SetColor(Colors.White);
            return;
        }
        st.SetColor(new Color(0.12f, 0.12f, 0.12f));
        Box(0.2f, hold, z - 0.35f, 0.13f, 0.17f, 0.8f);
        Box(0.2f, hold + 0.02f, z - 1.05f, 0.06f, 0.06f, 0.7f); // the barrel
        Box(0.2f, hold + 0.12f, z - 0.35f, 0.04f, 0.06f, 0.2f); // the carrying handle
        float leg = stance == 2 ? hold - 0.02f : 0.24f;
        foreach (float side in new[] { -0.09f, 0.09f }) Box(0.2f + side, hold - leg / 2, z - 1.15f, 0.035f, leg, 0.035f); // the bipod
        st.SetColor(new Color(0.38f, 0.42f, 0.2f));
        Box(0.2f, hold - 0.17f, z - 0.4f, 0.17f, 0.2f, 0.24f); // the ammunition box
    }

    /// <summary>The rocket launcher slung across the back of a soldier in this stance, warhead up, while he has his rifle in hand.</summary>
    private static void SlungLauncher(SurfaceTool st, int stance)
    {
        void Box(float x, float y, float z, float sx, float sy, float sz) => Terrain.AddBox(st, new Vector3(x, y, z), new Vector3(sx, sy, sz));
        if (stance == 2)
        {
            Box(0.08f, 0.45f, 0.1f, 0.17f, 0.17f, 1.2f);
            st.SetColor(new Color(0.2f, 0.2f, 0.2f));
            Box(0.08f, 0.45f, -0.6f, 0.23f, 0.23f, 0.3f);
        }
        else
        {
            float mid = stance == 1 ? 0.85f : 1.2f;
            Box(0.08f, mid, 0.27f, 0.17f, 1.1f, 0.17f);
            st.SetColor(new Color(0.2f, 0.2f, 0.2f));
            Box(0.08f, mid + 0.65f, 0.27f, 0.23f, 0.3f, 0.23f);
        }
        st.SetColor(Colors.White);
    }

    /// <summary>The rocket launcher as a soldier in this stance carries it: a fat pale tube on his shoulder with a dark warhead, and spare rockets on his
    /// back. Drawn in its own colour whatever his side, so he stands out.</summary>
    private static void Launcher(SurfaceTool st, int stance)
    {
        void Box(float x, float y, float z, float sx, float sy, float sz) => Terrain.AddBox(st, new Vector3(x, y, z), new Vector3(sx, sy, sz));
        float hold = stance switch { 0 => 1.3f, 1 => 0.95f, _ => 0.33f }, z = stance == 2 ? -0.6f : 0;
        float up = stance == 2 ? hold + 0.02f : hold + 0.2f;
        Box(0.3f, up, z - 0.15f, 0.17f, 0.17f, 1.5f);
        Box(0.3f, up, z + 0.65f, 0.3f, 0.3f, 0.2f);
        st.SetColor(new Color(0.2f, 0.2f, 0.2f));
        Box(0.3f, up, z - 1.0f, 0.24f, 0.24f, 0.35f); // the warhead
        st.SetColor(Colors.White);
        (float py, float pz) = stance == 2 ? (0.48f, -0.1f) : (hold, 0.32f);
        foreach (float x in new[] { -0.14f, 0.02f, 0.18f }) Box(x - 0.02f, py, pz, 0.12f, stance == 2 ? 0.14f : 0.75f, stance == 2 ? 0.7f : 0.14f);
    }

    private static Color SideColor(int side) => side == 0 ? new Color(0.3f, 0.5f, 0.95f) : new Color(0.9f, 0.28f, 0.22f);

    /// <summary>
    /// A smooth estimate of the server's frame: it runs on at the server's rate, and eases toward the freshest frame heard of in
    /// the last second (run on to now), so messages that come late or bunched do not shake it; a big difference (a seek, a
    /// speed change, a hitch) is caught up at once.
    /// </summary>
    private void BodyClock(ServerClock c, float dt)
    {
        if (c.Cursor < 0) return;
        double rate = c.Running ? c.Speed / c.DeltaTime : 0;
        if (_bodyClock < 0) _bodyClock = c.Cursor;
        _bodyClock += dt * rate;
        if (_seenArrival != _net.ClockVersion) { _seenArrival = _net.ClockVersion; _arrivals.Enqueue((_clock, c.Cursor)); }
        while (_arrivals.Count > 0 && _clock - _arrivals.Peek().T > 1) _arrivals.Dequeue();
        double ahead = double.MinValue;
        foreach ((float t, long f) in _arrivals) ahead = Math.Max(ahead, f + (_clock - t) * rate - _bodyClock);
        if (ahead == double.MinValue) return;
        if (Math.Abs(ahead) > 20) _bodyClock += ahead;
        else _bodyClock += ahead * Math.Min(1, dt * 2);
    }

    public override void _Process(double delta)
    {
        if (_net == null || _terrain?.Map == null) return;
        _clock += (float)delta;

        // which server frame to draw: the one it sent, run on by its clock until the next arrives
        ServerClock c = _net.Clock;
        double before = ShownFrame;
        if (_seenClock != _net.ClockVersion) { _seenClock = _net.ClockVersion; _clockSeenAt = _clock; }
        if (c.Cursor >= 0)
        {
            float est = c.Running ? c.Cursor + Math.Min((_clock - _clockSeenAt) / c.DeltaTime * c.Speed, 4) : c.Cursor;
            bool jumped = _seenJumps != c.Jumps;
            ShownFrame = jumped || ShownFrame < 0 || Math.Abs(est - ShownFrame) > 8 || !c.Running ? est : Math.Max(ShownFrame, est);
            if (jumped)
            {
                // the server's time jumped (its editor sought or stepped back): what was flying is gone
                _seenJumps = c.Jumps;
                _shells.Clear();
                _streaks.Clear();
                before = ShownFrame;
            }
        }
        _serverStep = before < 0 || ShownFrame < before ? 0 : (float)(ShownFrame - before) * c.DeltaTime;

        // AI bodies are drawn by the server's own clock, not by when its messages come (they come unevenly): a smooth estimate of
        // the server's frame (BodyClock), drawn BodyDelay frames behind it so the tick being drawn has nearly always come. Each
        // tick's slide (From → To) starts at the server frame it was placed in; before that, bodies finish the last tick's slide
        // (PrevFrom → From). Paused or stepping, bodies are exactly where the server's frame has them.
        double clockBefore = _bodyClock;
        BodyClock(c, (float)delta);
        // running live, shells and other flying things also move by that smooth clock (not by when messages come); a big
        // catch-up moves them a quarter second at most
        if (c.Running && clockBefore >= 0) _serverStep = (float)Math.Clamp((_bodyClock - clockBefore) * c.DeltaTime, 0, 0.25);
        bool newTick = _seenPlaced != _net.PlacedVersion;
        if (newTick)
        {
            _seenPlaced = _net.PlacedVersion;
            _prevPlacedFrame = _placedFrame;
            // the frame it was placed in: the server places bodies in the frame its Phase is 9, the nearest such to now
            int off = ((_net.Phase - 9) % 10 + 15) % 10 - 5;
            _placedFrame = Math.Max(c.Cursor, 0) - off;
            if (_prevPlacedFrame < 0 || _placedFrame - _prevPlacedFrame > 40 || _placedFrame <= _prevPlacedFrame) _prevPlacedFrame = _placedFrame - 10;
            Perf.Tick((_placedFrame - _prevPlacedFrame) * c.DeltaTime);
        }
        if (_seenTables != _net.TablesVersion)
        {
            _seenTables = _net.TablesVersion;
            foreach (BodyView b in _net.Bodies.Values)
            {
                bool had = _tracks.TryGetValue(b.Id, out Track tr);
                if (!had) _tracks[b.Id] = tr = new Track();
                if (!had || newTick || !c.Running)
                {
                    tr.PrevFrom = had && newTick ? tr.From : new Vector3(b.FromX, 0, b.FromZ);
                    tr.PrevYaw = had && newTick ? tr.YawFrom : b.FromYaw;
                    tr.TurretFrom = had ? tr.TurretTo : b.Turret; tr.GunFrom = had ? tr.GunTo : b.Gun;
                    tr.From = new Vector3(b.FromX, 0, b.FromZ); tr.YawFrom = b.FromYaw;
                }
                tr.To = new Vector3(b.X, 0, b.Z); tr.YawTo = b.Yaw;
                tr.Alive = b.Alive; tr.Kind = b.Kind; tr.Side = b.Side; tr.Platoon = b.Platoon; tr.Stance = b.Stance; tr.Arms = b.Arms; tr.TurretTo = b.Turret; tr.GunTo = b.Gun; tr.Ride = b.Ride; tr.Seat = b.Seat;
            }
            foreach (BodyView b in _net.Fallen.Values)
            {
                if (!_tracks.TryGetValue(b.Id, out Track tr)) _tracks[b.Id] = tr = new Track { GunTo = b.Gun, FellAt = _clock - ((float)_net.SimTime - b.FellT) }; // (it fell before we came)
                else if (tr.Alive) tr.FellAt = _clock;
                tr.Alive = false; tr.Kind = b.Kind; tr.Side = b.Side; tr.Arms = b.Arms; tr.Ride = -1; tr.Stance = 2;
                tr.PrevFrom = tr.From = tr.To = new Vector3(b.X, 0, b.Z); tr.PrevYaw = tr.YawFrom = tr.YawTo = b.Yaw; tr.TurretFrom = tr.TurretTo = b.Turret; tr.GunFrom = tr.GunTo;
            }
            foreach (int id in new List<int>(_tracks.Keys)) if (!_net.Bodies.ContainsKey(id) && !_net.Fallen.ContainsKey(id)) _tracks.Remove(id);
        }
        // how far into its slide each body is: live, by the server frame drawn (a negative slide: still on the last tick's);
        // otherwise (phase + 1) / 10, from 0 right after a tick
        int sinceTick = _net.Phase == 9 ? 0 : _net.Phase + 1;
        float slide, prevSlide = 1;
        if (c.Running)
        {
            double shown = _bodyClock - BodyDelay;
            slide = (float)Math.Clamp((shown - _placedFrame) / 10, 0, 1.3);
            if (shown < _placedFrame) prevSlide = (float)Math.Clamp((shown - _prevPlacedFrame) / Math.Max(1, _placedFrame - _prevPlacedFrame), 0, 1);
        }
        else slide = Math.Clamp((float)(sinceTick + (ShownFrame - Math.Max(c.Cursor, 0))) / 10f, 0, 1);
        Perf.Slide(prevSlide < 1 ? prevSlide - 1 : slide, _seenPlaced);

        Dictionary<string, int> count = new Dictionary<string, int>();
        Dictionary<string, int> countDead = new Dictionary<string, int>();
        foreach (string k in Kinds) { count[k] = 0; countDead[k] = 0; }
        foreach (Track tr in _tracks.Values.OrderBy(t => t.Ride >= 0)) // trucks before their riders
        {
            Vector3 p = prevSlide < 1 ? tr.PrevFrom.Lerp(tr.From, prevSlide) : tr.From.Lerp(tr.To, slide);
            tr.Yaw = prevSlide < 1 ? Mathf.LerpAngle(tr.PrevYaw, tr.YawFrom, prevSlide) : Mathf.LerpAngle(tr.YawFrom, tr.YawTo, slide);
            p.Y = tr.Kind == "Inf" ? _terrain.FloorAt(p.X, p.Z) : _terrain.HeightAt(p.X, p.Z);
            tr.Now = p;
            if (!_alive.ContainsKey(tr.Kind)) continue;
            Color col = tr.Alive ? SideColor(tr.Side) : tr.Kind == "Inf" ? SideColor(tr.Side).Darkened(0.62f) : new Color(0.1f, 0.09f, 0.085f); // wrecks are burnt out
            void Draw(string model, Transform3D at, Color? own = null)
            {
                MultiMesh mm = (tr.Alive ? _alive : _dead)[model];
                int i = (tr.Alive ? count : countDead)[model]++;
                if (i >= mm.InstanceCount) return;
                mm.SetInstanceTransform(i, at);
                mm.SetInstanceColor(i, tr.Alive && own is { } o ? o : col);
            }
            void Man(string pose, Transform3D at)
            {
                Draw(tr.Arms switch { "MachineGun" => "Mg", "Tube" => "Rocket", _ => "Inf" } + pose, at);
                if (tr.Arms is "Tube" or "RifleAndTube") Draw((tr.Arms == "Tube" ? "Tube" : "Slung") + pose, at, new Color(1f, 0.82f, 0.2f));
            }
            if (tr.Ride >= 0 && _tracks.TryGetValue(tr.Ride, out Track truck) && truck.Alive)
            {
                // on the benches along both sides of the bed, facing in
                bool left = (tr.Seat & 1) == 0;
                int along = tr.Seat / 2;
                Vector3 seat = new Vector3(left ? -0.72f : 0.72f, 0.95f, along < 9 ? -0.75f + along * 0.45f : -0.5f + (along - 9) * 0.45f);
                Transform3D sits = truck.Hull * new Transform3D(new Basis(Vector3.Up, left ? -Mathf.Pi / 2 : Mathf.Pi / 2), seat);
                tr.Now = sits.Origin;
                Man("1", sits);
                continue;
            }
            if (tr.Kind == "Inf")
            {
                int stance = tr.Alive ? tr.Stance : 2; // the fallen lie where they fell
                string pose = stance == 0 ? "" : stance.ToString();
                Transform3D man = new Transform3D(new Basis(Vector3.Up, -tr.Yaw), p);
                Man(pose, man);
                continue;
            }
            Transform3D hull = new Transform3D(OnGround(p, tr.Yaw), p);
            tr.Hull = hull;
            bool gepard = tr.Kind == "Tank" && tr.Side == 1 && _net.Gun != null; // in the mission Red's tanks are the Gepards
            bool flak = tr.Kind == "Art" && tr.Side == 1 && _net.Gun != null; // and its guns the flak guns
            Draw(gepard ? "Gepard" : flak ? "Flak" : tr.Kind, hull);
            if (!tr.Alive && _clock - tr.FellAt < 240 && _clock - tr.SmokedAt > 0.35f)
            {
                tr.SmokedAt = _clock;
                _smoke.Puff(p + new Vector3(0, 2.2f, 0), new Vector3(1.2f, 3.2f, 0.5f), 1.1f, 6, 9, new Color(0.07f, 0.07f, 0.07f, 0.75f));
            }
            if (tr.Kind is not ("Tank" or "Art")) continue;
            // the turret turns on the hull, and the barrel rises and falls in the turret
            float t = prevSlide < 1 ? 0 : Math.Min(slide, 1);
            float turretYaw = Mathf.LerpAngle(tr.TurretFrom, tr.TurretTo, t), lift = Mathf.Lerp(tr.GunFrom, tr.GunTo, t);
            Transform3D turret = hull * new Transform3D(new Basis(Vector3.Up, tr.Yaw - turretYaw), tr.Kind == "Tank" ? new Vector3(0, 1.95f, 0) : flak ? new Vector3(0, 1.6f, 0) : new Vector3(0, 2.5f, 0.3f));
            // an anti-aircraft gun on the gunship: its barrels on it (a flak gun's ahead of it by the shell's flight), else idle at the sky ahead
            Vector3? sky = null;
            if (tr.Alive && Craft != null && Craft.Visible)
            {
                float far = p.DistanceTo(Craft.GlobalPosition);
                if (flak && far < 850) sky = Craft.GlobalPosition + Craft.Velocity * (far / 450);
                else if (gepard) foreach ((Vector3 ff, Vector3 _, float _) in _net.Flak) if (ff.DistanceTo(p) < 15) sky = Craft.GlobalPosition;
            }
            if (sky is { } up)
            {
                Vector3 to = up - turret.Origin;
                float want = Mathf.Atan2(to.X, -to.Z), wantLift = Mathf.Atan2(to.Y, new Vector2(to.X, to.Z).Length());
                float ease = Mathf.Min(1, (float)GetProcessDeltaTime() * 4);
                tr.SkyYaw = tr.SkyOn ? Mathf.LerpAngle(tr.SkyYaw, want, ease) : turretYaw;
                tr.SkyLift = tr.SkyOn ? Mathf.Lerp(tr.SkyLift, wantLift, ease) : lift;
                tr.SkyOn = true;
            }
            else if (!flak) tr.SkyOn = false; // a flak gun stays as it last pointed
            if (tr.SkyOn)
            {
                turret = new Transform3D(new Basis(Vector3.Up, -tr.SkyYaw), turret.Origin);
                lift = Mathf.Clamp(tr.SkyLift, -0.1f, 1.45f);
            }
            if (flak)
            {
                Draw("FlakMount", turret);
                Draw("FlakGun", turret * new Transform3D(new Basis(Vector3.Right, lift), new Vector3(0, 0.35f, 0)));
                continue;
            }
            if (gepard)
            {
                // its guns ride high, and the search radar turns while it lives
                Draw("GepardTurret", turret);
                Draw("GepardGun", turret * new Transform3D(new Basis(Vector3.Right, Mathf.Max(lift, 0.35f)), new Vector3(0, 0.6f, 0.1f)));
                Draw("GepardRadar", turret * new Transform3D(new Basis(Vector3.Up, tr.Alive ? _clock * 3.5f + tr.Platoon : 0), new Vector3(0, 1.75f, 1.4f)));
                continue;
            }
            Draw(tr.Kind + "Turret", turret);
            Draw(tr.Kind + "Gun", turret * new Transform3D(new Basis(Vector3.Right, lift), Vector3.Zero));
        }
        foreach (string k in Kinds)
        {
            _alive[k].VisibleInstanceCount = Math.Min(count[k], _alive[k].InstanceCount);
            _dead[k].VisibleInstanceCount = Math.Min(countDead[k], _dead[k].InstanceCount);
        }

        UpdatePlayers();
        UpdateFx();
        UpdateMarkers();
    }

    /// <summary>How a vehicle at p heading yaw sits on the ground: tilted the way the ground under its tracks slopes.</summary>
    private Basis OnGround(Vector3 p, float yaw)
    {
        Vector3 f = new Vector3(Mathf.Sin(yaw), 0, -Mathf.Cos(yaw)), r = new Vector3(-f.Z, 0, f.X);
        float H(Vector3 d) => _terrain.HeightAt(p.X + d.X, p.Z + d.Z);
        Vector3 ahead = (f * 5 + Vector3.Up * (H(f * 2.5f) - H(f * -2.5f))).Normalized();
        Vector3 right = (r * 3 + Vector3.Up * (H(r * 1.5f) - H(r * -1.5f))).Normalized();
        Vector3 up = right.Cross(ahead).Normalized();
        return new Basis(ahead.Cross(up).Normalized(), up, -ahead);
    }

    /// <summary>True while the overview camera is on: every platoon gets a label you can read from 3 km up.</summary>
    public bool Overview;
    private readonly Dictionary<int, Label3D> _markers = new();

    private void UpdateMarkers()
    {
        HashSet<int> seen = new HashSet<int>();
        if (Overview)
        {
            Dictionary<int, (Vector3 P, int N)> sum = new Dictionary<int, (Vector3 P, int N)>();
            foreach (Track tr in _tracks.Values)
                if (tr.Alive) { sum.TryGetValue(tr.Platoon, out (Vector3 P, int N) s); sum[tr.Platoon] = (s.P + tr.Now, s.N + 1); }
            foreach (UnitView u in _net.Units.Values)
            {
                if (u.Kind is "Player" or "Ifv") continue;
                Vector3 p = sum.TryGetValue(u.Id, out (Vector3 P, int N) s) && s.N > 0 ? s.P / s.N : new Vector3(u.X, _terrain.HeightAt(u.X, u.Z), u.Z);
                if (!_markers.TryGetValue(u.Id, out Label3D l))
                {
                    l = new Label3D { Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true, PixelSize = 0.0012f, FontSize = 22,
                        NoDepthTest = true, OutlineSize = 8, OutlineModulate = new Color(0, 0, 0, 0.8f), RenderPriority = 10 };
                    AddChild(l);
                    _markers[u.Id] = l;
                }
                l.Text = $"{(u.Assaulter ? "ASSAULT" : u.Kind == "Log" ? "TRUCK" : u.Kind.ToUpperInvariant())} {u.Call}{(u.Strength < 99.5f ? $"  {u.Strength:0}%" : "")}";
                l.Modulate = SideColor(u.Side).Lightened(0.25f);
                l.GlobalPosition = p + new Vector3(0, 25, 0);
                seen.Add(u.Id);
            }
            foreach (PlayerView pl in _net.Players.Values)
            {
                int key = -1000 - pl.Id;
                if (!_markers.TryGetValue(key, out Label3D l))
                {
                    l = new Label3D { Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true, PixelSize = 0.0012f, FontSize = 24,
                        NoDepthTest = true, OutlineSize = 8, OutlineModulate = new Color(0, 0, 0, 0.8f), RenderPriority = 11 };
                    AddChild(l);
                    _markers[key] = l;
                }
                bool mine = pl.Client == _net.MyId;
                l.Text = mine ? "▼ YOU" : $"▼ {pl.Name}";
                l.Modulate = mine ? new Color(1f, 0.9f, 0.3f) : new Color(0.7f, 0.9f, 1f);
                l.GlobalPosition = pl.Seat >= 3 && Craft != null ? Craft.GlobalPosition + new Vector3(0, 25, 0) : new Vector3(pl.X, _terrain.HeightAt(pl.X, pl.Z) + 25, pl.Z);
                seen.Add(key);
            }
        }
        foreach (int id in new List<int>(_markers.Keys))
            if (!seen.Contains(id)) { _markers[id].QueueFree(); _markers.Remove(id); }
    }

    private void UpdatePlayers()
    {
        HashSet<int> seen = new HashSet<int>();
        foreach (PlayerView p in _net.Players.Values)
        {
            bool aboard = p.Seat >= 3;
            if (p.Client == _net.MyId || p.Seat is 1 or 2 || (aboard && (Craft == null || !Craft.Visible))) continue;
            seen.Add(p.Id);
            // the kit's weapon shows: rifle, machine gun, medic, leader, anti-tank
            string look = p.Kit switch { "mg" => "Mg", "medic" => "Medic", "leader" => "Leader", "at" => "AtMan", "shield" => "ShieldMan", "sniper" => "Sniper", _ => "Inf" };
            if (_players.TryGetValue(p.Id, out (Node3D Node, Label3D Label) had) && _playerLook.TryGetValue(p.Id, out string was0) && was0 != look)
            {
                ((MeshInstance3D)had.Node).Mesh = MeshFor(look);
                _playerLook[p.Id] = look;
            }
            if (!_players.TryGetValue(p.Id, out (Node3D Node, Label3D Label) v))
            {
                _playerLook[p.Id] = look;
                MeshInstance3D node = new MeshInstance3D { Mesh = MeshFor(look), MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.4f, 0.75f, 1f), VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true } };
                Label3D label = new Label3D { Text = p.Name, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Position = new Vector3(0, 2.4f, 0), FontSize = 48, PixelSize = 0.01f };
                node.AddChild(label);
                AddChild(node);
                _players[p.Id] = v = (node, label);
            }
            if (aboard)
            {
                // aboard the dropship: placed in its frame (the cockpit and door guns where they are; others where they walk)
                Vector3 local = p.Seat is 3 or 4 or 5 or 8 ? CraftController.Station(p.Seat) : new Vector3(p.X, p.Y, p.Z);
                Vector3 was = _aboard.TryGetValue(p.Id, out Vector3 w) && w.DistanceTo(local) < 5 ? w.Lerp(local, 0.3f) : local;
                _aboard[p.Id] = was;
                float yaw = p.Seat switch { 3 or 8 => 0, 4 => Mathf.Pi / 2, 5 => -Mathf.Pi / 2, _ => -p.Yaw };
                v.Node.GlobalTransform = Craft.GlobalTransform * new Transform3D(Basis.FromEuler(new Vector3(0, yaw, 0)), was);
            }
            else
            {
                _aboard.Remove(p.Id);
                Vector3 target = new Vector3(p.X, p.Y, p.Z);
                v.Node.Position = v.Node.Position.DistanceTo(target) > 20 ? target : v.Node.Position.Lerp(target, 0.3f);
                bool lying = p.Down || p.Bleed >= 0 || p.Stance == 2;
                v.Node.Rotation = lying && !p.Down && p.Bleed < 0 ? new Vector3(-Mathf.Pi / 2, -p.Yaw, 0) : new Vector3(0, -p.Yaw, lying ? Mathf.Pi / 2 : 0); // dead or downed: on his side; prone: face down, head forward
                v.Node.Scale = !lying && p.Stance == 1 ? new Vector3(1, 0.68f, 1) : Vector3.One; // crouching
            }
            // the shield bearer's force field, up while he is on his feet on foot
            bool field = p.Kit == "shield" && !p.Down && p.Bleed < 0 && p.Seat == 0;
            Node3D ff = v.Node.GetNodeOrNull<Node3D>("Field");
            if (field && ff == null) { ff = ForceField.Make(0.8f); ff.Name = "Field"; v.Node.AddChild(ff); }
            if (ff != null) ff.Visible = field;
            v.Label.Text = p.Down ? $"{p.Name} (down)" : p.Name;
            v.Label.Visible = false; // the helmet display names them (HelmetHud)
        }
        foreach (int id in new List<int>(_players.Keys))
            if (!seen.Contains(id)) { _players[id].Node.QueueFree(); _players.Remove(id); _playerLook.Remove(id); }
    }

    // ------------------------------------------------------------------ hit boxes (the server's SegHit, same shapes)

    private readonly List<(int Id, int Side, string Kind, Vector3 P, float Yaw, int Stance)> _boxes = new();

    /// <summary>The local player's feet (null while mounted or down) and the players' vehicle (position, yaw clockwise from north).</summary>
    public Vector3? LocalPlayer;
    public (Vector3 P, float Yaw)? LocalVehicle;

    /// <summary>Draws every hit box (F3).</summary>
    public bool ShowHitboxes;

    /// <summary>Everything a round can hit, where it is drawn this frame: bodies (by body id), players and the vehicle (-1).</summary>
    private void CollectBoxes()
    {
        _boxes.Clear();
        foreach ((int id, Track tr) in _tracks) if (tr.Alive && tr.Ride < 0) _boxes.Add((id, tr.Side, tr.Kind, tr.Now, tr.Yaw, tr.Stance));
        foreach (PlayerView p in _net.Players.Values)
            if (p.Client != _net.MyId && p.Seat == 0 && !p.Down) _boxes.Add((-1, 0, "Player", new Vector3(p.X, p.Y, p.Z), p.Yaw, p.Bleed >= 0 ? 2 : p.Stance));
        if (LocalPlayer is { } me) _boxes.Add((-1, 0, "Player", me, 0, 0));
        if (LocalVehicle is { } v) _boxes.Add((-1, 0, "Ifv", v.P, v.Yaw, 0));
    }

    /// <summary>
    /// What a ray from o along dir first meets, for picking (the debug camera): any body, alive or fallen, any player on
    /// foot, or the vehicle, by its server entity id, and where. Null when it meets nothing within range.
    /// </summary>
    public (int Entity, Vector3 At)? Pick(Vector3 o, Vector3 dir, float range = 6000)
    {
        Vector3 b = o + dir * range;
        float best = 2f;
        int id = -1;
        void Try(int entity, string kind, Vector3 p, float yaw, int stance = 0)
        {
            float t = SegHit(kind, p, yaw, o, b, stance);
            if (t >= 0 && t < best) (best, id) = (t, entity);
        }
        foreach ((int bid, Track tr) in _tracks) Try(bid, tr.Kind, tr.Now, tr.Yaw, tr.Alive ? tr.Stance : 2);
        foreach (PlayerView p in _net.Players.Values)
        {
            if (p.Seat != 0 || p.Down) continue;
            Try(p.Id, "Player", p.Client == _net.MyId && LocalPlayer is { } mine ? mine : new Vector3(p.X, p.Y, p.Z), 0);
        }
        foreach (VehicleView veh in _net.Vehicles.Values)
            Try(veh.Id, "Ifv", LocalVehicle?.P ?? new Vector3(veh.X, veh.Y, veh.Z), LocalVehicle?.Yaw ?? veh.Yaw);
        return id < 0 ? null : (id, o.Lerp(b, best));
    }

    /// <summary>Where an entity Pick can return is drawn now (on the ground under it), or null when it is gone.</summary>
    public Vector3? Locate(int entity)
    {
        if (_tracks.TryGetValue(entity, out Track tr)) return tr.Now;
        if (_net.Players.TryGetValue(entity, out PlayerView p))
            return p.Client == _net.MyId && LocalPlayer is { } mine ? mine : new Vector3(p.X, p.Y, p.Z);
        if (_net.Vehicles.TryGetValue(entity, out VehicleView veh)) return LocalVehicle?.P ?? new Vector3(veh.X, veh.Y, veh.Z);
        return null;
    }

    private static (Vector3 Half, float Up) BoxOf(string kind) => kind switch
    {
        "Tank" => (new Vector3(1.7f, 1.2f, 3.3f), 1.2f),
        "Art" => (new Vector3(1.6f, 1.5f, 3.4f), 1.5f),
        "Ifv" => (new Vector3(1.75f, 1.05f, 3.3f), 1.3f),
        _ => (new Vector3(1.2f, 1.2f, 3.1f), 1.2f),
    };

    private static bool IsSoldier(string kind) => kind is "Inf" or "Player";

    /// <summary>Where along a→b (0..1) it first enters the hit box of kind at p facing yaw, or -1 (the server's SegHit).</summary>
    public static float SegHit(string kind, Vector3 p, float yaw, Vector3 a, Vector3 b, int stance = 0)
    {
        if (IsSoldier(kind))
        {
            if (stance < 2) return SegCapsule(a, b, p + new Vector3(0, 0.25f, 0), p + new Vector3(0, stance == 1 ? 0.9f : 1.6f, 0), 0.4f);
            Vector3 ahead = new Vector3(Mathf.Sin(yaw), 0, -Mathf.Cos(yaw)) * 0.75f;
            return SegCapsule(a, b, p - ahead + new Vector3(0, 0.2f, 0), p + ahead + new Vector3(0, 0.25f, 0), 0.3f);
        }
        (Vector3 h, float up) = BoxOf(kind);
        float s = Mathf.Sin(yaw), c = Mathf.Cos(yaw);
        Vector3 L(Vector3 q)
        {
            Vector3 r = q - p;
            return new Vector3(r.X * c + r.Z * s, r.Y - up, -r.X * s + r.Z * c);
        }
        return SegBox(L(a), L(b), h);
    }

    private static float SegBox(Vector3 a, Vector3 b, Vector3 h)
    {
        float t0 = 0, t1 = 1;
        Vector3 d = b - a;
        for (int k = 0; k < 3; k++)
        {
            float o = a[k];
            float v = d[k];
            float e = h[k];
            if (Math.Abs(v) < 1e-6f)
            {
                if (o < -e || o > e) return -1;
                continue;
            }
            float ta = (-e - o) / v;
            float tb = (e - o) / v;
            if (ta > tb) (ta, tb) = (tb, ta);
            t0 = Math.Max(t0, ta);
            t1 = Math.Min(t1, tb);
            if (t0 > t1) return -1;
        }
        return t0;
    }

    private static float SegCapsule(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, float r)
    {
        Vector3 d1 = q1 - p1;
        Vector3 d2 = q2 - p2;
        Vector3 rr = p1 - p2;
        float a = d1.Dot(d1);
        float e = d2.Dot(d2);
        float f = d2.Dot(rr);
        if (a < 1e-9f) return p1.DistanceSquaredTo(p2 + d2 * Math.Clamp(f / e, 0, 1)) <= r * r ? 0 : -1;
        float c = d1.Dot(rr);
        float b = d1.Dot(d2);
        float den = a * e - b * b;
        float s = den > 1e-9f ? Math.Clamp((b * f - c * e) / den, 0, 1) : 0;
        float t = (b * s + f) / e;
        if (t < 0) { t = 0; s = Math.Clamp(-c / a, 0, 1); }
        else if (t > 1) { t = 1; s = Math.Clamp((b - c) / a, 0, 1); }
        float dist2 = (p1 + d1 * s).DistanceSquaredTo(p2 + d2 * t);
        if (dist2 > r * r) return -1;
        return Math.Max(0, s - Mathf.Sqrt(r * r - dist2) / Mathf.Sqrt(a));
    }

    /// <summary>
    /// The nearest enemy body a ray hits within maxDist, by the hit boxes: soldiers as upright capsules, vehicles as boxes the
    /// size of their models. Returns the body id (or -1) and the distance.
    /// </summary>
    public (int Body, float Dist) RayHit(Vector3 o, Vector3 dir, float maxDist, int mySide)
    {
        int best = -1;
        float bt = 2f;
        Vector3 b = o + dir * maxDist;
        foreach ((int id, Track tr) in _tracks)
        {
            if (!tr.Alive || tr.Ride >= 0 || tr.Side == mySide) continue;
            float t = SegHit(tr.Kind, tr.Now, tr.Yaw, o, b, tr.Stance);
            if (t >= 0 && t < bt) { bt = t; best = id; }
        }
        return (best, best >= 0 ? bt * maxDist : maxDist);
    }

    // ------------------------------------------------------------------ rounds

    /// <summary>A stretch of a round's flight to draw for a moment (Life seconds).</summary>
    private sealed class Streak { public Vector3 A, B; public float T0, Life, Width; public Color C; }
    private readonly List<Streak> _streaks = new();

    /// <summary>A round the server fired (an AI's), flown here too so it can be seen: it stops at the ground or a hit box.</summary>
    private sealed class Shell { public Vector3 P, V; public float Age; public string Kind; public int Side; }
    private readonly List<Shell> _shells = new();

    /// <summary>Where the newest round the server fired left from, and where it was headed (for the harness camera).</summary>
    public (Vector3 From, Vector3 Toward)? LastLaunch;

    /// <summary>Rounds in flight and tracer streaks drawn this frame (for the harness log).</summary>
    public int ShellsInFlight => _shells.Count;
    public int TracersDrawn => _tracerMesh.VisibleInstanceCount;
    private static readonly Vector3 Gravity = new(0, -9.8f, 0);
    /// <summary>Bolts (rifles, machine guns, tank guns) fly straight; rockets and shells fall.</summary>
    private static bool Bolt(string kind) => kind is "rifle" or "tank";
    /// <summary>Heavy weapons charging up: where, since when, for how long, whose.</summary>
    private readonly List<(Vector3 P, float T0, float Life, int Side)> _charges = new();

    /// <summary>Where along a..b a round coming in from outside meets a shield bearer's dome about p (the server's ShieldHit), or -1.</summary>
    private static float ShieldHit(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 o = a - p, d = b - a;
        float qa = d.Dot(d), qb = o.Dot(d), qc = o.Dot(o) - ForceField.R * ForceField.R;
        if (qc <= 0 || qb >= 0 || qa < 1e-9f) return -1;
        float disc = qb * qb - qa * qc;
        if (disc < 0) return -1;
        float t = (-qb - Mathf.Sqrt(disc)) / qa;
        return t <= 1 ? t : -1;
    }

    private void UpdateFx()
    {
        float dt = _serverStep; // server time: stands still while it is paused, moves by a frame per step
        Vector3 eyeAt = GetViewport().GetCamera3D()?.GlobalPosition ?? Vector3.Zero;
        foreach (FxView fx in _net.NewFx)
        {
            if (fx.Kind == "charge")
            {
                // a heavy weapon charging up: it glows for VX seconds, then fires
                _charges.Add((fx.P + Vector3.Up * 1.4f, _clock, Math.Max(0.3f, fx.V.X), fx.Side));
                _sounds.Play("charge", fx.P);
                continue;
            }
            // it went off fx.Lead before the newest round of its message: it has flown that far already
            float lead = Math.Clamp(fx.Lead, 0, 1);
            Vector3 fall = Bolt(fx.Kind) ? Vector3.Zero : Gravity;
            _shells.Add(new Shell { P = fx.P + fx.V * lead + fall * (0.5f * lead * lead), V = fx.V + fall * lead, Age = lead, Kind = fx.Kind, Side = fx.Side });
            _sounds.Play(fx.Kind switch { "rifle" => "rifle", "rocket" => "pop", _ => "cannon" }, fx.P);
            if (fx.Kind is "tank" or "art" or "rocket") _smoke.Puff(fx.P + fx.V.Normalized() * 2, fx.V.Normalized() * 5 + Vector3.Up, 0.8f, 3.5f, 2.2f, new Color(0.75f, 0.73f, 0.7f, 0.5f));
            if (fx.Kind != "art") LastLaunch = (fx.P, fx.P + fx.V * 0.4f);
        }
        _net.NewFx.Clear();
        CollectBoxes();
        for (int i = _shells.Count - 1; i >= 0; i--)
        {
            Shell s = _shells[i];
            Vector3 a = s.P;
            Vector3 fall = Bolt(s.Kind) ? Vector3.Zero : Gravity; // bolts fly straight
            Vector3 b = a + s.V * dt + fall * (0.5f * dt * dt);
            float len = a.DistanceTo(b);
            float best = 2f;
            int n = Math.Max(1, (int)Math.Ceiling(len / 8));
            for (int k = 1; k <= n; k++)
            {
                Vector3 q = a.Lerp(b, k / (float)n);
                if (q.Y < _terrain.HeightAt(q.X, q.Z)) { best = (k - 0.5f) / n; break; }
            }
            Vector3 mid = (a + b) * 0.5f;
            float reach = len * 0.5f + 8;
            foreach ((int Id, int Side, string Kind, Vector3 P, float Yaw, int Stance) box in _boxes)
            {
                if (box.Side == s.Side || box.P.DistanceSquaredTo(mid) > reach * reach) continue;
                float t = SegHit(box.Kind, box.P, box.Yaw, a, b, box.Stance);
                if (t >= 0 && t < best) best = IsSoldier(box.Kind) && _terrain.HitsLip(box.P, a, b, t) ? Math.Max(0, t - 0.9f / Math.Max(1, len)) : t;
            }
            float wall = _terrain.SegObstacle(a, b);
            if (wall >= 0 && wall < best) best = wall;
            bool onDome = false;
            // the shield bearers' domes stop the enemy's rounds (as on the server: ShieldHit)
            if (s.Side != 0)
                foreach (PlayerView pl in _net.Players.Values)
                {
                    if (pl.Kit != "shield" || pl.Down || pl.Bleed >= 0 || pl.Seat != 0) continue;
                    float sh = ShieldHit(pl.Client == _net.MyId && LocalPlayer is { } mine ? mine : new Vector3(pl.X, pl.Y, pl.Z), a, b);
                    if (sh >= 0 && sh < best) { best = sh; onDome = true; }
                }
            s.Age += dt;
            Vector3 end = best <= 1 ? a.Lerp(b, best) : b;
            Color col = s.Kind is "art" or "rocket" ? new Color(1f, 0.75f, 0.35f) : s.Side == 0 ? new Color(0.6f, 0.8f, 1f) : new Color(1f, 0.55f, 0.4f);
            _streaks.Add(new Streak { A = a, B = end, T0 = _clock, Life = s.Kind == "art" ? 0.5f : s.Kind == "rocket" ? 0.6f : s.Kind == "tank" ? 0.25f : s.Side == 1 ? 0.18f : 0.08f, Width = s.Kind == "art" ? 0.3f : s.Kind == "rocket" ? 0.22f : s.Kind == "tank" ? 0.2f : 0.1f, C = col });
            if (best > 1)
            {
                // bolts: fat and bright, to be seen coming; the enemy's rifle and machine gun bolts long glowing darts
                (float w, float l) = s.Kind == "art" ? (0.7f, 2.2f) : s.Kind == "rocket" ? (0.3f, 1.4f) : s.Kind == "tank" ? (0.6f, 4f) : s.Side == 1 ? (0.34f, 6f) : (0.22f, 2.6f);
                _bolts.Add((b, s.V, s.Kind is "art" or "rocket" ? "art" : s.Side == 0 ? "blue" : "red", w, l));
            }
            if (s.Kind == "rocket")
                for (float d = 0; d < a.DistanceTo(end); d += 4) _smoke.Puff(a.Lerp(end, d / Math.Max(0.1f, a.DistanceTo(end))), Vector3.Up * 0.3f, 0.25f, 1.1f, 2.5f, new Color(0.85f, 0.83f, 0.8f, 0.55f)); // its trail
            if (best <= 1)
            {
                if (s.Kind == "art") SpawnBlast(end, 0, 14);
                else if (s.Kind is "tank" or "rocket") SpawnBlast(end, 0, 4);
                else if (onDome) _smoke.Puff(end, Vector3.Zero, 0.15f, 0.9f, 0.25f, new Color(0.4f, 0.85f, 1f, 0.9f)); // a splash of light on the dome
                else if (eyeAt.DistanceTo(end) < 500) _smoke.Puff(end, Vector3.Up * 1.5f, 0.15f, 0.7f, 0.7f, new Color(0.55f, 0.47f, 0.36f, 0.6f)); // it kicks up the dirt
                _shells.RemoveAt(i);
                continue;
            }
            s.P = b;
            s.V += fall * dt;
            if (s.Age > 15 || s.P.Y < -100) _shells.RemoveAt(i);
        }

        // trails: tubes that fade, and the rounds: glowing slugs; both grow with distance so they can be seen from far off
        Camera3D cam = GetViewport().GetCamera3D();
        Vector3 eye = cam?.GlobalPosition ?? Vector3.Zero;
        float Far(Vector3 p) => Math.Max(1, eye.DistanceTo(p) / 60);
        _streaks.RemoveAll(t => _clock - t.T0 > t.Life);
        int shown = 0;
        foreach (Streak t in _streaks)
        {
            if (shown >= _tracerMesh.InstanceCount) break;
            Vector3 d = t.B - t.A;
            float len = d.Length();
            if (len < 0.01f) continue;
            Vector3 mid = (t.A + t.B) * 0.5f;
            float alpha = Math.Clamp(1 - (_clock - t.T0) / (t.Life + 0.001f), 0, 1);
            _tracerMesh.SetInstanceTransform(shown, new Transform3D(Along(d / len, t.Width * Far(mid), len), mid));
            _tracerMesh.SetInstanceColor(shown++, new Color(t.C.R, t.C.G, t.C.B, 0.7f * alpha));
        }
        _tracerMesh.VisibleInstanceCount = shown;
        Dictionary<string, int> bolts = new Dictionary<string, int>();
        foreach ((string cls, Color _) in BoltColors) bolts[cls] = 0;
        foreach ((Vector3 p, Vector3 v, string cls, float w, float l) in _bolts)
        {
            MultiMesh mm = _boltMesh[cls];
            int i = bolts[cls];
            if (i >= mm.InstanceCount || v.LengthSquared() < 1e-6f) continue;
            float k = Far(p);
            Vector3 dir = v.Normalized();
            mm.SetInstanceTransform(i, new Transform3D(Along(dir, w * k, l * k), p - dir * (l * k * 0.5f)));
            bolts[cls] = i + 1;
        }
        foreach ((string cls, int n) in bolts) _boltMesh[cls].VisibleInstanceCount = n;
        // charging weapons: a glow that swells until it fires (drawn as a bolt pointing up, growing)
        _charges.RemoveAll(c => _clock - c.T0 > c.Life);
        foreach ((Vector3 p, float t0, float life, int side) in _charges)
        {
            MultiMesh mm = _boltMesh["art"];
            int i = bolts["art"];
            if (i >= mm.InstanceCount) break;
            float f = Math.Clamp((_clock - t0) / life, 0, 1);
            float k = Far(p) * (0.4f + 1.2f * f) * (1 + 0.15f * MathF.Sin(_clock * 40));
            mm.SetInstanceTransform(i, new Transform3D(Along(Vector3.Up, 0.9f * k, 0.9f * k), p));
            bolts["art"] = i + 1;
            _boltMesh["art"].VisibleInstanceCount = i + 1;
        }
        BoltsDrawn = _bolts.Count;
        _bolts.Clear();

        _lines.ClearSurfaces();
        if (ShowHitboxes)
        {
            _lines.SurfaceBegin(Mesh.PrimitiveType.Lines);
            foreach ((int Id, int Side, string Kind, Vector3 P, float Yaw, int Stance) box in _boxes) DrawBox(box.Kind, box.P, box.Yaw, box.Stance, box.Side == 0 ? new Color(0.4f, 0.7f, 1f) : new Color(1f, 0.45f, 0.35f));
            _lines.SurfaceEnd();
        }

        for (int i = _blasts.Count - 1; i >= 0; i--)
        {
            (MeshInstance3D m, float t0) = _blasts[i];
            float age = _clock - t0;
            if (age < 0) { m.Visible = false; continue; }
            m.Visible = true;
            if (age > 0.22f) { m.QueueFree(); _blasts.RemoveAt(i); continue; }
            float sc = 1 + age * 9;
            m.Scale = new Vector3(sc, sc, sc);
            ((StandardMaterial3D)m.MaterialOverride).AlbedoColor = new Color(1, 0.85f, 0.5f, Math.Clamp(1 - age / 0.22f, 0, 1) * 0.9f);
        }
    }

    /// <summary>A hit box as lines: the box of a vehicle, or a soldier's capsule as a box around it.</summary>
    private void DrawBox(string kind, Vector3 p, float yaw, int stance, Color col)
    {
        (Vector3 h, float up) = IsSoldier(kind) ? stance switch { 0 => (new Vector3(0.4f, 0.875f, 0.4f), 0.925f), 1 => (new Vector3(0.4f, 0.625f, 0.4f), 0.675f), _ => (new Vector3(0.3f, 0.3f, 1.05f), 0.25f) } : BoxOf(kind);
        float s = Mathf.Sin(yaw), c = Mathf.Cos(yaw);
        Vector3 W(float x, float y, float z) => p + new Vector3(x * c - z * s, y + up, x * s + z * c);
        Vector3[] corners = new Vector3[8];
        for (int k = 0; k < 8; k++) corners[k] = W((k & 1) == 0 ? -h.X : h.X, (k & 2) == 0 ? -h.Y : h.Y, (k & 4) == 0 ? -h.Z : h.Z);
        _lines.SurfaceSetColor(col);
        foreach ((int i, int j) in Edges)
        {
            _lines.SurfaceSetColor(col);
            _lines.SurfaceAddVertex(corners[i]);
            _lines.SurfaceSetColor(col);
            _lines.SurfaceAddVertex(corners[j]);
        }
    }

    private static readonly (int, int)[] Edges = [(0, 1), (2, 3), (4, 5), (6, 7), (0, 2), (1, 3), (4, 6), (5, 7), (0, 4), (1, 5), (2, 6), (3, 7)];

    /// <summary>A burst at p, delay seconds from now: a short flash, then earth thrown up (a shell, radius 14) or a puff of smoke (4), and dust that hangs.</summary>
    public void SpawnBlast(Vector3 p, float delay, float radius)
    {
        _sounds.Play(radius > 8 ? "blast" : "pop", p);
        _smoke.Burst(p, radius);
        MeshInstance3D m = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = radius / 4, Height = radius / 2 },
            Position = p,
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, AlbedoColor = new Color(1, 0.6f, 0.2f, 0.8f) },
            Visible = false,
        };
        AddChild(m);
        _blasts.Add((m, _clock + delay));
    }

    /// <summary>A stretch of one of the local player's rounds, drawn for a moment; where it hit something, the cannon flashes.</summary>
    public void LocalTracer(Vector3 a, Vector3 b, bool cannon, bool impact)
    {
        _streaks.Add(new Streak { A = a, B = b, T0 = _clock, Life = cannon ? 0.25f : 0.15f, Width = cannon ? 0.12f : 0.05f, C = cannon ? new Color(1, 0.9f, 0.4f) : new Color(1, 1, 0.7f) });
        if (!impact) _bolts.Add((b, b - a, "local", cannon ? 0.35f : 0.12f, cannon ? 3f : 1.8f));
        if (cannon && impact) SpawnBlast(b, 0, 4);
    }

    /// <summary>A basis that lays a unit mesh standing on Y (a cylinder or sphere) along dir: width w, length l.</summary>
    private static Basis Along(Vector3 dir, float w, float l)
    {
        Vector3 side = dir.Cross(Math.Abs(dir.Y) > 0.99f ? Vector3.Right : Vector3.Up).Normalized();
        Vector3 up = side.Cross(dir);
        return new Basis(side * w, dir * l, up * w);
    }

    /// <summary>Rounds drawn as glowing slugs last frame (for the harness log).</summary>
    public int BoltsDrawn { get; private set; }
}
