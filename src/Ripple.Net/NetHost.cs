using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LiteNetLib;
using LiteNetLib.Utils;
using Ripple.Builtins;
using Ripple.Runtime;

namespace Ripple.Net;

public sealed record NetHostOptions
{
    public int Port { get; init; } = 7777;

    /// <summary>Stop after this many frames (null: until cancelled).</summary>
    public int? Frames { get; init; }

    /// <summary>Send the replicated tables every this many frames.</summary>
    public int SendEvery { get; init; } = 3;

    /// <summary>Called once per loop before the frame (e.g. to pump editor work).</summary>
    public Action? BeforeFrame { get; init; }

    public TextWriter? Log { get; init; }
}

/// <summary>
/// Runs a program headless in real time as a game server (see <see cref="NetProtocol"/>): clients connect over UDP and
/// report what they control; the host writes them into the built-in <c>Clients</c> every frame, and streams every
/// variable whose name starts with <c>Net</c> back to all clients.
/// </summary>
public sealed class NetHost : INetEventListener
{
    private readonly RippleRuntime _runtime;
    private readonly NetHostOptions _options;
    private readonly NetManager _net;
    private readonly Dictionary<int, ClientInput> _clients = [];
    private readonly Dictionary<int, List<ClientAction>> _pendingActions = [];
    private readonly Dictionary<string, object?> _sentGlobals = [];
    private readonly HashSet<int> _needsAllGlobals = [];

    private NetHost(RippleRuntime runtime, NetHostOptions options)
    {
        _runtime = runtime;
        _options = options;
        _net = new NetManager(this) { AutoRecycle = true, UpdateTime = 5, DisconnectTimeout = 10000 };
    }

    /// <summary>Runs until cancelled (or <see cref="NetHostOptions.Frames"/>); returns the number of frames run.</summary>
    public static int Run(RippleRuntime runtime, NetHostOptions options, CancellationToken stop)
    {
        var host = new NetHost(runtime, options);
        if (!host._net.Start(options.Port)) throw new InvalidOperationException($"Cannot listen on UDP port {options.Port}.");
        options.Log?.WriteLine($"Game server: udp://0.0.0.0:{options.Port}");
        try { return host.Loop(stop); }
        finally { host._net.Stop(); }
    }

    private int Loop(CancellationToken stop)
    {
        var clock = Stopwatch.StartNew();
        var frames = 0;
        var ticks = 0;
        while (!stop.IsCancellationRequested && (_options.Frames is null || frames < _options.Frames))
        {
            _options.BeforeFrame?.Invoke();
            _net.PollEvents();
            if (_runtime.Advance(NextInput, scaled: false) is not null)
            {
                frames++;
                if (frames % _options.SendEvery == 0 || _needsAllGlobals.Count > 0) Broadcast();
            }
            ticks++;
            var due = TimeSpan.FromSeconds(ticks * _runtime.Options.DeltaTime) - clock.Elapsed;
            if (due > TimeSpan.Zero) Thread.Sleep(due);
        }
        return frames;
    }

    /// <summary>The clients as of now, each carrying the actions it sent since the last frame (delivered once).</summary>
    private InputState NextInput()
    {
        var list = _clients.Values.OrderBy(c => c.Id).Select(c =>
            _pendingActions.Remove(c.Id, out var acts) ? c with { Actions = [.. acts] } : c with { Actions = ImmutableArray<ClientAction>.Empty })
            .ToImmutableArray();
        return InputState.Empty.WithClients(list);
    }

    // ------------------------------------------------------------------ state out

    private void Broadcast()
    {
        if (_net.ConnectedPeersCount == 0) { _needsAllGlobals.Clear(); return; }
        byte[] tables;
        var globals = new JsonObject();
        var all = new JsonObject();
        lock (_runtime.Sync)
        {
            var t = new JsonObject { ["frame"] = _runtime.FrameCount, ["time"] = _runtime.Time };
            var tablesNode = new JsonObject();
            foreach (var (name, slot) in _runtime.State.Tables)
            {
                if (!name.StartsWith("Net", StringComparison.Ordinal)) continue;
                var rows = new JsonObject();
                foreach (var (id, value) in slot.Table.Live) rows[id.ToString()] = StateJson.ToNode(value);
                tablesNode[name] = rows;
            }
            t["tables"] = tablesNode;
            tables = Encode(NetProtocol.Tables, t);

            foreach (var (name, slot) in _runtime.State.Globals)
            {
                if (!name.StartsWith("Net", StringComparison.Ordinal)) continue;
                var value = slot.Cell.Committed;
                var changed = !_sentGlobals.TryGetValue(name, out var sent) || !Equals(sent, value);
                if (changed || _needsAllGlobals.Count > 0)
                {
                    var node = StateJson.ToNode(value);
                    if (changed) { globals[name] = node; _sentGlobals[name] = value; }
                    all[name] = node?.DeepClone();
                }
            }
        }

        var changedMsg = globals.Count > 0 ? Encode(NetProtocol.Globals, globals) : null;
        var allMsg = _needsAllGlobals.Count > 0 ? Encode(NetProtocol.Globals, all) : null;
        foreach (var peer in _net.ConnectedPeerList)
        {
            if (allMsg is not null && _needsAllGlobals.Contains(peer.Id)) peer.Send(allMsg, DeliveryMethod.ReliableOrdered);
            else if (changedMsg is not null) peer.Send(changedMsg, DeliveryMethod.ReliableOrdered);
            peer.Send(tables, DeliveryMethod.ReliableOrdered);
        }
        _needsAllGlobals.Clear();
    }

