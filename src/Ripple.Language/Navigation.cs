using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Classification;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;
using Ripple.Core;

namespace Ripple.Language;

public sealed partial class LanguageService
{
    /// <summary>Where the symbol under the cursor is declared, if that is in a fragment (C8). Built-ins and the BCL are not navigable.</summary>
    public async Task<IReadOnlyList<FragmentLocation>> DefinitionAsync(LangRequest request, CancellationToken ct = default)
    {
        Snapshot snap = Take(request);
        int position = snap.ToDocument(request.Line, request.Column);
        SyntaxNode root = (await snap.Document.GetSyntaxRootAsync(ct))!;
        SemanticModel model = (await snap.Document.GetSemanticModelAsync(ct))!;
        ISymbol? symbol = RippleSymbols.SymbolAt(model, RippleSymbols.IdentifierAt(root, position), ct);
        if (symbol is null) return [];
        if (symbol is IMethodSymbol { ReducedFrom: { } reduced }) symbol = reduced;
        // A defined variable is declared by its definition: every part (an additive one has several).
        string? defined = Mangler.IsMangled(symbol.Name) && symbol is not IMethodSymbol { ReturnsVoid: true } ? snap.Mangler.Unmangle(symbol.Name)
            : IsDefinedVariable(symbol) ? symbol.Name : null;
        if (defined is not null) return DefinitionParts(snap, defined);
        return symbol.Locations
            .Where(l => l.IsInSource)
            .Select(l => MapLocation(snap, snap.Solution.GetDocument(l.SourceTree), l.SourceSpan))
            .OfType<FragmentLocation>()
            .ToList();
    }

    /// <summary>
    /// Every use of the symbol under the cursor across the program, with the trimmed source line and whether it reads or
    /// writes. <c>Variable</c> is set for program variables, which the editor shows in its References tab instead.
    /// </summary>
    public async Task<ReferencesResult> ReferencesAsync(LangRequest request, CancellationToken ct = default)
    {
        Snapshot snap = Take(request);
        int position = snap.ToDocument(request.Line, request.Column);
        SyntaxNode root = (await snap.Document.GetSyntaxRootAsync(ct))!;
        SemanticModel model = (await snap.Document.GetSemanticModelAsync(ct))!;
        ISymbol? symbol = RippleSymbols.SymbolAt(model, RippleSymbols.IdentifierAt(root, position), ct);
        if (symbol is null) return new([], null);
        string? variable = RippleSymbols.VariableKind(symbol) is "global" or "component" or "event" ? symbol.Name : null;

        List<ReferenceDto> results = new List<ReferenceDto>();
        foreach (ReferencedSymbol referenced in await SymbolFinder.FindReferencesAsync(symbol, snap.Solution, ct))
        {
            foreach (Location? definition in referenced.Definition.Locations.Where(l => l.IsInSource))
                if (await Reference(snap, snap.Solution.GetDocument(definition.SourceTree), definition.SourceSpan, "declaration", ct) is { } d)
                    results.Add(d);
            foreach (ReferenceLocation location in referenced.Locations)
                if (await Reference(snap, location.Document, location.Location.SourceSpan, null, ct) is { } r)
                    results.Add(r);
        }
        if (IsDefinedVariable(symbol))
            foreach (FragmentLocation part in DefinitionParts(snap, symbol.Name))
                results.Add(new ReferenceDto(part.Fragment, part.Range, SourceText.From(snap.TextOf(part.Fragment)).Lines[part.Range.Line - 1].ToString().Trim(), "declaration"));
        return new(results.DistinctBy(r => (r.Fragment, r.Range.Line, r.Range.Column))
            .OrderBy(r => r.Fragment, StringComparer.Ordinal).ThenBy(r => r.Range.Line).ThenBy(r => r.Range.Column).ToList(), variable);
    }

    /// <summary>The identifiers that declare a defined variable: one per definition part.</summary>
    private static List<FragmentLocation> DefinitionParts(Snapshot snap, string variable)
    {
        List<FragmentLocation> locations = new List<FragmentLocation>();
        foreach (ShapedDeclaration? part in snap.Mangler.Declarations.Values.Where(d => d.Name == variable && d.Mangled is not null && d.IdentifierStart >= 0)
                     .OrderBy(d => d.Fragment, StringComparer.Ordinal))
        {
            SourceText text = SourceText.From(snap.TextOf(part.Fragment));
            if (MapSpan(text, new TextSpan(Prefix + part.IdentifierStart, variable.Length)) is { } range)
                locations.Add(new FragmentLocation(part.Fragment, range));
        }
        return locations;
    }

    private static async Task<ReferenceDto?> Reference(Snapshot snap, Document? document, TextSpan span, string? access, CancellationToken ct)
    {
        if (MapLocation(snap, document, span) is not { } location) return null;
        SourceText text = SourceText.From(snap.TextOf(location.Fragment));
        string line = text.Lines[location.Range.Line - 1].ToString().Trim();
        if (access is null)
        {
            SyntaxNode root = (await document!.GetSyntaxRootAsync(ct))!;
            SemanticModel model = (await document.GetSemanticModelAsync(ct))!;
            access = IsWrite(model, root.FindNode(span, getInnermostNodeForTie: true), ct) ? "write" : "read";
        }
        return new ReferenceDto(location.Fragment, location.Range, line, access);
    }

