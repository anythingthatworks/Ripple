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

    /// <summary>The program's [Input] that receives the connected clients (an <c>ImmutableArray</c> of a record of its own).</summary>
    public string ClientsInput { get; init; } = "Clients";

    /// <summary>Called once per loop before the frame (e.g. to pump editor work).</summary>
    public Action? BeforeFrame { get; init; }

    public TextWriter? Log { get; init; }
}

/// <summary>
/// Runs a program headless in real time as a game server (see <see cref="NetProtocol"/>). Clients connect over UDP and send
/// their state (a JSON object the program defines) and actions (JSON objects too). Every frame the host writes the list of
/// clients into the program's [Input] named by <see cref="NetHostOptions.ClientsInput"/>, one element per client:
/// <c>{ "Id": connection id, "Actions": [actions since the last frame], ...the client's last state }</c>, converted to the
/// program's own element type. It streams every [Output] variable back to all clients, from the frame on screen (the
/// editor's cursor: live, paused, stepped, sought or played back), with "$clock" first in each globals message. Actions
/// arriving while the program is not live are dropped. The protocol knows nothing about
/// what the program simulates.
/// </summary>
public sealed class NetHost : INetEventListener
{
    private readonly RippleRuntime _runtime;
    private readonly NetHostOptions _options;
    private readonly NetManager _net;
    private readonly SortedDictionary<int, JsonObject> _clients = [];
    private readonly Dictionary<int, JsonArray> _pendingActions = [];
    private readonly bool _hasClientsInput;
    private readonly HashSet<string> _outputs;
    private readonly Dictionary<string, object?> _sentGlobals = [];
    private readonly Dictionary<string, object> _sentTables = [];
    private readonly HashSet<int> _needsAllGlobals = [];
    private (long Cursor, PlaybackMode Mode, float Speed) _sentClock = (-1, PlaybackMode.Live, 1);

    private NetHost(RippleRuntime runtime, NetHostOptions options)
    {
        _runtime = runtime;
        _options = options;
        _net = new NetManager(this) { AutoRecycle = true, UpdateTime = 5, DisconnectTimeout = 10000 };
        _outputs = new HashSet<string>(runtime.Outputs, StringComparer.Ordinal);
        _hasClientsInput = runtime.Inputs.Contains(options.ClientsInput);
        if (!_hasClientsInput) options.Log?.WriteLine($"Note: the program has no [Input] named '{options.ClientsInput}', so it will not see its clients.");
    }

    /// <summary>Runs until cancelled (or <see cref="NetHostOptions.Frames"/>); returns the number of frames run.</summary>
    public static int Run(RippleRuntime runtime, NetHostOptions options, CancellationToken stop)
    {
        NetHost host = new NetHost(runtime, options);
        if (!host._net.Start(options.Port)) throw new InvalidOperationException($"Cannot listen on UDP port {options.Port}.");
        options.Log?.WriteLine($"Game server: udp://0.0.0.0:{options.Port}");
        try { return host.Loop(stop); }
        finally { host._net.Stop(); }
    }

    private int Loop(CancellationToken stop)
    {
        Stopwatch clock = Stopwatch.StartNew();
        int frames = 0;
        int ticks = 0;
        while (!stop.IsCancellationRequested && (_options.Frames is null || frames < _options.Frames))
        {
            _options.BeforeFrame?.Invoke();
            _net.PollEvents();
            if (_runtime.Advance(NextInput, scaled: false) is not null) frames++;
            // Clients see the frame on screen: live frames every SendEvery, and in the editor's playback, pause, step or
            // seek, every frame the cursor moves to (and when the mode or speed changes). Actions sent while the
            // program is not live are dropped: the past replays its own.
            (long Cursor, PlaybackMode Mode, float Speed) now = (_runtime.Cursor, _runtime.Mode, _runtime.Speed);
            bool live = now.Mode == PlaybackMode.Live;
            if (!live) foreach (JsonArray acts in _pendingActions.Values) acts.Clear();
            bool moved = now.Cursor != _sentClock.Cursor;
            if (_needsAllGlobals.Count > 0 || now.Mode != _sentClock.Mode || now.Speed != _sentClock.Speed
                || (moved && (!live || frames % _options.SendEvery == 0)))
            {
                _sentClock = now;
                Broadcast();
            }
            ticks++;
            TimeSpan due = TimeSpan.FromSeconds(ticks * _runtime.Options.DeltaTime) - clock.Elapsed;
            if (due > TimeSpan.Zero) Thread.Sleep(due);
        }
        return frames;
    }

