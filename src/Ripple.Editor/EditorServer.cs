using System.Net;
using System.Net.WebSockets;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Ripple.Core;
using Ripple.Language;
using Ripple.Runtime;

namespace Ripple.Editor;

/// <summary>
/// The visual editor's backend (section 7): graph and fragment APIs and a WebSocket that
/// streams live values. Listens on loopback only, since it can write files.
/// </summary>
public sealed partial class EditorServer : IAsyncDisposable
{
    private readonly WebApplication _app;

    public string Url { get; }
    public ProgramHost Host { get; }

    /// <summary>Code intelligence for the editor (CODE_EDITING_SPEC), rebuilt after every reload.</summary>
    public LanguageService Language { get; }

    private EditorServer(WebApplication app, ProgramHost host, string url, LanguageService language)
    {
        _app = app;
        Host = host;
        Url = url;
        Language = language;
    }

    /// <summary>Starts the editor on <c>http://localhost:{port}</c>. Port 0 picks a free port.</summary>
    public static async Task<EditorServer> StartAsync(ProgramHost host, int port)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ApplicationName = typeof(EditorServer).Assembly.GetName().Name });
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(o => o.Listen(IPAddress.Loopback, port));
        WebApplication app = builder.Build();
        // The page and its scripts change with the toolchain; never let a browser run a stale copy.
        app.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-cache";
            await next();
        });
        app.UseWebSockets();
        LanguageService language = new LanguageService(new HostLanguageContext(host));
        host.Reloaded += _ => language.Rebuild();
        _ = Task.Run(() => language.WarmUpAsync()); // so the first real request is not slow
        Map(app, host, language);
        await app.StartAsync();

        string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new EditorServer(app, host, address.Replace("127.0.0.1", "localhost"), language);
    }

    public Task StopAsync() => _app.StopAsync();

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    // ------------------------------------------------------------------ routes

    /// <summary>A fragment name: a declaration's name, or words separated by single spaces (a reaction's key, a definition part).</summary>
    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*( [A-Za-z_][A-Za-z0-9_]*)*$")]
    private static partial Regex FragmentName();

    private static void Map(WebApplication app, ProgramHost host, LanguageService language)
    {
        EditorSelection selection = new EditorSelection();
        // A host (e.g. a game's debug camera) picks an entity; every open editor page inspects it.
        app.MapPost("/api/select", async (HttpRequest request) =>
        {
            JsonNode? body;
            try { body = await JsonNode.ParseAsync(request.Body); }
            catch (JsonException) { body = null; }
            if (body?["entity"] is not JsonValue v || !v.TryGetValue<int>(out int id))
                return Results.BadRequest(new { error = "Expected { \"entity\": N }." });
            long seq = selection.Select(id);
            return Results.Json(new { seq, entity = id });
        });
        app.MapGet("/api/graph", () => Results.Json(GraphDto(host)));
        app.MapGet("/api/slice/{variable}", (string variable) =>
            VariableSlice.Build(host.LatestAnalysis, variable) is { } slice ? Results.Json(slice) : Results.NotFound());

        // Which program this editor shows. Other editors on this machine (a game server's, each client's) probe nearby ports
        // for it, so they can link to each other; it is the one route readable from another origin, and it says nothing else.
        app.MapGet("/api/identity", (HttpContext context) =>
        {
            context.Response.Headers.AccessControlAllowOrigin = "*";
            return Results.Json(new { program = Path.GetFileName(host.Directory), port = context.Connection.LocalPort, frame = host.Runtime.FrameCount });
        });

        app.MapGet("/api/fragments/{name}", (string name) =>
        {
            if (!FragmentName().IsMatch(name)) return BadName(name);
            string path = FragmentPath(host, name);
            return File.Exists(path)
                ? Results.Json(new { name, text = File.ReadAllText(path) })
                : Results.NotFound(new { error = $"No fragment '{name}'." });
        });

        app.MapPut("/api/fragments/{name}", async (string name, HttpRequest request) =>
        {
            if (!FragmentName().IsMatch(name)) return BadName(name);
            string path = FragmentPath(host, name);
            if (!File.Exists(path)) return Results.NotFound(new { error = $"No fragment '{name}'." });
            string? body = await ReadTextBody(request);
            if (body is null) return Results.BadRequest(new { error = "Expected a JSON body { \"text\": \"...\" }." });
            await File.WriteAllTextAsync(path, body);
            string? renamedTo = FollowKey(host, name);
            return Results.Json(ReloadDto(host.Reload(), renamedTo));
        });

        app.MapPost("/api/fragments", async (HttpRequest request) =>
        {
            JsonNode? json = await JsonNode.ParseAsync(request.Body);
            string? name = json?["name"]?.GetValue<string>();
            string? text = json?["text"]?.GetValue<string>();
            if (name is null || !FragmentName().IsMatch(name)) return BadName(name ?? "");
            string path = FragmentPath(host, name);
            if (File.Exists(path)) return Results.Conflict(new { error = $"Fragment '{name}' already exists." });
            await File.WriteAllTextAsync(path, text ?? "");
            string? renamedTo = FollowKey(host, name);
            return Results.Json(ReloadDto(host.Reload(), renamedTo), statusCode: StatusCodes.Status201Created);
        });

        app.MapDelete("/api/fragments/{name}", (string name) =>
        {
            if (!FragmentName().IsMatch(name)) return BadName(name);
            string path = FragmentPath(host, name);
            if (!File.Exists(path)) return Results.NotFound(new { error = $"No fragment '{name}'." });
            File.Delete(path);
            return Results.Json(ReloadDto(host.Reload()));
        });

        app.MapGet("/api/frames", () =>
        {
            IReadOnlyList<FrameTrace> traces = host.Runtime.Traces;
            return Results.Json(new
            {
                paused = host.Runtime.Paused,
                frames = traces.Select(t => new FrameSummary(t.Frame, t.DurationMs)),
            });
        });

        app.MapGet("/api/frames/{n:long}", (long n) =>
            host.Runtime.FindTrace(n) is { } trace
                ? Results.Text(TraceJson(trace, host.Runtime.Record(n)).ToJsonString(), "application/json")
                : Results.NotFound(new { error = $"Frame {n} is not in the trace buffer (it keeps the last {TraceBuffer.DefaultCapacity} frames)." }));

        app.MapGet("/api/values", (string? names) =>
        {
            JsonObject values = new JsonObject();
            foreach (string name in (names ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                values[name] = host.Runtime.VariableJson(name);
            return Results.Json(new { frame = host.Runtime.FrameCount, values });
        });

        app.Map("/api/live", async context =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync();
            await new LiveSession(host, socket, selection).RunAsync(context.RequestAborted);
        });

        HistoryRoutes.Map(app, host);
        LanguageRoutes.Map(app, host, language, name => FragmentName().IsMatch(name));

        // Unknown API routes are 404 for every method (rather than 405 from the static-file route below).
        app.Map("/api/{**rest}", () => Results.NotFound(new { error = "No such API endpoint." }));

        app.MapGet("/{**path}", (string? path) => StaticAsset(string.IsNullOrEmpty(path) ? "index.html" : path));
    }

    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    /// <summary>A frame trace with its instant detail: happenings, invocations by depth, settled values (TRIGGERS_SPEC 7.5).</summary>
    private static JsonObject TraceJson(FrameTrace trace, FrameRecord? record)
    {
        JsonObject json = JsonSerializer.SerializeToNode(trace, WebJson)!.AsObject();
        foreach ((string? key, JsonNode? value) in HistoryRoutes.TraceJson(trace, record))
            if (!json.ContainsKey(key)) json[key] = value?.DeepClone();
        return json;
    }

    private static IResult BadName(string name) =>
        Results.BadRequest(new { error = $"'{name}' is not a valid fragment name: use a C# identifier (letters, digits, underscore)." });

    private static string FragmentPath(ProgramHost host, string name) => Path.Combine(host.Directory, name + ".cs");

    private static async Task<string?> ReadTextBody(HttpRequest request)
    {
        try
        {
            JsonNode? json = await JsonNode.ParseAsync(request.Body);
            return json?["text"]?.GetValue<string>();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static object GraphDto(ProgramHost host)
    {
        ProgramGraph graph = host.LatestAnalysis.Graph;
        return new
        {
            program = Path.GetFileName(host.Directory),
            version = host.Version,
            nodes = graph.Nodes,
            edges = graph.Edges,
            order = graph.Order,
            groups = graph.Groups,
            loops = graph.Loops.Select(l => new { path = l.Path, links = l.Links.Select(k => new { variable = k.Variable, reaction = k.Reaction }) }),
            fragments = graph.Fragments,
            diagnostics = host.AllDiagnostics.Select(DiagnosticDto.From),
        };
    }

    private static object ReloadDto(ReloadResult result, string? renamedTo = null) => new
    {
        success = result.Success,
        version = result.Version,
        diagnostics = result.Diagnostics.Select(DiagnosticDto.From),
        renamedTo,
    };

    /// <summary>
    /// A reaction's file is named after its key, and a definition part's after its variable and entity set (REACTIONS_SPEC
    /// 10): after a write that changed one, the file moves to its new name. Returns the new name, or null if it stays.
    /// </summary>
    private static string? FollowKey(ProgramHost host, string name)
    {
        ProgramAnalysis analysis = Analyzer.Analyze(ProgramSource.FromDirectory(host.Directory));
        if (!analysis.ExpectedFragmentNames.TryGetValue(name, out string? expected) || expected == name || !FragmentName().IsMatch(expected)) return null;
        bool keyed = analysis.ReactionIn(name) is not null || analysis.Definitions.Values.Any(d => d.Parts.Any(p => p.Fragment == name));
        string target = FragmentPath(host, expected);
        if (!keyed || File.Exists(target)) return null;
        File.Move(FragmentPath(host, name), target);
        return expected;
    }

    // ------------------------------------------------------------------ static files (embedded)

    private static readonly Assembly Self = typeof(EditorServer).Assembly;

    private static IResult StaticAsset(string path)
    {
        if (path.Contains("..")) return Results.NotFound();
        string resource = "Ripple.Editor.wwwroot." + path.Replace('/', '.');
        Stream? stream = Self.GetManifestResourceStream(resource);
        if (stream is null) return Results.NotFound();
        string type = Path.GetExtension(path) switch
        {
            ".html" => "text/html; charset=utf-8",
            ".js" => "text/javascript; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".svg" => "image/svg+xml",
            _ => "application/octet-stream",
        };
        return Results.Stream(stream, type);
    }
}

/// <summary>The entity a host last asked the editor to show (POST /api/select); each pick has a new Seq.</summary>
internal sealed class EditorSelection
{
    private long _seq;
    private int _entity;

    public long Select(int entity)
    {
        lock (this)
        {
            _entity = entity;
            return ++_seq;
        }
    }

    public (long Seq, int Entity) Current
    {
        get { lock (this) return (_seq, _entity); }
    }
}