    /// <summary>Whether a name is written: the target of an assignment, compound assignment, ++/--, or a ref/out argument.</summary>
    internal static bool IsWrite(SemanticModel model, SyntaxNode node, CancellationToken ct = default)
    {
        IOperation? operation = model.GetOperation(node, ct);
        while (operation?.Parent is { } parent)
        {
            switch (parent)
            {
                case IAssignmentOperation assignment when assignment.Target == operation:
                case IIncrementOrDecrementOperation:
                case IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out }:
                    return true;
                case IPropertyReferenceOperation or IArrayElementReferenceOperation or IFieldReferenceOperation
                    when parent.Syntax is ElementAccessExpressionSyntax or MemberAccessExpressionSyntax:
                    operation = parent; // Position[e] = ..., Info.X = ...: the write is to the whole variable
                    continue;
                default:
                    return false;
            }
        }
        return false;
    }

    // ------------------------------------------------------------------ semantic tokens

    public static readonly IReadOnlyList<string> TokenTypes = ["globalVariable", "component", "event", "builtin", "listener", "helper", "rippleType"];
    public static readonly IReadOnlyList<string> TokenModifiers = ["write", "trigger"];

    /// <summary>
    /// Ripple's kinds of names in the buffer, in Monaco's encoding (deltaLine, deltaStart, length, type, modifiers) (C8).
    /// Writes and trigger parameters come from the analysis' edge sites, plus the syntax for writes it has no site for.
    /// </summary>
    public async Task<SemanticTokensResult> TokensAsync(LangRequest request, CancellationToken ct = default)
    {
        Snapshot snap = Take(request);
        SyntaxNode root = (await snap.Document.GetSyntaxRootAsync(ct))!;
        SemanticModel model = (await snap.Document.GetSemanticModelAsync(ct))!;
        ProgramAnalysis analysis = AnalyzeBuffer(request.Fragment, request.Text);
        ILookup<(int Line, int Column), EdgeSite> sites = analysis.Listeners.Values.SelectMany(l => l.Sites)
            .Where(s => s.Location.Fragment == request.Fragment)
            .ToLookup(s => (s.Location.Line, s.Location.Column));
        HashSet<string> listeners = analysis.Listeners.Keys.Concat(snap.DiskAnalysis.Listeners.Keys).ToHashSet(StringComparer.Ordinal);
        HashSet<string> helpers = analysis.Helpers.Keys.Concat(snap.DiskAnalysis.Helpers.Keys).ToHashSet(StringComparer.Ordinal);

        IEnumerable<ClassifiedSpan> spans = await Classifier.GetClassifiedSpansAsync(snap.Document, snap.FragmentSpan, ct);
        List<TextSpan> identifiers = spans
            .Where(s => s.ClassificationType is not (ClassificationTypeNames.Keyword or ClassificationTypeNames.Comment
                or ClassificationTypeNames.StringLiteral or ClassificationTypeNames.NumericLiteral or ClassificationTypeNames.Punctuation
                or ClassificationTypeNames.Operator or ClassificationTypeNames.WhiteSpace or ClassificationTypeNames.StaticSymbol))
            .Select(s => s.TextSpan).Distinct().OrderBy(s => s.Start).ToList();

        List<int> data = new List<int>();
        int lastLine = 0, lastStart = 0;
        foreach (TextSpan span in identifiers)
        {
            SyntaxToken token = root.FindToken(span.Start);
            if (!token.IsKind(SyntaxKind.IdentifierToken) || token.Span != span) continue;
            ISymbol? symbol = RippleSymbols.SymbolAt(model, token, ct);
            int type = TokenType(symbol, listeners, helpers);
            if (type < 0) continue;
            if (snap.ToRange(span) is not { } range || range.Line != range.EndLine) continue;

            int modifiers = 0;
            IEnumerable<EdgeSite> here = sites[(range.Line, range.Column)];
            if (here.Any(s => s.Kind == EdgeKinds.Write) || (type <= 2 && token.Parent is { } node && IsWrite(model, node, ct)))
                modifiers |= 1;
            if (here.Any(s => EdgeKinds.IsTrigger(s.Kind)))
                modifiers |= 2;

            int line = range.Line - 1;
            int start = range.Column - 1;
            data.AddRange([line - lastLine, line == lastLine ? start - lastStart : start, span.Length, type, modifiers]);
            lastLine = line;
            lastStart = start;
        }
        return new SemanticTokensResult(data, TokenTypes, TokenModifiers);
    }

    private static int TokenType(ISymbol? symbol, IReadOnlySet<string> listeners, IReadOnlySet<string> helpers)
    {
        switch (RippleSymbols.VariableKind(symbol))
        {
            case "global": return 0;
            case "component": return 1;
            case "event": return 2;
            case "builtin": return 3;
        }
        switch (symbol)
        {
            // A per-entity listener's ref/in parameters are its components.
            case IParameterSymbol { RefKind: RefKind.Ref or RefKind.In, ContainingSymbol: IMethodSymbol owner } p
                when RippleSymbols.IsProgramClass(owner.ContainingType) && (listeners.Contains(owner.Name) || Mangler.IsMangled(owner.Name)):
                return 1;
            // A reaction, or a definition under its internal name (a global or a per-entity variable).
            case IMethodSymbol { ReturnsVoid: true } m when Mangler.IsMangled(m.Name):
                return 4;
            case IPropertySymbol p when Mangler.IsMangled(p.Name):
                return 0;
            case IMethodSymbol m when Mangler.IsMangled(m.Name):
                return 1;
            case IMethodSymbol m when RippleSymbols.IsBuiltin(m) && m.MethodKind == MethodKind.Ordinary:
                return 3;
            case IMethodSymbol m when RippleSymbols.IsProgramClass(m.ContainingType):
                return listeners.Contains(m.Name) ? 4 : helpers.Contains(m.Name) ? 5 : -1;
            case INamedTypeSymbol t when RippleSymbols.IsProgramClass(t.ContainingType):
                return 6;
            default:
                return -1;
        }
    }
}
