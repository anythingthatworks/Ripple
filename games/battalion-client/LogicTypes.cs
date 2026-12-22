using System.Collections.Immutable;
using V2 = System.Numerics.Vector2;
using V3 = System.Numerics.Vector3;

namespace Battalion.Logic;

// The host's copies of the types the client's Ripple program (logic/) declares for its inputs and outputs. Ripple converts
// between the two by shape: same record, same property names. When a type changes in logic/, change it here too (a field
// missing on one side is left at its default, not an error).

// ---- inputs (the host writes them)
public sealed record MouseState(V2 Delta, bool Left, bool Right, bool Captured, float Wheel = 0, bool Thumb = false, bool Alt = false);

public sealed record BodyReport(V3 Player, V3 PlayerVelocity, bool OnFloor, V3 Eye, V3 Vehicle, V3 VehicleVelocity,
    float VehicleYaw, float HullPitch, float HullRoll, V3 Turret, V3 Muzzle, V3 MuzzleDir,
    V3 Craft, V3 CraftVelocity, float CraftYaw, float CraftPitch, float CraftRoll, float CraftAgl, V3 Aboard,
    V3 ViewDir, V3 GunMuzzle, V3 GunDir);

public sealed record PlayerInfo(bool Exists, int Seat, float Health, bool Down, float Bleed = -1, int Dragger = -1, string Kit = "rifle");
public sealed record Mate(int Client, string Name, V3 Position, string Kit, float Health, float Bleed, bool Down, int Seat, bool Leader, int Dragger);
public sealed record VehicleInfo(bool Exists, int Id, V3 Position, float Yaw, float Health, bool Down, int Driver, int Gunner);
public sealed record CraftInfo(bool Exists, int Id, V3 Position, float Yaw, int Pilot, int GunL, int GunR, int Chin = 0, int Rockets = 0, int Flares = 0,
    float Hp = 100, int Lock = 0, bool Lost = false, bool Loading = false, int ChinGunner = -1);
public sealed record Lase(int Client, string Name, V3 Point);
public sealed record SideInfo(int Kills, int Losses, int Caps, int Platoons);
public sealed record EnemyBody(int Id, string Kind, V3 Position);

public sealed record ServerView(bool Connected, int MyId, int MapSeed, float StartX, float StartZ, float Width, float Depth, float SimTime, int Winner,
    PlayerInfo Me, VehicleInfo Vehicle, ImmutableArray<SideInfo> Sides, ImmutableArray<string> Events, ImmutableArray<EnemyBody> Enemies,
    CraftInfo Craft, ImmutableArray<Lase> Lases, ImmutableArray<Mate> Mates, ImmutableArray<int> Spots, float UiX = 0, float UiZ = 0, float KillX = 0, float KillZ = 0);

public sealed record WaterMap(int W, int H, float HexMeters, ImmutableArray<bool> Blocked);
public sealed record RayQuery(long Id, string Kind, V3 From, V3 Dir, float Range, int Target);
public sealed record RayHit(RayQuery Query, float Distance, int Body, string BodyKind);
public sealed record HostArgs(string Name, string Bot, string Kit = "", bool UiTest = false);

// ---- outputs (the host reads them)
public sealed record PlayerCmd(V3 Velocity, bool Jump, float Yaw, float Pitch, bool OnFoot, int Tool, int Frame, bool Pinned, V3 PinAt, float Eye = 1.62f, V2 Sway = default);
public sealed record HoloCmd(bool Out, V2 Cursor, bool Drawing, V2 Center = default, float Zoom = 1, float Yaw = 0, float Tilt = 0.75f);
public sealed record RigView(ImmutableArray<int> Mags, int In, int Cap, int Pouches, float Reload, bool Check = false);
public sealed record CraftCmd(bool Fly, V3 Velocity, float Yaw, float Pitch, float Roll, int Seat, float GunYaw, float GunPitch, float ViewPitch = 0);
public sealed record VehicleCmd(bool Drive, bool Gun, float Speed, float Yaw, float TurretYaw, float TurretPitch);
public sealed record CameraCmd(string Mode, float PlayerFov, float GunnerFov, float ChaseYaw);
public sealed record Place(float At, float X, float Z);
public sealed record Tracer(V3 From, V3 To, bool Cannon, bool Impact);
public sealed record Volley(float At, ImmutableArray<Tracer> Lines);
public sealed record HudView(string Text, string Center, bool HitMark, float Flash, string Events, string Feed = "", V3 Cross = default);
public sealed record ClientAction(string Kind, long Target, V3 Point, V3 Direction, float Value);
public sealed record Sent(float At, ImmutableArray<ClientAction> Actions);
public sealed record ClientState(string Name, V3 Position, V3 Velocity, float Yaw, float Pitch, float AimYaw, float AimPitch, float Roll, string Kit = "rifle", int Stance = 0);
