using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using LiteNetLib;
using Vector3 = Godot.Vector3;

namespace Battalion;

/// <summary>A body (soldier, tank, gun, truck) as the server last sent it.</summary>
public sealed class BodyView
{
    public int Id;
    public string Kind = "";
    public int Side;
    /// <summary>It slides from (FromX, FromZ, FromYaw) to (X, Z, Yaw) over the server's tick.</summary>
    public float X, Z, Yaw, FromX, FromZ, FromYaw;
    public bool Alive;
    public int Platoon;
    /// <summary>A soldier's stance: 0 standing, 1 crouching, 2 prone; what he has in his hands (the server's Arms).</summary>
    public int Stance;
    public string Arms = "Rifle";
    /// <summary>The truck (body) he sits on (-1: none), and on which seat.</summary>
    public int Ride = -1, Seat;
    /// <summary>When it fell (battle time; only the fallen have it).</summary>
    public float FellT;
    /// <summary>Where a tank's or SPG's turret points (clockwise from north) and its barrel's elevation.</summary>
    public float Turret, Gun;
}

/// <summary>
/// The server's clock (Ripple.Net's "$clock"): the frame it shows (its editor's cursor: live, paused, played back or
/// sought), its mode and its time scale.
/// </summary>
public sealed class ServerClock
{
    public long Cursor = -1, Head = -1;
    public string Mode = "live";
    public float Speed = 1, DeltaTime = 0.05f;
    /// <summary>Time runs on the server (live or playback); otherwise it stands still or moves by steps and seeks.</summary>
    public bool Running => Mode is "live" or "playback" or "loop";
    /// <summary>Counts the jumps: the frame on screen went back, or forward by more than a few frames at once.</summary>
    public int Jumps;
}

public sealed class UnitView
{
    public int Id;
    public string Kind = "", Plan = "", Node = "", Why = "", Trigger = "";
    public int Side;
    public float X, Z, Strength, Supply;
    /// <summary>Its platoon's number and its own letter (3B); whether its platoon storms towns.</summary>
    public string Call = "";
    public bool Assaulter;
    /// <summary>How many rounds it has left, and with full supply; what a truck carries, of how much (0: not a truck).</summary>
    public int Shots, MaxShots;
    public float Cargo, CargoMax;
    /// <summary>The truck unit it rides (-1: on foot).</summary>
    public int Ride = -1;

    public string Name => $"{(Assaulter ? "ASSAULT" : Kind == "Log" ? "TRUCK" : Kind.ToUpperInvariant())} {Call}".TrimEnd();
    /// <summary>Its ammo as shown for a picked unit ("ammo 62%, 124 shots"; a truck: "carries 240 of 400 supply"); empty when it uses none.</summary>
    public string Ammo => CargoMax > 0 ? $"carries {Cargo:0} of {CargoMax:0} supply" : MaxShots > 0 ? $"ammo {100f * Shots / MaxShots:0}%, {Shots:N0} rounds" : "";
}

/// <summary>An objective as an inspected battalion weighed it (the server's NetGoalMark).</summary>
public sealed record GoalMarkView(float X, float Z, string Kind, string Mode, float Score, bool Chosen, string Terms);

/// <summary>An inspected battalion's last decision (the server's NetDecision), for the debug overlay.</summary>
public sealed class DecisionView
{
    public int Unit, Lead, Side;
    public string Kind = "", GoalMode = "", GoalKind = "", Plan = "", Node = "", Why = "", Trigger = "";
    public float Strength, X, Z, GoalX, GoalZ, DestX, DestZ;
    public bool HasGoal, HasDest;
    public int[] Squads = [];
    public string[] Chain = [];
    public string[] Recent = [];
    public GoalMarkView[] Goals = [];
}

public sealed class PlayerView
{
    public int Id, Client, Seat, Vehicle;
    public string Name = "";
    public float X, Y, Z, Yaw, Pitch, Health;
    public bool Down;
    // the newest rangefinder mark (LaserSeq 0: none yet)
    public int LaserSeq;
    public Godot.Vector3 LaserFrom, LaserTo;
    public float LaserDistance;
    /// <summary>Godot's ticks (ms) when the laser mark last changed: a mark that keeps changing is being held on its spot.</summary>
    public ulong LaserAt;
    // the newest ping (PingSeq 0: none yet)
    public int PingSeq;
    public Godot.Vector3 PingPoint;
    // downed: seconds before he bleeds out (-1: not downed), who drags him (a client id, -1); his kit, and whether he leads the squad
    public float Bleed = -1;
    public int Dragger = -1;
    public string Kit = "rifle";
    public bool Leader;
    /// <summary>On foot: 0 standing, 1 crouching, 2 prone.</summary>
    public int Stance;
}