    /// <summary>The clients as of now, each carrying the actions it sent since the last frame (delivered once), into the program's input.</summary>
    private InputState NextInput()
    {
        if (!_hasClientsInput) return InputState.Empty;
        JsonArray list = new JsonArray();
        foreach ((int id, JsonObject? state) in _clients)
        {
            JsonObject client = (JsonObject)state.DeepClone();
            client["Id"] = id;
            client["Actions"] = _pendingActions.Remove(id, out JsonArray? acts) ? acts : new JsonArray();
            list.Add(client);
        }
        _runtime.SetInputJson(_options.ClientsInput, list.ToJsonString());
        return InputState.Empty;
    }

    // ------------------------------------------------------------------ state out

    private void Broadcast()
    {
        if (_net.ConnectedPeersCount == 0) { _needsAllGlobals.Clear(); return; }
        bool newcomers = _needsAllGlobals.Count > 0;
        // the values are immutable, so only picking them needs the lock; a value is written once whoever it goes to
        List<(string Name, byte[] Json)> changedGlobals = [], allGlobals = [], changedTables = [], allTables = [];
        byte[] clock;
        long frame;
        float time;
        lock (_runtime.Sync)
        {
            // "$clock", first in every globals message: the frame on screen (the editor's cursor), the newest frame, the
            // mode (live, paused, playback, loop) and the time scale, so clients can tell time ran, stood still or jumped
            // before they read the values of that frame
            clock = JsonSerializer.SerializeToUtf8Bytes(new JsonObject
            {
                ["cursor"] = _runtime.Cursor, ["head"] = _runtime.Head, ["mode"] = _runtime.Mode.ToString().ToLowerInvariant(),
                ["speed"] = _runtime.Speed, ["deltaTime"] = _runtime.Options.DeltaTime,
            });
            (frame, time) = (_runtime.FrameCount, _runtime.Time);
            foreach ((string? name, StateStore.TableSlot? slot) in _runtime.State.Tables)
            {
                if (!_outputs.Contains(name)) continue;
                ImmutableSortedDictionary<int, object?> live = slot.Table.Live;
                bool changed = !_sentTables.TryGetValue(name, out object? sent) || !ReferenceEquals(sent, live);
                if (!changed && !newcomers) continue;
                _sentTables[name] = live;
                byte[] json = Object(w =>
                {
                    foreach ((int id, object? value) in live)
                    {
                        w.WritePropertyName(id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        JsonSerializer.Serialize(w, value, value?.GetType() ?? typeof(object), StateJson.Options);
                    }
                });
                if (changed) changedTables.Add((name, json));
                allTables.Add((name, json));
            }
            foreach ((string? name, StateStore.GlobalSlot? slot) in _runtime.State.Globals)
            {
                if (!_outputs.Contains(name)) continue;
                object? value = slot.Cell.Committed;
                bool changed = !_sentGlobals.TryGetValue(name, out object? sent) || !Equals(sent, value);
                if (!changed && !newcomers) continue;
                _sentGlobals[name] = value;
                byte[] json = JsonSerializer.SerializeToUtf8Bytes(value, value?.GetType() ?? typeof(object), StateJson.Options);
                if (changed) changedGlobals.Add((name, json));
                allGlobals.Add((name, json));
            }
        }

        byte[] Globals(List<(string Name, byte[] Json)> values) => Message(NetProtocol.Globals, Object(w =>
        {
            w.WritePropertyName("$clock");
            w.WriteRawValue(clock, skipInputValidation: true);
            foreach ((string name, byte[] json) in values) { w.WritePropertyName(name); w.WriteRawValue(json, skipInputValidation: true); }
        }));
        byte[] Tables(List<(string Name, byte[] Json)> values) => Message(NetProtocol.Tables, Object(w =>
        {
            w.WriteNumber("frame", frame);
            w.WriteNumber("time", time);
            w.WritePropertyName("clock");
            w.WriteRawValue(clock, skipInputValidation: true);
            w.WriteStartObject("tables");
            foreach ((string name, byte[] json) in values) { w.WritePropertyName(name); w.WriteRawValue(json, skipInputValidation: true); }
            w.WriteEndObject();
        }));
        byte[] changedGlobalsMsg = Globals(changedGlobals), changedTablesMsg = Tables(changedTables);
        byte[]? allGlobalsMsg = newcomers ? Globals(allGlobals) : null, allTablesMsg = newcomers ? Tables(allTables) : null;
        foreach (NetPeer? peer in _net.ConnectedPeerList)
        {
            bool all = _needsAllGlobals.Contains(peer.Id);
            peer.Send(all ? allGlobalsMsg! : changedGlobalsMsg, DeliveryMethod.ReliableOrdered);
            peer.Send(all ? allTablesMsg! : changedTablesMsg, DeliveryMethod.ReliableOrdered);
        }
        _needsAllGlobals.Clear();
    }

    /// <summary>A JSON object, its properties written by <paramref name="write"/>.</summary>
    private static byte[] Object(Action<Utf8JsonWriter> write)
    {
        using MemoryStream stream = new MemoryStream();
        using (Utf8JsonWriter writer = new Utf8JsonWriter(stream, new JsonWriterOptions { SkipValidation = true }))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }
        return stream.ToArray();
    }