    private static byte[] Encode(byte kind, JsonNode node)
    {
        var json = Encoding.UTF8.GetBytes(node.ToJsonString());
        var bytes = new byte[json.Length + 1];
        bytes[0] = kind;
        json.CopyTo(bytes, 1);
        return bytes;
    }

    // ------------------------------------------------------------------ clients in

    public void OnConnectionRequest(ConnectionRequest request) => request.AcceptIfKey(NetProtocol.Key);

    public void OnPeerConnected(NetPeer peer)
    {
        _clients[peer.Id] = new ClientInput(peer.Id, $"player{peer.Id}", default, default, 0, 0, 0, 0, ImmutableArray<ClientAction>.Empty);
        _needsAllGlobals.Add(peer.Id);
        peer.Send(Encode(NetProtocol.Welcome, new JsonObject { ["id"] = peer.Id }), DeliveryMethod.ReliableOrdered);
        _options.Log?.WriteLine($"Client {peer.Id} connected from {peer.Address}:{peer.Port}");
    }

    public void OnPeerDisconnected(NetPeer peer, DisconnectInfo info)
    {
        _clients.Remove(peer.Id);
        _pendingActions.Remove(peer.Id);
        _options.Log?.WriteLine($"Client {peer.Id} disconnected ({info.Reason})");
    }

    public void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channel, DeliveryMethod method)
    {
        var bytes = reader.GetRemainingBytes();
        if (bytes.Length < 1) return;
        try
        {
            var json = Encoding.UTF8.GetString(bytes, 1, bytes.Length - 1);
            switch (bytes[0])
            {
                case NetProtocol.State:
                {
                    var s = JsonSerializer.Deserialize<ClientState>(json, NetProtocol.Json);
                    if (s is null || !_clients.TryGetValue(peer.Id, out var old)) return;
                    _clients[peer.Id] = old with
                    {
                        Name = s.Name ?? old.Name, Position = s.Position, Velocity = s.Velocity,
                        Yaw = s.Yaw, Pitch = s.Pitch, AimYaw = s.AimYaw, AimPitch = s.AimPitch,
                    };
                    break;
                }
                case NetProtocol.Action:
                {
                    var a = JsonSerializer.Deserialize<ClientAction>(json, NetProtocol.Json);
                    if (a is null) return;
                    if (!_pendingActions.TryGetValue(peer.Id, out var list)) _pendingActions[peer.Id] = list = [];
                    list.Add(a);
                    break;
                }
            }
        }
        catch (JsonException ex)
        {
            _options.Log?.WriteLine($"Client {peer.Id} sent bad data: {ex.Message}");
        }
    }

    public void OnNetworkError(System.Net.IPEndPoint endPoint, System.Net.Sockets.SocketError socketError) =>
        _options.Log?.WriteLine($"Network error {socketError} with {endPoint}");

    public void OnNetworkReceiveUnconnected(System.Net.IPEndPoint remoteEndPoint, NetPacketReader reader, UnconnectedMessageType messageType) { }

    public void OnNetworkLatencyUpdate(NetPeer peer, int latency) { }
}

/// <summary>A client's continuous state message.</summary>
public sealed record ClientState(string? Name, System.Numerics.Vector3 Position, System.Numerics.Vector3 Velocity, float Yaw, float Pitch, float AimYaw, float AimPitch);

/// <summary>
/// The wire format: one byte of message kind, then UTF-8 JSON (vectors as {"X":..,"Y":..,"Z":..}).
/// Server → client: Welcome {id}; Globals {name: value} (changed <c>Net*</c> globals, all of them on connect);
/// Tables {frame, time, tables: {name: {entityId: value}}} (every <c>Net*</c> component table, every few frames).
/// Client → server: State (<see cref="ClientState"/>, sent often, unreliable); Action (<see cref="ClientAction"/>, reliable).
/// </summary>
public static class NetProtocol
{
    public const string Key = "ripple-net-1";
    public const byte Welcome = 1, Globals = 2, Tables = 3, State = 10, Action = 11;

    public static readonly JsonSerializerOptions Json = new() { IncludeFields = true, PropertyNameCaseInsensitive = true };
}