public sealed class VehicleView
{
    public int Id, Driver = -1, Gunner = -1;
    public float X, Y, Z, Yaw, TurretYaw, TurretPitch, Health;
    public bool Down;
}

/// <summary>The players' dropship as the server last sent it (Godot's angles; Pilot, GunL, GunR: client ids, -1 free).</summary>
public sealed class CraftView
{
    public int Id, Pilot = -1, GunL = -1, GunR = -1, ChinGunner = -1;
    public Godot.Vector3 Position, Velocity;
    public float Yaw, Pitch, Roll, GunLYaw, GunLPitch, GunRYaw, GunRPitch, ChinYaw, ChinPitch, Hp = 100;
    public int Chin, Rockets, Flares, Lock;
    public bool Lost, Loading;
    /// <summary>Godot's ticks (ms) when it arrived.</summary>
    public ulong At;
}

public sealed class MapView
{
    public int W, H, Seed;
    public float HexMeters, LevelMeters = 9, HillMeters;
    public byte[] Elev;
    public bool[] Forest, River, Lake, Bridge, Road;
    public string[] Feat;
    public int[] RoadLinks, Entries;
    public float StartX, StartZ;
}

public sealed class StrategyNodeView
{
    public int Id, Tile, Size;
    public int Side = -1;
    /// <summary>Per side: the hexes of the cheapest truck route back to that side's supply (empty: none), and its effort (-1: none).</summary>
    public int[][] SupplyPath = [];
    public float[] SupplyCost = [];
    public string Kind = "";
    /// <summary>1: a point worth fighting over; 2 ("fire"): a position to shoot at Target from; 3 ("staging"): a position
    /// to attack the tier-2 Target from; 0 ("supply"): an entry road. Above: metres above Target; Cover: what a position has.</summary>
    public int Tier, Target = -1;
    public float Height, Above;
    public string Cover = "";
    /// <summary>An assault point's shortest walk in to its Target (hexes).</summary>
    public int[] Approach = [];
    /// <summary>The side whose territory it stands in (-1: neither).</summary>
    public int Owner = -1;
}

public sealed class FxView
{
    public long Seq;
    /// <summary>How long before the newest round in the same message it went off (server seconds): how far it has flown.</summary>
    public float Lead;
    public float T;
    public string Kind = "";
    public int Side;
    public Vector3 P, V;
}

/// <summary>
/// The connection to a Ripple game server (Ripple.Net): sends this client's state and actions, and keeps the latest copy
/// of every replicated variable (the server's Net* globals and tables).
/// </summary>
public sealed class NetClient : INetEventListener
{
    private const byte Welcome = 1, Globals = 2, Tables = 3, State = 10, Action = 11;
    private readonly NetManager _net;
    private NetPeer _server;

    public int MyId = -1;
    public bool Connected => _server != null && _server.ConnectionState == ConnectionState.Connected;
    public string Status = "connecting";

