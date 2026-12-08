namespace Ripple.Core;

public enum Severity { Error, Warning, Info }

/// <summary>A diagnostic about a Ripple program. Always names the fragment it belongs to when known.</summary>
/// <remarks><c>EndLine</c>/<c>EndColumn</c> (1-based, end column exclusive) are set when the diagnostic has a source span; 0 otherwise.</remarks>
public sealed record RippleDiagnostic(Severity Severity, string Code, string Message, string? Fragment = null, int Line = 0, int Column = 0, int EndLine = 0, int EndColumn = 0)
{
    public bool IsError => Severity == Severity.Error;

    public override string ToString()
    {
        string where = Fragment is null ? "" : Line > 0 ? $"{Fragment}.cs({Line},{Column}): " : $"{Fragment}.cs: ";
        return $"{where}{Severity.ToString().ToLowerInvariant()} {Code}: {Message}";
    }
}

/// <summary>Diagnostic codes. Each has a single meaning; messages carry the specifics.</summary>
public static class Codes
{
    public const string SubdirectoryNotAllowed = "RP001";
    public const string OneDeclarationPerFile = "RP002";
    public const string FileNameMismatch = "RP003";
    public const string SyntaxError = "RP004";
    public const string CompileError = "RP005";
    public const string DisallowedConstruct = "RP006";
    public const string InvalidVariable = "RP007";
    public const string MutableType = "RP008";
    public const string RecordMember = "RP009";
    public const string ImpureHelper = "RP011";
    public const string InvalidPerEntityListener = "RP012";
    public const string DisallowedApi = "RP015";
    public const string ComponentAliasing = "RP016";
    public const string ReservedName = "RP017";
    public const string TypeChangedOnReload = "RP018";
    public const string ListenerCalled = "RP020";
    public const string DuplicateName = "RP021";
    public const string InvalidInitializer = "RP022";
    public const string Randomness = "RP023";
    public const string UnstableOrder = "RP024";
    // TRIGGERS_SPEC: functions and variables.
    public const string NoTrigger = "RP025";
    public const string InvalidTrigger = "RP026";
    public const string MixedTriggers = "RP027";
    // RP027 now: more than one trigger (REACTIONS_SPEC 4.1).
    public const string SetConflict = "RP029";
    public const string TriggerLoop = "RP030";
    public const string PreviousNotNeeded = "RP031";
    public const string EventRemoved = "RP032";
    public const string KeysRemoved = "RP033";
    public const string VariableByRef = "RP034";
    public const string InvalidFunction = "RP035";
    // REACTIONS_SPEC: definitions and reactions.
    public const string DuplicateKey = "RP036";
    public const string DefinedVariableWritten = "RP037";
    public const string ImpureDefinition = "RP038";
    public const string DefinitionLoop = "RP039";
    public const string InvalidDefinition = "RP040";
    public const string DuplicatePart = "RP041";
    public const string WrittenDefinition = "RP043";
    public const string InputWritten = "RP044";
    public const string InvalidWatch = "RP045";
    public const string InvalidView = "RP046";
    public const string ImplicitType = "RP047";
    public const string RuntimeError = "RP100";
    public const string ReloadFailed = "RP101";
    public const string Nondeterminism = "RP102";
    public const string SetConflictAtRuntime = "RP103";
}
