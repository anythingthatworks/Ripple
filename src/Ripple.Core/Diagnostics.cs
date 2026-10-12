namespace Ripple.Core;

public enum Severity { Error, Warning, Info }

/// <summary>A diagnostic about a Ripple program. Always names the fragment it belongs to when known.</summary>
/// <remarks><c>EndLine</c>/<c>EndColumn</c> (1-based, end column exclusive) are set when the diagnostic has a source span; 0 otherwise.</remarks>
public sealed record RippleDiagnostic(Severity Severity, string Code, string Message, string? Fragment = null, int Line = 0, int Column = 0, int EndLine = 0, int EndColumn = 0)
{
    public bool IsError => Severity == Severity.Error;

    public override string ToString()
    {
        var where = Fragment is null ? "" : Line > 0 ? $"{Fragment}.cs({Line},{Column}): " : $"{Fragment}.cs: ";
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
    public const string MultiWriter = "RP010";
    public const string ImpureHelper = "RP011";
    public const string InvalidPerEntityListener = "RP012";
    public const string DrawingOutsideSink = "RP013";
    public const string Cycle = "RP014";
    public const string DisallowedApi = "RP015";
    public const string ComponentAliasing = "RP016";
    public const string ReservedName = "RP017";
    public const string TypeChangedOnReload = "RP018";
    public const string InvalidPrevious = "RP019";
    public const string ListenerCalled = "RP020";
    public const string DuplicateName = "RP021";
    public const string InvalidInitializer = "RP022";
    public const string Randomness = "RP023";
    public const string UnstableOrder = "RP024";
    public const string RuntimeError = "RP100";
    public const string ReloadFailed = "RP101";
    public const string Nondeterminism = "RP102";
}
