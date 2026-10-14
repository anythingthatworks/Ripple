using System.Net;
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
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ApplicationName = typeof(EditorServer).Assembly.GetName().Name });
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(o => o.Listen(IPAddress.Loopback, port));
        var app = builder.Build();
        // The page and its scripts change with the toolchain; never let a browser run a stale copy.
        app.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-cache";
            await next();
        });
        app.UseWebSockets();
        var language = new LanguageService(new HostLanguageContext(host));
        host.Reloaded += _ => language.Rebuild();
        _ = Task.Run(() => language.WarmUpAsync()); // so the first real request is not slow
        Map(app, host, language);
        await app.StartAsync();

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new EditorServer(app, host, address.Replace("127.0.0.1", "localhost"), language);
    }

    public Task StopAsync() => _app.StopAsync();

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    // ------------------------------------------------------------------ routes

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex FragmentName();

    private static void Map(WebApplication app, ProgramHost host, LanguageService language)
    {
        app.MapGet("/api/graph", () => Results.Json(GraphDto(host)));

        app.MapGet("/api/fragments/{name}", (string name) =>
        {
            if (!FragmentName().IsMatch(name)) return BadName(name);
            var path = FragmentPath(host, name);
            return File.Exists(path)
                ? Results.Json(new { name, text = File.ReadAllText(path) })
                : Results.NotFound(new { error = $"No fragment '{name}'." });
        });

        app.MapPut("/api/fragments/{name}", async (string name, HttpRequest request) =>
        {
            if (!FragmentName().IsMatch(name)) return BadName(name);
            var path = FragmentPath(host, name);
            if (!File.Exists(path)) return Results.NotFound(new { error = $"No fragment '{name}'." });
            var body = await ReadTextBody(request);
            if (body is null) return Results.BadRequest(new { error = "Expected a JSON body { \"text\": \"...\" }." });
            await File.WriteAllTextAsync(path, body);
            return Results.Json(ReloadDto(host.Reload()));
        });

        app.MapPost("/api/fragments", async (HttpRequest request) =>
        {
            var json = await JsonNode.ParseAsync(request.Body);
            var name = json?["name"]?.GetValue<string>();
            var text = json?["text"]?.GetValue<string>();
            if (name is null || !FragmentName().IsMatch(name)) return BadName(name ?? "");
            var path = FragmentPath(host, name);
            if (File.Exists(path)) return Results.Conflict(new { error = $"Fragment '{name}' already exists." });
            await File.WriteAllTextAsync(path, text ?? "");
            return Results.Json(ReloadDto(host.Reload()), statusCode: StatusCodes.Status201Created);
        });

        app.MapDelete("/api/fragments/{name}", (string name) =>
        {
            if (!FragmentName().IsMatch(name)) return BadName(name);
            var path = FragmentPath(host, name);
            if (!File.Exists(path)) return Results.NotFound(new { error = $"No fragment '{name}'." });
            File.Delete(path);
            return Results.Json(ReloadDto(host.Reload()));
        });

        app.MapGet("/api/frames", () =>
        {
            var traces = host.Runtime.Traces;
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
            var values = new JsonObject();
            foreach (var name in (names ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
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
            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            await new LiveSession(host, socket).RunAsync(context.RequestAborted);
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
        var json = JsonSerializer.SerializeToNode(trace, WebJson)!.AsObject();
        foreach (var (key, value) in HistoryRoutes.TraceJson(trace, record))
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
            var json = await JsonNode.ParseAsync(request.Body);
            return json?["text"]?.GetValue<string>();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static object GraphDto(ProgramHost host)
    {
        var graph = host.LatestAnalysis.Graph;
        return new
        {
            program = Path.GetFileName(host.Directory),
            version = host.Version,
            nodes = graph.Nodes,
            edges = graph.Edges,
            order = graph.Order,
            fragments = graph.Fragments,
            diagnostics = host.AllDiagnostics.Select(DiagnosticDto.From),
        };
    }

    private static object ReloadDto(ReloadResult result) => new
    {
        success = result.Success,
        version = result.Version,
        diagnostics = result.Diagnostics.Select(DiagnosticDto.From),
    };

    // ------------------------------------------------------------------ static files (embedded)

    private static readonly Assembly Self = typeof(EditorServer).Assembly;

    private static IResult StaticAsset(string path)
    {
        if (path.Contains("..")) return Results.NotFound();
        var resource = "Ripple.Editor.wwwroot." + path.Replace('/', '.');
        var stream = Self.GetManifestResourceStream(resource);
        if (stream is null) return Results.NotFound();
        var type = Path.GetExtension(path) switch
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