    public MapView Map;
    public int MapVersion;
    public int[] Owner = Array.Empty<int>();
    public int OwnerVersion;
    public float SimTime;
    public int Winner = -1;
    public string[] Events = Array.Empty<string>();
    public (int Kills, int Losses, int Caps)[] Sides = Array.Empty<(int, int, int)>();
    public readonly List<FxView> NewFx = new();
    private readonly HashSet<long> _fxSeen = new();
    /// <summary>The mission's great gun (null: none).</summary>
    public GunInfo Gun;
    /// <summary>The practice areas and the gunship's pad (NetDrill), and the killhouse men's rounds.</summary>
    public DrillInfo Drill;
    /// <summary>Lasers the host keeps on itself (the UI test area's, always on one of its men), drawn and used like players' marks.</summary>
    public List<PlayerView> Fixed = new();
    /// <summary>Every rangefinder mark: the players', then the fixed ones.</summary>
    public IEnumerable<PlayerView> Lasers => System.Linq.Enumerable.Concat(Players.Values, Fixed);
    public List<DrillShotInfo> DrillShots = new();
    public EscortInfo Escort; // the escort dropship (null: none yet)
    /// <summary>The air war (NetAir): missiles in flight (where, velocity, chasing a flare), flares burning, the Gepards' latest bursts (from, to, SimTime).</summary>
    public List<(Godot.Vector3 P, Godot.Vector3 V, bool Fooled)> Missiles = new();
    public List<Godot.Vector3> FlaresBurning = new();
    /// <summary>Godot's ticks (ms) when the air war last came.</summary>
    public ulong AirAt;
    public List<(Godot.Vector3 From, Godot.Vector3 To, float T)> Flak = new();
    /// <summary>The flak guns' shells in flight: from, to (kept on the gunship), how far along (0..1) when the message came (AirAt), the whole flight's seconds.</summary>
    public List<(long Id, Godot.Vector3 From, Godot.Vector3 To, float F, float Flight)> FlakShells = new();
    public readonly ServerClock Clock = new();
    public int ClockVersion;
    /// <summary>The frame of the server's AI tick (0..9) at Clock.Cursor: bodies are (Phase + 1) / 10 of the way, 0 at 9.</summary>
    public int Phase;
    private long _lastFxSeq = -1;

    public Dictionary<int, BodyView> Bodies = new();
    public DecisionView[] Decisions = [];
    /// <summary>The server's strategy layer (NetStrategy): the points worth holding and the pathways between them.</summary>
    public StrategyNodeView[] StrategyNodes = [];
    /// <summary>Per hex: the side whose supply a truck reaches more easily (-1: neither).</summary>
    public int[] StrategyTerritory = [];
    public int StrategyVersion;
    public Dictionary<int, UnitView> Units = new();
    public Dictionary<int, PlayerView> Players = new();
    /// <summary>What the squad shares (NetMarks): the enemy bodies spotted now, and the lines drawn on the hologram maps (client, stroke id, world points).</summary>
    public HashSet<int> Spots = new();
    public List<(int Client, int Id, List<Godot.Vector3> Pts)> Strokes = new();
    public int MarksVersion;
    public Dictionary<int, VehicleView> Vehicles = new();
    public Dictionary<int, CraftView> Crafts = new();
    public int TablesVersion;
    /// <summary>Counts the server ticks: a body's slide (From → To) changed.</summary>
    public int PlacedVersion;
    /// <summary>The dead and the wrecks, by the id they had as bodies.</summary>
    public readonly Dictionary<int, BodyView> Fallen = new();
    /// <summary>The trenches, by hex.</summary>
    public readonly Dictionary<int, DugoutView> Dugouts = new();
    public int DugoutsVersion;

    /// <summary>Incremented by every message from the server.</summary>
    public int Version;

    private static readonly JsonSerializerOptions Wire = new() { IncludeFields = true };

    public NetClient(string host, int port)
    {
        _net = new NetManager(this) { AutoRecycle = true, DisconnectTimeout = 10000 };
        _net.Start();
        _net.Connect(host, port, "ripple-net-1");
        Status = $"connecting to {host}:{port}";
    }

    public void Poll() => _net.PollEvents();

    public void Stop() => _net.Stop();

    /// <summary>This client's state, as the program made it (a JSON object; it replaces the last one on the server).</summary>
    public void SendState(object state)
    {
        if (Connected) Send(State, JsonSerializer.Serialize(state, state.GetType(), Wire), DeliveryMethod.Sequenced);
    }

    /// <summary>A one-shot action, as the program made it (delivered to the server's program in exactly one frame).</summary>
    public void SendAction(object action)
    {
        if (Connected) Send(Action, JsonSerializer.Serialize(action, action.GetType(), Wire), DeliveryMethod.ReliableOrdered);
    }

