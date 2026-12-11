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
    public int Pose;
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
    public int Id, Pilot = -1, GunL = -1, GunR = -1;
    public Godot.Vector3 Position, Velocity;
    public float Yaw, Pitch, Roll, GunLYaw, GunLPitch, GunRYaw, GunRPitch;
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
    /// <summary>The side whose supply is easier to reach: the side it starts on (-1: neither).</summary>
    public int Lean = -1;
    public float[] SupplyCost = [];
    public string Kind = "";
    public float Height, Prominence;
}

/// <summary>The best approach for Side to move from point From to its neighbour To (Kind "attack" across the front, else "defend"): hexes from From to To, out of To's sight where it can be.</summary>
public sealed class StrategyAttackView
{
    public int From, To, Side;
    public string Kind = "";
    public float Cost, Exposed;
    public int[] Path = [];
}

public sealed class StrategyEdgeView
{
    public int A, B;
    public string Kind = "";
    public float Meters, Cost;
    public int[] Path = [];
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
    public readonly ServerClock Clock = new();
    public int ClockVersion;
    /// <summary>The frame of the server's AI tick (0..9) at Clock.Cursor: bodies are (Phase + 1) / 10 of the way, 0 at 9.</summary>
    public int Phase;
    private long _lastFxSeq = -1;

    public Dictionary<int, BodyView> Bodies = new();
    public DecisionView[] Decisions = [];
    /// <summary>The server's strategy layer (NetStrategy): the points worth holding and the pathways between them.</summary>
    public StrategyNodeView[] StrategyNodes = [];
    public StrategyEdgeView[] StrategyEdges = [];
    /// <summary>The starting front: pairs of neighbouring hexes (a, b, a, b, ...) across the border between blue's ground and red's.</summary>
    public int[] StrategyFront = [];
    public StrategyAttackView[] StrategyAttacks = [];
    public int StrategyVersion;
    public Dictionary<int, UnitView> Units = new();
    public Dictionary<int, PlayerView> Players = new();
    public Dictionary<int, VehicleView> Vehicles = new();
    public Dictionary<int, CraftView> Crafts = new();
    public int TablesVersion;
    /// <summary>Counts the server ticks: a body's slide (From → To) changed.</summary>
    public int PlacedVersion;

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
            if (Clock.Cursor >= 0 && (cursor < Clock.Cursor || cursor > Clock.Cursor + 40)) { Clock.Jumps++; _lastFxSeq = -1; }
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
                Id = I(x, "Id"), Kind = S(x, "Kind"), Tile = I(x, "Tile"), Size = I(x, "Size"), Height = F(x, "Height"), Prominence = F(x, "Prominence"), Side = x.TryGetProperty("Side", out JsonElement sd) ? sd.GetInt32() : -1,
                SupplyPath = Arr(x, "SupplyPath", p => System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(p.EnumerateArray(), h => h.GetInt32()))), Lean = x.TryGetProperty("Lean", out JsonElement ln) ? ln.GetInt32() : -1, SupplyCost = Arr(x, "SupplyCost", p => p.GetSingle()),
            });
            StrategyEdges = Arr(st, "Edges", x => new StrategyEdgeView
            {
                A = I(x, "A"), B = I(x, "B"), Kind = S(x, "Kind"), Meters = F(x, "Meters"), Cost = F(x, "Cost"), Path = Arr(x, "Path", p => p.GetInt32()),
            });
            StrategyFront = Arr(st, "Front", p => p.GetInt32());
            StrategyAttacks = Arr(st, "Attacks", x => new StrategyAttackView
            {
                From = I(x, "From"), To = I(x, "To"), Side = I(x, "Side"), Kind = S(x, "Kind"), Cost = F(x, "Cost"), Exposed = F(x, "Exposed"), Path = Arr(x, "Path", p => p.GetInt32()),
            });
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
                if (seq <= _lastFxSeq) continue;
                NewFx.Add(new FxView { Seq = seq, T = F(x, "T"), Lead = newest - F(x, "T"), Kind = S(x, "Kind"), Side = I(x, "Side"), P = new Vector3(F(x, "PX"), F(x, "PY"), F(x, "PZ")), V = new Vector3(F(x, "VX"), F(x, "VY"), F(x, "VZ")) });
                maxSeq = Math.Max(maxSeq, seq);
            }
            _lastFxSeq = maxSeq;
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
                float ox = b.X, oz = b.Z, ofx = b.FromX, ofz = b.FromZ;
                b.Kind = S(v, "Kind"); b.Side = I(v, "Side"); b.Yaw = F(v, "Yaw"); b.FromYaw = F(v, "FromYaw");
                b.Alive = B(v, "Alive"); b.Platoon = I(v, "Platoon"); b.Pose = I(v, "Pose");
                if (v.TryGetProperty("To", out JsonElement to)) { b.X = F(to, "X"); b.Z = F(to, "Z"); }
                if (v.TryGetProperty("From", out JsonElement from)) { b.FromX = F(from, "X"); b.FromZ = F(from, "Z"); }
                if (b.X != ox || b.Z != oz || b.FromX != ofx || b.FromZ != ofz) moved = true;
            }
            foreach (int id in new List<int>(Bodies.Keys)) if (!seen.Contains(id)) Bodies.Remove(id);
            if (moved) PlacedVersion++;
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
                u.Plan = S(v, "Plan"); u.Node = S(v, "Node"); u.Why = S(v, "Why"); u.Trigger = S(v, "Trigger");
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
                if (v.TryGetProperty("Laser", out JsonElement mark) && mark.ValueKind == JsonValueKind.Object)
                {
                    pl.LaserSeq = I(mark, "Seq"); pl.LaserDistance = F(mark, "Distance");
                    if (mark.TryGetProperty("From", out JsonElement lf)) pl.LaserFrom = new Godot.Vector3(F(lf, "X"), F(lf, "Y"), F(lf, "Z"));
                    if (mark.TryGetProperty("To", out JsonElement lt)) pl.LaserTo = new Godot.Vector3(F(lt, "X"), F(lt, "Y"), F(lt, "Z"));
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
