using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ripple.Core;
using Ripple.Language;
using Ripple.Runtime;

namespace Ripple.Editor;

/// <summary>
/// The editor's code intelligence API (CODE_EDITING_SPEC C3): <c>POST /api/lang/{route}</c>, a thin JSON adapter over
/// <see cref="LanguageService"/>. Every request carries the open fragment's unsaved text and the client's version, which
/// the response echoes with the program version. Only the rename and code-action apply actions write files, and each
/// ends with exactly one reload.
/// </summary>
internal static class LanguageRoutes
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Body(
        string? Fragment, string? Text, int Version, int Line, int Column,
        string? Id, string? NewName, bool Apply, LangRange? Range, string? Argument);

    public static void Map(WebApplication app, ProgramHost host, LanguageService service, Func<string, bool> validName)
    {
        app.MapPost("/api/lang/status", () => Results.Json(new { ready = service.Ready, programVersion = host.Version }));

        app.MapPost("/api/lang/{**route}", async (string route, HttpContext http) =>
        {
            Body? body;
            try { body = await JsonSerializer.DeserializeAsync<Body>(http.Request.Body, Json, http.RequestAborted); }
            catch (JsonException) { body = null; }
            if (body is null) return Results.BadRequest(new { error = "Expected a JSON body { fragment, text, version, line, column }." });

            if (route != "completion/resolve")
            {
                if (body.Fragment is null || !validName(body.Fragment))
                    return Results.BadRequest(new { error = $"'{body.Fragment}' is not a valid fragment name: use a C# identifier (letters, digits, underscore)." });
                if (!File.Exists(Path.Combine(host.Directory, body.Fragment + ".cs")))
                    return Results.NotFound(new { error = $"No fragment '{body.Fragment}'." });
            }

            LangRequest request = new LangRequest(body.Fragment ?? "", body.Text ?? "", body.Version, Math.Max(1, body.Line), Math.Max(1, body.Column));
            CancellationToken ct = http.RequestAborted;
            try
            {
                object? result = route switch
                {
                    "completion" => await service.CompleteAsync(request, ct),
                    "completion/resolve" => new { documentation = await service.ResolveCompletionAsync(body.Id ?? "", ct) },
                    "signature" => await service.SignatureHelpAsync(request, ct) ?? new SignatureHelpResult([], 0, 0),
                    "hover" => await service.HoverAsync(request, ct) ?? new HoverResult([], null),
                    "check" => CheckDto(service.Check(request)),
                    "definition" => new { locations = await service.DefinitionAsync(request, ct) },
                    "references" => await service.ReferencesAsync(request, ct),
                    "tokens" => TokensDto(await service.TokensAsync(request, ct)),
                    "rename/prepare" => await service.PrepareRenameAsync(request, ct),
                    "rename" => await Rename(host, service, request, body, ct),
                    "codeActions" => new { actions = await service.CodeActionsAsync(request, body.Range ?? Whole(request), ct) },
                    "codeActions/apply" => await ApplyAction(host, service, request, body, ct),
                    "format" => new { edits = await service.FormatAsync(request, ct) },
                    _ => null,
                };
                if (result is null) return Results.NotFound(new { error = $"No language route '{route}'." });
                JsonObject node = JsonSerializer.SerializeToNode(result, Json)!.AsObject();
                node["version"] = body.Version;
                node["programVersion"] = host.Version;
                return Results.Json(node);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
            }
            catch (Exception e)
            {
                // A failure in the language service never touches the running program or the reload path.
                return Results.Json(new { error = e.Message }, statusCode: StatusCodes.Status500InternalServerError);
            }
        });
    }

    private static LangRange Whole(LangRequest request) => new(1, 1, request.Text.Count(c => c == '\n') + 2, 1);

    private static object CheckDto(CheckResult check) => new
    {
        diagnostics = check.Diagnostics.Select(DiagnosticDto.From),
        otherDiagnostics = check.OtherDiagnostics.Select(DiagnosticDto.From),
        graphDelta = check.GraphDelta,
        listeners = check.Listeners,
        globalReads = check.GlobalReads,
    };

    private static object TokensDto(SemanticTokensResult tokens) => new
    {
        data = tokens.Data,
        legend = new { tokenTypes = tokens.TokenTypes, tokenModifiers = tokens.TokenModifiers },
    };

    /// <summary>A rename preview, or with <c>apply</c> the rename itself: the buffer and every changed fragment written, files renamed, one reload.</summary>
    private static async Task<object> Rename(ProgramHost host, LanguageService service, LangRequest request, Body body, CancellationToken ct)
    {
        RenameResult rename = await service.RenameAsync(request, body.NewName ?? "", ct);
        if (rename.Error is not null) return new { error = rename.Error };
        var preview = new { edits = rename.Edits, fileRenames = rename.FileRenames };
        if (!body.Apply) return preview;

        List<FileOp> ops = ProgramEdits.FromRename(rename).ToList();
        if (!rename.NewTexts.ContainsKey(request.Fragment))
            ops.Add(new FileOp(FileOp.Write, request.Fragment, request.Text)); // the unsaved buffer is saved with the rename
        ReloadResult reload = ProgramEdits.Apply(host, ops, rename.StateRenames);
        string open = rename.FileRenames.FirstOrDefault(r => r.From == request.Fragment)?.To ?? request.Fragment;
        return new
        {
            edits = rename.Edits, fileRenames = rename.FileRenames,
            reload = ReloadDto(reload),
            open = new { fragment = open, text = File.ReadAllText(Path.Combine(host.Directory, open + ".cs")) },
        };
    }

    /// <summary>A code action: edits for the client to apply, or file operations carried out here followed by one reload.</summary>
    private static async Task<object> ApplyAction(ProgramHost host, LanguageService service, LangRequest request, Body body, CancellationToken ct)
    {
        CodeActionResult result = await service.ApplyCodeActionAsync(request, body.Range ?? Whole(request), body.Id ?? "", body.Argument, ct);
        if (result.Error is not null) return new { error = result.Error };
        if (!result.Reload) return new { edits = result.Edits, fileOps = result.FileOps, command = result.Command };

        ReloadResult reload = ProgramEdits.Apply(host, result.FileOps, result.StateRenames);
        // The open fragment may have moved (a file rename) or been rewritten: tell the client what to show.
        string open = File.Exists(Path.Combine(host.Directory, request.Fragment + ".cs"))
            ? request.Fragment
            : result.FileOps.FirstOrDefault(o => o.Op == FileOp.Write && o.Text == request.Text)?.Fragment ?? request.Fragment;
        string path = Path.Combine(host.Directory, open + ".cs");
        return new
        {
            edits = result.Edits, fileOps = result.FileOps, command = result.Command,
            reload = ReloadDto(reload),
            open = File.Exists(path) ? new { fragment = open, text = File.ReadAllText(path) } : null,
        };
    }

    private static object ReloadDto(ReloadResult result) => new
    {
        success = result.Success,
        version = result.Version,
        diagnostics = result.Diagnostics.Select(DiagnosticDto.From),
    };
}