    private void Send(byte kind, string json, DeliveryMethod method)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        byte[] msg = new byte[bytes.Length + 1];
        msg[0] = kind;
        bytes.CopyTo(msg, 1);
        _server.Send(msg, method);
    }

    // ------------------------------------------------------------------ incoming

    public void OnPeerConnected(NetPeer peer) { _server = peer; Status = "connected"; }

    public void OnPeerDisconnected(NetPeer peer, DisconnectInfo info) { Status = $"disconnected ({info.Reason})"; }

    public void OnNetworkError(System.Net.IPEndPoint endPoint, System.Net.Sockets.SocketError socketError) { Status = $"network error {socketError}"; }

    public void OnNetworkReceiveUnconnected(System.Net.IPEndPoint remoteEndPoint, NetPacketReader reader, UnconnectedMessageType messageType) { }

    public void OnNetworkLatencyUpdate(NetPeer peer, int latency) { }

    public void OnConnectionRequest(ConnectionRequest request) => request.Reject();

    public void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channel, DeliveryMethod deliveryMethod)
    {
        byte[] bytes = reader.GetRemainingBytes();
        if (bytes.Length < 1) return;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(new ReadOnlyMemory<byte>(bytes, 1, bytes.Length - 1));
            JsonElement root = doc.RootElement;
            switch (bytes[0])
            {
                case Welcome: MyId = root.GetProperty("id").GetInt32(); Version++; break;
                case Globals: ReadGlobals(root); Version++; break;
                case Tables: ReadTables(root); Version++; break;
            }
        }
        catch (Exception ex)
        {
            Godot.GD.PrintErr($"bad message {bytes[0]}: {ex.Message}");
        }
    }

    private static float F(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : 0;
    private static int I(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
    private static bool B(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.True;
    private static string S(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";

    private static T[] Arr<T>(JsonElement e, string name, Func<JsonElement, T> f)
    {
        if (!e.TryGetProperty(name, out JsonElement a) || a.ValueKind != JsonValueKind.Array) return Array.Empty<T>();
        T[] r = new T[a.GetArrayLength()];
        int i = 0;
        foreach (JsonElement x in a.EnumerateArray()) r[i++] = f(x);
        return r;
    }

    private void ReadGlobals(JsonElement g)
    {
        if (g.TryGetProperty("$clock", out JsonElement c) && c.ValueKind == JsonValueKind.Object)
        {
            long cursor = c.TryGetProperty("cursor", out JsonElement cv) ? cv.GetInt64() : -1;
            // back in time, or far ahead: what was flying is gone, and the rounds of that moment arrive again below
            if (Clock.Cursor >= 0 && (cursor < Clock.Cursor || cursor > Clock.Cursor + 40)) { Clock.Jumps++; _lastFxSeq = -1; _fxSeen.Clear(); }
            Clock.Cursor = cursor;
            Clock.Head = c.TryGetProperty("head", out JsonElement hv) ? hv.GetInt64() : -1;
            Clock.Mode = S(c, "mode");
            Clock.Speed = F(c, "speed");
            Clock.DeltaTime = F(c, "deltaTime");
            ClockVersion++;
        }
        if (g.TryGetProperty("Phase", out JsonElement ph) && ph.ValueKind == JsonValueKind.Number) Phase = ph.GetInt32();
        if (g.TryGetProperty("NetMap", out JsonElement m) && m.ValueKind == JsonValueKind.Object)
        {
            Map = new MapView
            {
                W = I(m, "W"), H = I(m, "H"), Seed = I(m, "Seed"), HexMeters = F(m, "HexMeters"),
                Elev = Arr(m, "Elev", x => (byte)x.GetInt32()),
                Forest = Arr(m, "Forest", x => x.GetBoolean()), River = Arr(m, "River", x => x.GetBoolean()),
                Lake = Arr(m, "Lake", x => x.GetBoolean()), Bridge = Arr(m, "Bridge", x => x.GetBoolean()), Road = Arr(m, "Road", x => x.GetBoolean()),
                Feat = Arr(m, "Feat", x => x.GetString()), RoadLinks = Arr(m, "RoadLinks", x => x.GetInt32()), Entries = Arr(m, "Entries", x => x.GetInt32()),
                StartX = F(m, "StartX"), StartZ = F(m, "StartZ"), LevelMeters = F(m, "LevelMeters"), HillMeters = F(m, "HillMeters"),
            };
            MapVersion++;
        }
        if (g.TryGetProperty("NetStrategy", out JsonElement st) && st.ValueKind == JsonValueKind.Object)
        {
            StrategyNodes = Arr(st, "Nodes", x => new StrategyNodeView
            {
                Id = I(x, "Id"), Kind = S(x, "Kind"), Tile = I(x, "Tile"), Size = I(x, "Size"), Height = F(x, "Height"), Tier = I(x, "Tier"), Target = I(x, "Target"), Above = F(x, "Above"), Cover = S(x, "Cover"), Approach = Arr(x, "Approach", p => p.GetInt32()), Owner = x.TryGetProperty("Owner", out JsonElement ow) ? ow.GetInt32() : -1, Side = x.TryGetProperty("Side", out JsonElement sd) ? sd.GetInt32() : -1,
                SupplyPath = Arr(x, "SupplyPath", p => System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(p.EnumerateArray(), h => h.GetInt32()))), SupplyCost = Arr(x, "SupplyCost", p => p.GetSingle()),
            });
            StrategyTerritory = Arr(st, "Territory", p => p.GetInt32());
            StrategyVersion++;
        }
        if (g.TryGetProperty("NetOwner", out JsonElement o) && o.ValueKind == JsonValueKind.Array)
        {
            Owner = Arr(g, "NetOwner", x => x.GetInt32());
            OwnerVersion++;
        }
        if (g.TryGetProperty("NetDecisions", out JsonElement nd) && nd.ValueKind == JsonValueKind.Array)
            Decisions = Arr(g, "NetDecisions", x => new DecisionView
            {
                Unit = I(x, "Unit"), Lead = I(x, "Lead"), Side = I(x, "Side"), Kind = S(x, "Kind"), Strength = F(x, "Strength"),
                Squads = Arr(x, "Squads", q => q.GetInt32()), X = F(x, "X"), Z = F(x, "Z"),
                GoalMode = S(x, "GoalMode"), GoalKind = S(x, "GoalKind"), GoalX = F(x, "GoalX"), GoalZ = F(x, "GoalZ"), HasGoal = B(x, "HasGoal"),
                Plan = S(x, "Plan"), Node = S(x, "Node"), Why = S(x, "Why"), Trigger = S(x, "Trigger"),
                DestX = F(x, "DestX"), DestZ = F(x, "DestZ"), HasDest = B(x, "HasDest"),
                Chain = Arr(x, "Chain", q => q.GetString()),
                Recent = Arr(x, "Recent", q => q.GetString()),
                Goals = Arr(x, "Goals", q => new GoalMarkView(F(q, "X"), F(q, "Z"), S(q, "Kind"), S(q, "Mode"), F(q, "Score"), B(q, "Chosen"), S(q, "Terms"))),
            });
        if (g.TryGetProperty("NetAir", out JsonElement air) && air.ValueKind == JsonValueKind.Object)
        {
            Godot.Vector3 P(JsonElement q) => new Godot.Vector3(F(q, "X"), F(q, "Y"), F(q, "Z"));
            AirAt = Godot.Time.GetTicksMsec();
            Missiles = new(Arr(air, "Missiles", q => (P(q.GetProperty("P")), P(q.GetProperty("V")), B(q, "Fooled"))));
            FlaresBurning = new(Arr(air, "Flares", P));
            Flak = new(Arr(air, "Flak", q => (P(q.GetProperty("From")), P(q.GetProperty("To")), F(q, "T"))));
            FlakShells = new(Arr(air, "Shells", q => (q.GetProperty("Id").GetInt64(), P(q.GetProperty("From")), P(q.GetProperty("To")), F(q, "F"), F(q, "Flight"))));
        }
        if (g.TryGetProperty("NetMarks", out JsonElement marks) && marks.ValueKind == JsonValueKind.Object)
        {
            Spots = new HashSet<int>(Arr(marks, "Spots", q => q.GetInt32()));
            Strokes = new(Arr(marks, "Strokes", q => (I(q, "Client"), I(q, "Id"), new List<Godot.Vector3>(Arr(q, "Pts", p => new Godot.Vector3(F(p, "X"), F(p, "Y"), F(p, "Z")))))));
            MarksVersion++;
        }
        if (g.TryGetProperty("NetDrill", out JsonElement drill) && drill.ValueKind == JsonValueKind.Object)
        {
            JsonElement l = drill.GetProperty("Layout");
            Drill = new DrillInfo(I(l, "Seed"), F(l, "Kx"), F(l, "Kz"), F(l, "Ux"), F(l, "Uz"), F(l, "PadX"), F(l, "PadZ"), new(Arr(l, "Walls", w => (F(w, "X0"), F(w, "Z0"), F(w, "X1"), F(w, "Z1")))));
            Godot.Vector3 P(JsonElement p) => new Godot.Vector3(F(p, "X"), F(p, "Y"), F(p, "Z"));
            DrillShots = new(Arr(drill, "Shots", s => new DrillShotInfo(F(s, "T"), P(s.GetProperty("From")), P(s.GetProperty("To")), s.GetProperty("Hit").GetBoolean())));
        }
        if (g.TryGetProperty("NetEscort", out JsonElement esc) && esc.ValueKind == JsonValueKind.Object)
        {
            Godot.Vector3 P(JsonElement p) => new Godot.Vector3(F(p, "X"), F(p, "Y"), F(p, "Z"));
            Escort = new EscortInfo(P(esc.GetProperty("P")), F(esc, "Yaw"), P(esc.GetProperty("Aim")), esc.GetProperty("Engaging").GetBoolean(),
                new(Arr(esc, "Shots", s => new EscortShotInfo(F(s, "T"), P(s.GetProperty("From")), P(s.GetProperty("To")), s.GetProperty("Rocket").GetBoolean(), F(s, "Arrive")))));
        }
        if (g.TryGetProperty("NetGun", out JsonElement gun) && gun.ValueKind == JsonValueKind.Object)
            Gun = new GunInfo(F(gun, "X"), F(gun, "Z"), F(gun, "Yaw"), F(gun, "Last"), I(gun, "Shots"), F(gun, "Hp"));
        if (g.TryGetProperty("NetStatus", out JsonElement s) && s.ValueKind == JsonValueKind.Object)
        {
            SimTime = F(s, "SimTime");
            Winner = I(s, "Winner");
            Events = Arr(s, "Events", x => x.GetString());
            Sides = Arr(s, "Sides", x => (I(x, "Kills"), I(x, "Losses"), I(x, "Caps")));
        }
        if (g.TryGetProperty("NetFx", out JsonElement fx) && fx.ValueKind == JsonValueKind.Array)
        {
            long maxSeq = _lastFxSeq;
            float newest = 0f;
            foreach (JsonElement x in fx.EnumerateArray()) newest = Math.Max(newest, F(x, "T"));
            foreach (JsonElement x in fx.EnumerateArray())
            {
                long seq = x.TryGetProperty("Seq", out JsonElement sv) && sv.ValueKind == JsonValueKind.Number ? sv.GetInt64() : 0;
                // each once: a heavy round comes twice (charging up, then fired), and rounds go off in any order
                long key = S(x, "Kind") == "charge" ? -seq : seq;
                if (seq <= _lastFxSeq - 4000 || !_fxSeen.Add(key)) continue;
                NewFx.Add(new FxView { Seq = seq, T = F(x, "T"), Lead = newest - F(x, "T"), Kind = S(x, "Kind"), Side = I(x, "Side"), P = new Vector3(F(x, "PX"), F(x, "PY"), F(x, "PZ")), V = new Vector3(F(x, "VX"), F(x, "VY"), F(x, "VZ")) });
                maxSeq = Math.Max(maxSeq, seq);
            }
            _lastFxSeq = maxSeq;
            if (_fxSeen.Count > 8000) _fxSeen.RemoveWhere(k => Math.Abs(k) < maxSeq - 4000);
        }
    }

    private void ReadTables(JsonElement root)
    {
        JsonElement t = root.GetProperty("tables");
        // the server's Placed: every body's slide over this tick (From → To, FromYaw → Yaw)
        if (t.TryGetProperty("Placed", out JsonElement bodies))
        {
            HashSet<int> seen = new HashSet<int>();
            bool moved = false;
            foreach (JsonProperty p in bodies.EnumerateObject())
            {
                int id = int.Parse(p.Name);
                seen.Add(id);
                if (!Bodies.TryGetValue(id, out BodyView b)) Bodies[id] = b = new BodyView { Id = id };
                JsonElement v = p.Value;
                float ot = b.Turret, og = b.Gun, ox = b.X, oz = b.Z, ofx = b.FromX, ofz = b.FromZ;
                b.Kind = S(v, "Kind"); b.Side = I(v, "Side"); b.Yaw = F(v, "Yaw"); b.FromYaw = F(v, "FromYaw");
                b.Alive = B(v, "Alive"); b.Platoon = I(v, "Platoon"); b.Stance = I(v, "Stance"); b.Arms = S(v, "Arms"); b.Ride = I(v, "Ride"); b.Seat = I(v, "Seat"); b.Turret = F(v, "Turret"); b.Gun = F(v, "Gun");
                if (v.TryGetProperty("To", out JsonElement to)) { b.X = F(to, "X"); b.Z = F(to, "Z"); }
                if (v.TryGetProperty("From", out JsonElement from)) { b.FromX = F(from, "X"); b.FromZ = F(from, "Z"); }
                if (b.X != ox || b.Z != oz || b.FromX != ofx || b.FromZ != ofz || b.Turret != ot || b.Gun != og) moved = true;
            }
            foreach (int id in new List<int>(Bodies.Keys)) if (!seen.Contains(id)) Bodies.Remove(id);
            if (moved) PlacedVersion++;
        }
        if (t.TryGetProperty("Fallen", out JsonElement fallen))
        {
            Fallen.Clear();
            foreach (JsonProperty p in fallen.EnumerateObject())
            {
                JsonElement v = p.Value;
                int id = int.Parse(p.Name);
                Fallen[id] = new BodyView { Id = id, Kind = S(v, "Kind"), Side = I(v, "Side"), X = F(v, "X"), Z = F(v, "Z"), FromX = F(v, "X"), FromZ = F(v, "Z"), Yaw = F(v, "Yaw"), FromYaw = F(v, "Yaw"), Turret = F(v, "Turret"), Arms = S(v, "Arms"), Stance = 2, FellT = F(v, "T") };
            }
        }
        if (t.TryGetProperty("Dugouts", out JsonElement dugouts))
        {
            Dugouts.Clear();
            foreach (JsonProperty p in dugouts.EnumerateObject())
            {
                DugoutView d = new DugoutView(I(p.Value, "Tile"), I(p.Value, "Stage"), [.. Arr(p.Value, "Posts", q => new Godot.Vector2(F(q, "X"), F(q, "Y")))], [.. Arr(p.Value, "Joined", q => q.GetBoolean())]);
                if (d.Posts.Length > 0) Dugouts[d.Tile] = d;
            }
            DugoutsVersion++;
        }
        if (t.TryGetProperty("NetUnit", out JsonElement units))
        {
            HashSet<int> seen = new HashSet<int>();
            foreach (JsonProperty p in units.EnumerateObject())
            {
                int id = int.Parse(p.Name);
                seen.Add(id);
                if (!Units.TryGetValue(id, out UnitView u)) Units[id] = u = new UnitView { Id = id };
                JsonElement v = p.Value;
                u.Kind = S(v, "Kind"); u.Side = I(v, "Side"); u.X = F(v, "X"); u.Z = F(v, "Z"); u.Strength = F(v, "Strength"); u.Supply = F(v, "Supply");
                u.Plan = S(v, "Plan"); u.Node = S(v, "Node"); u.Why = S(v, "Why"); u.Trigger = S(v, "Trigger"); u.Call = S(v, "Call"); u.Assaulter = B(v, "Assaulter");
                u.Shots = I(v, "Shots"); u.MaxShots = I(v, "MaxShots"); u.Cargo = F(v, "Cargo"); u.CargoMax = F(v, "CargoMax"); u.Ride = I(v, "Ride");
            }
            foreach (int id in new List<int>(Units.Keys)) if (!seen.Contains(id)) Units.Remove(id);
        }
        if (t.TryGetProperty("NetPlayer", out JsonElement players))
        {
            HashSet<int> seen = new HashSet<int>();
            foreach (JsonProperty p in players.EnumerateObject())
            {
                int id = int.Parse(p.Name);
                seen.Add(id);
                if (!Players.TryGetValue(id, out PlayerView pl)) Players[id] = pl = new PlayerView { Id = id };
                JsonElement v = p.Value;
                pl.Client = I(v, "Client"); pl.Name = S(v, "Name"); pl.X = F(v, "X"); pl.Y = F(v, "Y"); pl.Z = F(v, "Z"); pl.Yaw = F(v, "Yaw");
                pl.Pitch = F(v, "Pitch"); pl.Health = F(v, "Health"); pl.Down = B(v, "Down"); pl.Seat = I(v, "Seat"); pl.Vehicle = I(v, "Vehicle");
                pl.Bleed = v.TryGetProperty("Bleed", out _) ? F(v, "Bleed") : -1; pl.Dragger = v.TryGetProperty("Dragger", out _) ? I(v, "Dragger") : -1;
                pl.Kit = v.TryGetProperty("Kit", out _) ? S(v, "Kit") : "rifle"; pl.Leader = B(v, "Leader"); pl.Stance = v.TryGetProperty("Stance", out JsonElement stv) ? stv.GetInt32() : 0;
                if (v.TryGetProperty("Laser", out JsonElement mark) && mark.ValueKind == JsonValueKind.Object)
                {
                    int lseq = I(mark, "Seq");
                    if (lseq != pl.LaserSeq) pl.LaserAt = Godot.Time.GetTicksMsec();
                    pl.LaserSeq = lseq; pl.LaserDistance = F(mark, "Distance");
                    if (mark.TryGetProperty("From", out JsonElement lf)) pl.LaserFrom = new Godot.Vector3(F(lf, "X"), F(lf, "Y"), F(lf, "Z"));
                    if (mark.TryGetProperty("To", out JsonElement lt)) pl.LaserTo = new Godot.Vector3(F(lt, "X"), F(lt, "Y"), F(lt, "Z"));
                }
                if (v.TryGetProperty("Ping", out JsonElement ping) && ping.ValueKind == JsonValueKind.Object)
                {
                    pl.PingSeq = I(ping, "Seq");
                    if (ping.TryGetProperty("Point", out JsonElement pp)) pl.PingPoint = new Godot.Vector3(F(pp, "X"), F(pp, "Y"), F(pp, "Z"));
                }
            }
            foreach (int id in new List<int>(Players.Keys)) if (!seen.Contains(id)) Players.Remove(id);
        }
        if (t.TryGetProperty("NetVehicle", out JsonElement vehicles))
        {
            HashSet<int> seen = new HashSet<int>();
            foreach (JsonProperty p in vehicles.EnumerateObject())
            {
                int id = int.Parse(p.Name);
                seen.Add(id);
                if (!Vehicles.TryGetValue(id, out VehicleView vv)) Vehicles[id] = vv = new VehicleView { Id = id };
                JsonElement v = p.Value;
                vv.X = F(v, "X"); vv.Y = F(v, "Y"); vv.Z = F(v, "Z"); vv.Yaw = F(v, "Yaw"); vv.TurretYaw = F(v, "TurretYaw"); vv.TurretPitch = F(v, "TurretPitch");
                vv.Health = F(v, "Health"); vv.Down = B(v, "Down"); vv.Driver = I(v, "Driver"); vv.Gunner = I(v, "Gunner");
            }
            foreach (int id in new List<int>(Vehicles.Keys)) if (!seen.Contains(id)) Vehicles.Remove(id);
        }
        if (t.TryGetProperty("NetCraft", out JsonElement crafts))
        {
            HashSet<int> seen = new HashSet<int>();
            foreach (JsonProperty p in crafts.EnumerateObject())
            {
                int id = int.Parse(p.Name);
                seen.Add(id);
                if (!Crafts.TryGetValue(id, out CraftView k)) Crafts[id] = k = new CraftView { Id = id };
                JsonElement v = p.Value;
                k.Position = new Godot.Vector3(F(v, "X"), F(v, "Y"), F(v, "Z"));
                k.Velocity = new Godot.Vector3(F(v, "VX"), F(v, "VY"), F(v, "VZ"));
                k.Yaw = F(v, "Yaw"); k.Pitch = F(v, "Pitch"); k.Roll = F(v, "Roll");
                k.GunLYaw = F(v, "GunLYaw"); k.GunLPitch = F(v, "GunLPitch"); k.GunRYaw = F(v, "GunRYaw"); k.GunRPitch = F(v, "GunRPitch");
                k.Pilot = I(v, "Pilot"); k.GunL = I(v, "GunL"); k.GunR = I(v, "GunR");
                k.Chin = I(v, "Chin"); k.Rockets = I(v, "Rockets"); k.Flares = I(v, "Flares"); k.Hp = F(v, "Hp"); k.Lock = I(v, "Lock"); k.Lost = B(v, "Lost"); k.Loading = B(v, "Loading");
                k.ChinGunner = v.TryGetProperty("ChinGunner", out JsonElement cg) ? cg.GetInt32() : -1; k.ChinYaw = F(v, "ChinYaw"); k.ChinPitch = F(v, "ChinPitch");
                k.At = Godot.Time.GetTicksMsec();
            }
            foreach (int id in new List<int>(Crafts.Keys)) if (!seen.Contains(id)) Crafts.Remove(id);
        }
        TablesVersion++;
    }

    public PlayerView Me()
    {
        foreach (PlayerView p in Players.Values) if (p.Client == MyId) return p;
        return null;
    }
}
