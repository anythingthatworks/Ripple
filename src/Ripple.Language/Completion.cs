using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Completion;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Tags;
using Microsoft.CodeAnalysis.Text;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Language;

public sealed partial class LanguageService
{
    private const int MaxCompletionItems = 200;

    /// <summary>Roslyn items whose exact insertion is worked out with GetChangeAsync (the rest insert their display text).</summary>
    private const int MaxChangeLookups = 20;

    /// <summary>The latest completion's Roslyn items, for resolve (the latest request only).</summary>
    private volatile CompletionCache? _completionCache;

    private sealed record CompletionCache(Document Document, IReadOnlyDictionary<string, CompletionItem> Items);

    private static readonly IReadOnlyDictionary<string, string> ImmutableEquivalents = new Dictionary<string, string>
    {
        ["List"] = "ImmutableList", ["Dictionary"] = "ImmutableDictionary", ["HashSet"] = "ImmutableHashSet",
        ["Queue"] = "ImmutableQueue", ["Stack"] = "ImmutableStack", ["SortedSet"] = "ImmutableSortedSet",
        ["SortedDictionary"] = "ImmutableSortedDictionary", ["Array"] = "ImmutableArray",
    };

    public async Task<CompletionResult> CompleteAsync(LangRequest request, CancellationToken ct = default)
    {
        var snap = Take(request);
        var document = snap.Document;
        var position = snap.ToDocument(request.Line, request.Column);
        var service = CompletionService.GetService(document);
        if (service is null) return new([], false);
        var list = await service.GetCompletionsAsync(document, position, cancellationToken: ct);
        var root = (await document.GetSyntaxRootAsync(ct))!;
        var model = (await document.GetSemanticModelAsync(ct))!;
        var text = await document.GetTextAsync(ct);

        var span = list.Span;
        var typed = text.ToString(TextSpan.FromBounds(Math.Min(span.Start, position), position));
        var context = CompletionContext.At(root, model, position, snap, this);
        var container = ContainerAt(root, model, span.Start, ct);
        var range = snap.ToRange(span) ?? snap.ToRange(new TextSpan(position, 0))!;

        var candidates = new List<(CompletionItemDto Dto, CompletionItem? Item, int Rank)>();
        var cache = new Dictionary<string, CompletionItem>(StringComparer.Ordinal);
        var demotedNames = new HashSet<string>(StringComparer.Ordinal);
        var inScope = SymbolsInScope(model, position, container);

        foreach (var item in list.ItemsList)
        {
            ct.ThrowIfCancellationRequested();
            var quality = MatchQuality(item.FilterText, typed);
            if (quality < 0) continue;
            if (Mangler.IsMangled(item.DisplayText)) continue; // a reaction or a definition's internal name: code uses the variable
            if (item.DisplayText.StartsWith("__", StringComparison.Ordinal)) continue; // the runtime's plumbing
            var isKeyword = item.Tags.Contains(WellKnownTags.Keyword);
            if ((isKeyword || item.Tags.Contains(WellKnownTags.Snippet)) && ConstructRules.DisallowedKeywords.Contains(item.DisplayText)) continue; // a keyword or its snippet

            // Types from namespaces the prelude does not import: fragments cannot add usings, so they insert qualified.
            ISymbol? symbol = null;
            var importedFrom = (string?)null;
            if (!isKeyword && !inScope.TryGetValue(item.DisplayText, out symbol) && IsImportItem(item))
            {
                importedFrom = item.InlineDescription;
                if (ApiRules.IsDisallowedTypeName(importedFrom, item.DisplayText)) continue;                  // RP015
                if (context.InVariableType) symbol = ImportedType(model.Compilation, importedFrom, item.DisplayText);
            }
            var verdict = context.Judge(item, symbol, model.Compilation);
            if (verdict.Remove) continue;
            if (verdict.Demoted && symbol is not null) demotedNames.Add(symbol.Name);

            var rippleKind = RippleSymbols.VariableKind(symbol);
            var detail = rippleKind is not null ? $"{rippleKind} {RippleSymbols.ValueType(symbol!)}" : DetailOf(item, symbol);
            if (verdict.Note is not null) detail = $"{detail} · {verdict.Note}".TrimStart(' ', '·');
            // The program, then Ripple, then C# keywords, then .NET types (many, and rarely wanted unless typed).
            var group = importedFrom is not null ? 4 : symbol is null ? 2 : RippleSymbols.IsInProgram(symbol) ? 0 : RippleSymbols.IsBuiltin(symbol) ? 1 : 3;
            // The one-per-key input variables are many and rarely wanted unless typed: after keywords.
            if (symbol is IPropertySymbol { Name: ['K', 'e', 'y', ..] } && RippleSymbols.IsBuiltin(symbol!) && !typed.StartsWith("Key", StringComparison.OrdinalIgnoreCase)) group = 3;
            var id = cache.Count.ToString();
            cache[id] = item;
            var insert = importedFrom is not null ? $"{importedFrom}.{item.DisplayText}"
                : item.Properties.TryGetValue("InsertionText", out var insertion) ? insertion : item.DisplayText;
            var dto = new CompletionItemDto(id, item.DisplayTextPrefix + item.DisplayText + item.DisplayTextSuffix, KindOf(item), rippleKind,
                detail, "", item.FilterText, insert, false, range,
                isKeyword ? [] : [".", ";", "(", "["]);
            candidates.Add((dto, item, (verdict.Demoted ? 9000 : 1000) + group * 100 + quality * 10));
        }

        // Immutable equivalents of demoted mutable types come first (RP008).
        if (demotedNames.Count > 0)
        {
            var promote = demotedNames.Select(n => ImmutableEquivalents.GetValueOrDefault(n)).OfType<string>().ToHashSet(StringComparer.Ordinal);
            for (var i = 0; i < candidates.Count; i++)
                if (promote.Contains(candidates[i].Dto.FilterText)) candidates[i] = candidates[i] with { Rank = 0 };
        }

        candidates.AddRange(context.ExtraItems(range, typed).Select((dto, i) => (dto, (CompletionItem?)null, 500 + i)));

        var ordered = candidates
            .OrderBy(c => c.Rank)
            .ThenBy(c => c.Item?.SortText ?? c.Dto.Label, StringComparer.OrdinalIgnoreCase)
            .Take(MaxCompletionItems)
            .ToList();

        // Exact insertions for the few items whose provider needs more than its display text.
        var lookups = 0;
        var items = new List<CompletionItemDto>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var (dto, item, _) = ordered[i];
            if (item is not null && !item.Properties.ContainsKey("InsertionText") && !item.Tags.Contains(WellKnownTags.Keyword)
                && lookups < MaxChangeLookups && NeedsChange(item))
            {
                lookups++;
                var change = await service.GetChangeAsync(document, item, cancellationToken: ct);
                if (snap.ToRange(change.TextChange.Span) is { } changeRange)
                    dto = dto with { InsertText = change.TextChange.NewText ?? dto.InsertText, Range = changeRange };
            }
            items.Add(dto with { SortText = i.ToString("D4") });
        }

