using Ripple.Core;

namespace Ripple.Language;

/// <summary>
/// The program the language service answers about. The editor implements it over a running <c>ProgramHost</c>; tests
/// can implement it over a directory. The service never writes through it.
/// </summary>
public interface IProgramContext
{
    /// <summary>The analysis of the program on disk, as last loaded.</summary>
    ProgramAnalysis Analysis { get; }

    /// <summary>Incremented on every reload (<c>ProgramHost.Version</c>).</summary>
    int Version { get; }

    /// <summary>Live numbers from the running program, or null when nothing is running.</summary>
    ILiveInfo? Live { get; }
}

/// <summary>Live state of the running program, for hovers. Values are JSON text.</summary>
public interface ILiveInfo
{
    bool Paused { get; }
    long Frame { get; }
    string? ValueJson(string variable);
    int? EntityCount(string component);
    double? ChangesPerSecond(string variable);
    /// <summary>Happenings per second: every write, even of the same value.</summary>
    double? WritesPerSecond(string variable);
    ListenerStats? Listener(string name);
}

public sealed record ListenerStats(double RunsPerSecond, double AverageMs, int? EntitiesLastFrame);

/// <summary>A request about the open fragment: its full unsaved text, the client's version, and a 1-based position.</summary>
public sealed record LangRequest(string Fragment, string Text, int Version = 0, int Line = 1, int Column = 1);

/// <summary>A 1-based range within a fragment; the end column is exclusive.</summary>
public sealed record LangRange(int Line, int Column, int EndLine, int EndColumn);

// ------------------------------------------------------------------ completion and signature help

public sealed record CompletionItemDto(
    string Id, string Label, string Kind, string? RippleKind, string Detail, string SortText, string FilterText,
    string InsertText, bool IsSnippet, LangRange Range, IReadOnlyList<string> CommitCharacters);

public sealed record CompletionResult(IReadOnlyList<CompletionItemDto> Items, bool IsIncomplete);

public sealed record SignatureParameterDto(string Label, string Documentation);

public sealed record SignatureDto(string Label, string Documentation, IReadOnlyList<SignatureParameterDto> Parameters);

public sealed record SignatureHelpResult(IReadOnlyList<SignatureDto> Signatures, int ActiveSignature, int ActiveParameter);

// ------------------------------------------------------------------ hover

public sealed record HoverResult(IReadOnlyList<string> Contents, LangRange? Range);

// ------------------------------------------------------------------ check (diagnostics and graph preview)

public sealed record EdgeKey(string From, string To, string Kind);

public sealed record KindChange(string From, string To);

public sealed record GraphDelta(
    IReadOnlyList<EdgeKey> AddedEdges, IReadOnlyList<EdgeKey> RemovedEdges, KindChange? KindChange,
    IReadOnlyList<string> NewConflicts, IReadOnlyList<IReadOnlyList<string>> NewCycles, int OrderChanges)
{
    public bool IsEmpty => AddedEdges.Count == 0 && RemovedEdges.Count == 0 && KindChange is null &&
                           NewConflicts.Count == 0 && NewCycles.Count == 0 && OrderChanges == 0;

    public static readonly GraphDelta Empty = new([], [], null, [], [], 0);
}

/// <summary>A listener in the open fragment, as the buffer has it (for the per-function summary line).</summary>
public sealed record ListenerSummary(string Name, int Line, IReadOnlyList<string> Reads, IReadOnlyList<string> Writes);

/// <summary>The first read of a global in the open fragment (where a paused value is shown).</summary>
public sealed record GlobalRead(string Variable, int Line, int Column, int EndColumn);

public sealed record CheckResult(
    IReadOnlyList<RippleDiagnostic> Diagnostics, IReadOnlyList<RippleDiagnostic> OtherDiagnostics, GraphDelta GraphDelta,
    IReadOnlyList<ListenerSummary> Listeners, IReadOnlyList<GlobalRead> GlobalReads);

// ------------------------------------------------------------------ navigation

public sealed record FragmentLocation(string Fragment, LangRange Range);

public sealed record ReferenceDto(string Fragment, LangRange Range, string Text, string Access);

public sealed record ReferencesResult(IReadOnlyList<ReferenceDto> References, string? Variable);

public sealed record SemanticTokensResult(IReadOnlyList<int> Data, IReadOnlyList<string> TokenTypes, IReadOnlyList<string> TokenModifiers);

// ------------------------------------------------------------------ edits (rename, code actions, formatting)

/// <summary>A text edit in one fragment.</summary>
public sealed record FragmentEdit(string Fragment, LangRange Range, string Text);

/// <summary>A file operation the editor server carries out: write (create or replace) a fragment, delete one, or rename one.</summary>
public sealed record FileOp(string Op, string Fragment, string? Text = null, string? To = null)
{
    public const string Write = "write";
    public const string Delete = "delete";
    public const string Rename = "rename";
}

public sealed record RenamePrepareResult(LangRange? Range, string? Placeholder, string? Error);

/// <summary>
/// A rename: the edits to show, the files to rename, and (for applying) every changed fragment's full new text plus the
/// variables whose running state moves to a new name.
/// </summary>
public sealed record RenameResult(
    IReadOnlyList<FragmentEdit> Edits, IReadOnlyList<FileRename> FileRenames, string? Error,
    IReadOnlyDictionary<string, string> NewTexts, IReadOnlyDictionary<string, string> StateRenames);

public sealed record FileRename(string From, string To);

public sealed record CodeActionDto(string Id, string Title, string Kind, string? DiagnosticCode, bool IsPreferred);

/// <summary>
/// The result of applying a code action. <c>Edits</c> change only the open fragment and are applied by the client as one
/// undo step. When <c>FileOps</c> is not empty the server writes them (the open fragment's new text among them) and
/// reloads once, moving running state by <c>StateRenames</c>.
/// </summary>
public sealed record CodeActionResult(
    IReadOnlyList<FragmentEdit> Edits, IReadOnlyList<FileOp> FileOps, IReadOnlyDictionary<string, string> StateRenames,
    string? Error = null, string? Command = null)
{
    public bool Reload => FileOps.Count > 0;

    public static CodeActionResult Fail(string error) => new([], [], new Dictionary<string, string>(), error);
}
