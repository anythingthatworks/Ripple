using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ripple.Language;

public sealed partial class LanguageService
{
    private static readonly SymbolDisplayFormat SignatureFormat = SymbolDisplayFormat.MinimallyQualifiedFormat
        .WithParameterOptions(SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName |
                              SymbolDisplayParameterOptions.IncludeParamsRefOut | SymbolDisplayParameterOptions.IncludeDefaultValue)
        .WithMemberOptions(SymbolDisplayMemberOptions.IncludeParameters | SymbolDisplayMemberOptions.IncludeType);

    private static readonly SymbolDisplayFormat ParameterFormat = SymbolDisplayFormat.MinimallyQualifiedFormat
        .WithParameterOptions(SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName |
                              SymbolDisplayParameterOptions.IncludeParamsRefOut | SymbolDisplayParameterOptions.IncludeDefaultValue);

    /// <summary>
    /// Parameters of the call around the cursor (C5). Roslyn's signature-help service is internal, so this finds the
    /// innermost argument list, its candidate methods (helpers, built-ins, BCL methods, constructors, record
    /// constructors), and the active parameter by argument index or name.
    /// </summary>
    public async Task<SignatureHelpResult?> SignatureHelpAsync(LangRequest request, CancellationToken ct = default)
    {
        Snapshot snap = Take(request);
        int position = snap.ToDocument(request.Line, request.Column);
        SyntaxNode root = (await snap.Document.GetSyntaxRootAsync(ct))!;
        SemanticModel model = (await snap.Document.GetSemanticModelAsync(ct))!;

        SyntaxToken token = root.FindToken(Math.Max(0, position - 1));
        BaseArgumentListSyntax? args = token.Parent?.AncestorsAndSelf().OfType<BaseArgumentListSyntax>().FirstOrDefault(a =>
        {
            SyntaxToken open = a is ArgumentListSyntax l ? l.OpenParenToken : ((BracketedArgumentListSyntax)a).OpenBracketToken;
            SyntaxToken close = a is ArgumentListSyntax l2 ? l2.CloseParenToken : ((BracketedArgumentListSyntax)a).CloseBracketToken;
            return position > open.SpanStart && (close.IsMissing || position <= close.SpanStart);
        });
        if (args is null) return null;

        IReadOnlyList<IMethodSymbol> candidates;
        ISymbol? chosen;
        switch (args.Parent)
        {
            case InvocationExpressionSyntax invocation:
                candidates = model.GetMemberGroup(invocation.Expression, ct).OfType<IMethodSymbol>().ToList();
                chosen = model.GetSymbolInfo(invocation, ct).Symbol;
                break;
            case BaseObjectCreationExpressionSyntax creation:
            {
                    SymbolInfo info = model.GetSymbolInfo(creation, ct);
                chosen = info.Symbol;
                    INamedTypeSymbol? type = (chosen as IMethodSymbol)?.ContainingType ?? model.GetTypeInfo(creation, ct).Type as INamedTypeSymbol;
                candidates = type?.InstanceConstructors.Where(c => !c.IsImplicitlyDeclared || c.Parameters.Length > 0).ToList()
                             ?? info.CandidateSymbols.OfType<IMethodSymbol>().ToList();
                break;
            }
            case PrimaryConstructorBaseTypeSyntax or ConstructorInitializerSyntax:
            {
                    SymbolInfo info = model.GetSymbolInfo(args.Parent, ct);
                chosen = info.Symbol;
                candidates = info.CandidateSymbols.OfType<IMethodSymbol>().Concat(chosen is IMethodSymbol m ? [m] : []).Distinct(SymbolEqualityComparer.Default).Cast<IMethodSymbol>().ToList();
                break;
            }
            default:
                return null;
        }
        candidates = candidates.Where(ApiRulesAllow).ToList(); // never suggest calls RP015 rejects
        if (candidates.Count == 0) return null;

        // Active argument: by the separators before the cursor; a named argument picks its parameter by name.
        SeparatedSyntaxList<ArgumentSyntax> arguments = args.Arguments;
        int index = args.Arguments.GetSeparators().Count(s => s.SpanStart < position);
        string? named = index < arguments.Count ? arguments[index].NameColon?.Name.Identifier.Text : null;

        int active = chosen is IMethodSymbol c0 ? candidates.ToList().FindIndex(c => SymbolEqualityComparer.Default.Equals(c, c0)) : -1;
        if (active < 0) active = Math.Max(0, candidates.ToList().FindIndex(c => c.Parameters.Length > index || c.Parameters.LastOrDefault()?.IsParams == true));

        List<SignatureDto> signatures = candidates.Select(Describe).ToList();
        IMethodSymbol method = candidates[active];
        int parameter = named is not null
            ? method.Parameters.ToList().FindIndex(p => p.Name == named)
            : Math.Min(index, Math.Max(0, method.Parameters.Length - 1));
        if (method.Parameters.Length > 0 && method.Parameters[^1].IsParams && index >= method.Parameters.Length) parameter = method.Parameters.Length - 1;
        return new SignatureHelpResult(signatures, active, Math.Max(0, parameter));
    }

    private static bool ApiRulesAllow(IMethodSymbol method) => !Core.ApiRules.IsDisallowed(method);

    private static SignatureDto Describe(IMethodSymbol method)
    {
        (string? summary, IReadOnlyDictionary<string, string>? parameters) = Markdown.Documentation(method.MethodKind == MethodKind.Constructor && method.ContainingType.IsRecord
            ? method.ContainingType as ISymbol ?? method
            : method);
        if (summary.Length == 0 && method.MethodKind == MethodKind.Constructor) summary = Markdown.Documentation(method.ContainingType).Summary;
        string label = method.MethodKind == MethodKind.Constructor
            ? $"{method.ContainingType.Name}({string.Join(", ", method.Parameters.Select(p => p.ToDisplayString(ParameterFormat)))})"
            : method.ToDisplayString(SignatureFormat);
        List<SignatureParameterDto> ps = method.Parameters.Select(p => new SignatureParameterDto(p.ToDisplayString(ParameterFormat), parameters.GetValueOrDefault(p.Name) ?? "")).ToList();
        return new SignatureDto(label, summary, ps);
    }
}