        _completionCache = new CompletionCache(document, cache);
        return new CompletionResult(items, list.ItemsList.Count > MaxCompletionItems);
    }

    /// <summary>Documentation for one item of the latest completion.</summary>
    public async Task<string?> ResolveCompletionAsync(string id, CancellationToken ct = default)
    {
        if (_completionCache is not { } cache || !cache.Items.TryGetValue(id, out var item)) return null;
        var service = CompletionService.GetService(cache.Document);
        var description = service is null ? null : await service.GetDescriptionAsync(cache.Document, item, ct);
        if (description is null || description.TaggedParts.IsEmpty) return null;
        return Markdown.FromTaggedText(description.TaggedParts);
    }

    /// <summary>
    /// Items whose provider inserts more than their name (snippets, overrides). Generic types (<c>List&lt;&gt;</c>) insert
    /// just their name, as Roslyn's own change does, so they need no lookup.
    /// </summary>
    private static bool NeedsChange(CompletionItem item) =>
        item.Tags.Contains(WellKnownTags.Snippet) || item.DisplayText.Contains('(');

    /// <summary>A type from a namespace the prelude does not import (Roslyn names the namespace in the inline description).</summary>
    private static bool IsImportItem(CompletionItem item) =>
        item.InlineDescription.Length > 0 && !item.InlineDescription.Contains(' ')
        && (item.Tags.Contains(WellKnownTags.Class) || item.Tags.Contains(WellKnownTags.Structure) || item.Tags.Contains(WellKnownTags.Interface)
            || item.Tags.Contains(WellKnownTags.Enum) || item.Tags.Contains(WellKnownTags.Delegate));

    private static INamedTypeSymbol? ImportedType(Compilation compilation, string ns, string name)
    {
        INamespaceSymbol? current = compilation.GlobalNamespace;
        foreach (var part in ns.Split('.'))
            current = current?.GetNamespaceMembers().FirstOrDefault(n => n.Name == part);
        return current?.GetTypeMembers(name).FirstOrDefault();
    }

    /// <summary>Every symbol completion could offer here, by name: one lookup per request instead of one per item.</summary>
    private static Dictionary<string, ISymbol> SymbolsInScope(SemanticModel model, int position, INamespaceOrTypeSymbol? container)
    {
        var symbols = new Dictionary<string, ISymbol>(StringComparer.Ordinal);
        try
        {
            var found = container is ITypeSymbol type
                ? model.LookupSymbols(position, type, includeReducedExtensionMethods: true)
                : model.LookupSymbols(position, container);
            foreach (var symbol in found) symbols.TryAdd(symbol.Name, symbol);
        }
        catch (ArgumentException) { /* a container the model cannot look into */ }
        return symbols;
    }

    /// <summary>0 exact-case prefix, 1 prefix, 2 camel humps, 3 substring; -1 no match. Empty typed text matches everything.</summary>
    internal static int MatchQuality(string candidate, string typed)
    {
        if (typed.Length == 0) return 1;
        if (candidate.StartsWith(typed, StringComparison.Ordinal)) return 0;
        if (candidate.StartsWith(typed, StringComparison.OrdinalIgnoreCase)) return 1;
        var humps = new string(candidate.Where((c, i) => i == 0 || char.IsUpper(c)).ToArray());
        if (humps.StartsWith(typed, StringComparison.OrdinalIgnoreCase)) return 2;
        return candidate.Contains(typed, StringComparison.OrdinalIgnoreCase) ? 3 : -1;
    }

    /// <summary>For member access (<c>x.</c>, <c>System.</c>), the namespace or type whose members are being completed.</summary>
    private static INamespaceOrTypeSymbol? ContainerAt(SyntaxNode root, SemanticModel model, int spanStart, CancellationToken ct)
    {
        var dot = root.FindToken(Math.Max(0, spanStart - 1));
        if (!dot.IsKind(SyntaxKind.DotToken)) return null;
        ExpressionSyntax? left = dot.Parent switch
        {
            MemberAccessExpressionSyntax access => access.Expression,
            QualifiedNameSyntax qualified => qualified.Left,
            _ => null,
        };
        if (left is null) return null;
        var info = model.GetSymbolInfo(left, ct);
        if ((info.Symbol ?? info.CandidateSymbols.FirstOrDefault()) is INamespaceOrTypeSymbol named) return named;
        return model.GetTypeInfo(left, ct).Type;
    }

    private static readonly SymbolDisplayFormat MethodDetail = SymbolDisplayFormat.MinimallyQualifiedFormat
        .WithMemberOptions(SymbolDisplayMemberOptions.IncludeParameters | SymbolDisplayMemberOptions.IncludeType);

    private static string DetailOf(CompletionItem item, ISymbol? symbol) => symbol switch
    {
        null => item.InlineDescription,
        IMethodSymbol m => m.ToDisplayString(MethodDetail),
        IFieldSymbol f => f.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
        IPropertySymbol p => p.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
        ILocalSymbol l => l.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
        IParameterSymbol p => p.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
        INamedTypeSymbol t => t.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
        _ => item.InlineDescription,
    };

    private static readonly (string Tag, string Kind)[] Kinds =
    [
        (WellKnownTags.Keyword, "keyword"), (WellKnownTags.Snippet, "snippet"), (WellKnownTags.Method, "method"),
        (WellKnownTags.ExtensionMethod, "method"), (WellKnownTags.Property, "property"), (WellKnownTags.Field, "field"),
        (WellKnownTags.Constant, "constant"), (WellKnownTags.Local, "local"), (WellKnownTags.Parameter, "parameter"),
        (WellKnownTags.Class, "class"), (WellKnownTags.Structure, "struct"), (WellKnownTags.Enum, "enum"),
        (WellKnownTags.EnumMember, "enumMember"), (WellKnownTags.Interface, "interface"), (WellKnownTags.Delegate, "delegate"),
        (WellKnownTags.Event, "event"), (WellKnownTags.Namespace, "namespace"), (WellKnownTags.TypeParameter, "typeParameter"),
    ];

    private static string KindOf(CompletionItem item)
    {
        foreach (var (tag, kind) in Kinds)
            if (item.Tags.Contains(tag)) return kind;
        return "text";
    }

    /// <summary>Where the cursor is, for Ripple's completion rules (C4).</summary>
    private sealed class CompletionContext
    {
        public RippleSymbols.MethodRole Role { get; private init; }
        public bool InVariableType { get; private init; }
        public bool InPreviousArgument { get; private init; }
        public bool InPerEntityParameters { get; private init; }
        public bool ParametersEmpty { get; private init; }
        public bool ListenerWrites { get; private init; }
        public IReadOnlySet<string> Listeners { get; private init; } = new HashSet<string>();
        public ProgramAnalysis Analysis { get; private init; } = null!;

        public static CompletionContext At(SyntaxNode root, SemanticModel model, int position, Snapshot snap, LanguageService service)
        {
            var member = RippleSymbols.TopMember(root, position);
            var role = RippleSymbols.RoleOf(member);
            var token = root.FindToken(Math.Max(0, position - 1));

            var inPrevious = token.Parent?.AncestorsAndSelf().OfType<ArgumentListSyntax>().FirstOrDefault() is { } args
                             && args.Parent is InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: BuiltinNames.Previous } }
                             && position > args.OpenParenToken.SpanStart
                             && (args.CloseParenToken.IsMissing || position <= args.CloseParenToken.SpanStart);

            var inParameters = false;
            var empty = false;
            if (member is MethodDeclarationSyntax method && role != RippleSymbols.MethodRole.Helper
                && position > method.ParameterList.OpenParenToken.SpanStart
                && (method.ParameterList.CloseParenToken.IsMissing || position <= method.ParameterList.CloseParenToken.SpanStart))
            {
                inParameters = true;
                var parameters = method.ParameterList.Parameters;
                empty = parameters.Count == 0 || (parameters.Count == 1 && parameters[0].FullSpan.Contains(position - 1));
            }

            var inType = member is FieldDeclarationSyntax field && position >= field.Declaration.Type.SpanStart && position <= field.Declaration.Type.Span.End;

            // Whether this listener writes a variable: from the latest analysis of this buffer if one is cached, else the disk.
            var analysis = service.CachedAnalysis(snap.Fragment, snap.Text) ?? snap.DiskAnalysis;
            var writes = member is MethodDeclarationSyntax && analysis.ReactionIn(snap.Fragment) is { Writes.Count: > 0 };

            return new CompletionContext
            {
                Role = role, InVariableType = inType, InPreviousArgument = inPrevious, InPerEntityParameters = inParameters,
                ParametersEmpty = empty, ListenerWrites = writes, Analysis = analysis,
                Listeners = analysis.Listeners.Keys.Concat(snap.DiskAnalysis.Listeners.Keys).ToHashSet(StringComparer.Ordinal),
            };
        }

        public readonly record struct Verdict(bool Remove, bool Demoted, string? Note);

        private static readonly Verdict Keep = new(false, false, null);
        private static readonly Verdict Drop = new(true, false, null);

        public Verdict Judge(CompletionItem item, ISymbol? symbol, Compilation compilation)
        {
            var variableKind = RippleSymbols.VariableKind(symbol);
            if (InPreviousArgument)
                return variableKind is "global" or "component" or "event" ? Keep : Drop;
            if (symbol is null) return Keep;
            if (ApiRules.IsDisallowed(symbol)) return Drop;                                            // RP015
            if (symbol is IMethodSymbol { Name: "RandomFloat" or "RandomRange" } && RippleSymbols.IsBuiltin(symbol)) return Drop;    // RP023
            if (symbol is IMethodSymbol m && RippleSymbols.IsProgramClass(m.ContainingType) && Listeners.Contains(m.Name))
                return Drop;                                                                          // RP020
            if (Role == RippleSymbols.MethodRole.Helper)
            {
                if (variableKind is not null) return Drop;                                            // RP011
                if (symbol is IMethodSymbol { Name: "Spawn" or "Destroy" } && RippleSymbols.IsBuiltin(symbol))
                    return Drop;
            }
            if (InVariableType && symbol is ITypeSymbol type && type.TypeKind is TypeKind.Class or TypeKind.Struct or TypeKind.Interface
                && RippleSymbols.IsMutableForState(type, compilation))
                return new Verdict(false, true, "not allowed for state (RP008)");
            return Keep;
        }

        /// <summary>Components as <c>in T Name</c> / <c>ref T Name</c> in a per-entity listener's parameter list, after <c>Entity e</c>.</summary>
        public IEnumerable<CompletionItemDto> ExtraItems(LangRange range, string typed)
        {
            if (!InPerEntityParameters) yield break;
            var items = new List<(string Label, string Detail)>();
            if (ParametersEmpty) items.Add(("Entity e", "the entity being processed"));
            foreach (var v in Analysis.Variables.Values.Where(v => v.Kind == VariableKind.Component).OrderBy(v => v.Name, StringComparer.Ordinal))
            {
                items.Add(($"in {v.TypeName} {v.Name}", $"reads component {v.Name}"));
                items.Add(($"ref {v.TypeName} {v.Name}", $"reads and writes component {v.Name}"));
            }
            var i = 0;
            foreach (var (label, detail) in items)
            {
                if (MatchQuality(label, typed) < 0 && MatchQuality(label.Split(' ')[^1], typed) < 0) continue;
                yield return new CompletionItemDto($"x{i++}", label, "snippet", label == "Entity e" ? null : "component", detail, "",
                    label, label, false, range, []);
            }
        }
    }

    /// <summary>The cached analysis of exactly this buffer, if check, tokens or code actions already made one.</summary>
    internal ProgramAnalysis? CachedAnalysis(string fragment, string text)
    {
        var model = _model;
        return _analyses.TryGetValue($"{model.Version}:{fragment}:{Hash(text)}", out var a) ? a : null;
    }
}