    private static byte[] Message(byte kind, byte[] json)
    {
        byte[] bytes = new byte[json.Length + 1];
        bytes[0] = kind;
        json.CopyTo(bytes, 1);
        return bytes;
    }

    private static byte[] Encode(byte kind, JsonNode node) => Message(kind, Encoding.UTF8.GetBytes(node.ToJsonString()));

    // ------------------------------------------------------------------ clients in

    public void OnConnectionRequest(ConnectionRequest request) => request.AcceptIfKey(NetProtocol.Key);

    public void OnPeerConnected(NetPeer peer)
    {
        _clients[peer.Id] = new JsonObject();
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
        byte[] bytes = reader.GetRemainingBytes();
        if (bytes.Length < 1) return;
        try
        {
            string json = Encoding.UTF8.GetString(bytes, 1, bytes.Length - 1);
            switch (bytes[0])
            {
                case NetProtocol.State:
                {
                    if (JsonNode.Parse(json) is not JsonObject s || !_clients.ContainsKey(peer.Id)) return;
                    s.Remove("Id");
                    s.Remove("Actions");
                    _clients[peer.Id] = s;
                    break;
                }
                case NetProtocol.Action:
                {
                    if (JsonNode.Parse(json) is not JsonObject a) return;
                    if (!_pendingActions.TryGetValue(peer.Id, out JsonArray? list)) _pendingActions[peer.Id] = list = [];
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

/// <summary>
/// The wire format: one byte of message kind, then UTF-8 JSON (vectors as {"X":..,"Y":..,"Z":..}).
/// Server → client: Welcome {id}; Globals {name: value} (changed [Output] globals, all of them on connect);
/// Tables {frame, time, tables: {name: {entityId: value}}} (the per-entity [Output]s that changed, whole, every few frames; all of them on connect).
/// Client → server: State (a JSON object of the program's client fields, sent often, unreliable; it replaces the last one);
/// Action (a JSON object of the program's action fields, reliable; delivered in exactly one frame).
/// </summary>
public static class NetProtocol
{
    public const string Key = "ripple-net-1";
    public const byte Welcome = 1, Globals = 2, Tables = 3, State = 10, Action = 11;

    public static readonly JsonSerializerOptions Json = new() { IncludeFields = true, PropertyNameCaseInsensitive = true };
}
