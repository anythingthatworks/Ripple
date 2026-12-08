using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ripple.Core;

/// <summary>What a fragment's single declaration is, judged from syntax alone (REACTIONS_SPEC 2, 3).</summary>
public enum DeclarationShape
{
    /// <summary>Not recognized here (fields, types, helpers, broken code): analyzed as written.</summary>
    Other,

    /// <summary><c>void On(...)</c>.</summary>
    Reaction,

    /// <summary>A get-only property: the definition of a global (or one part of an additive one).</summary>
    GlobalDefinition,

    /// <summary>A method returning a value whose parameters are all <c>in</c> per-entity variables: a per-entity definition.</summary>
    PerEntityDefinition,

    /// <summary>Such a method that is one part of an additive global definition (<c>Screen</c>, or a name with several parts).</summary>
    DefinitionPart,
}

/// <summary>One fragment's declaration as the mangler sees it.</summary>
/// <param name="Name">The declared name: the variable a definition defines, or "On".</param>
/// <param name="Type">For definitions: the value type as written.</param>
/// <param name="Params">For definitions with <c>in</c> parameters: their names, in order.</param>
/// <param name="Mangled">The internal name the declaration gets, or null if it keeps its own.</param>
public sealed record ShapedDeclaration(string Fragment, DeclarationShape Shape, string Name, string? Type, IReadOnlyList<string> Params, string? Mangled, int IdentifierStart);

/// <summary>
/// Reactions are all named <c>On</c>, and definitions share their variable's name (one per part), so the C# compilation
/// needs other names for them (REACTIONS_SPEC 4.2): each such declaration's identifier is replaced, in place, by an
/// internal name of the same length (its last character becomes a CJK ideograph numbered by the fragment), so every
/// position in a fragment stays where it was. The variable itself is declared in a generated tree
/// (<see cref="DeclarationsTree"/>), so code reads <c>GameOver</c> and <c>Speed[e]</c> as variables.
/// </summary>
public sealed class Mangler
{
    private const char First = '一';
    private readonly Dictionary<string, ShapedDeclaration> _byFragment = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _original = new(StringComparer.Ordinal); // mangled → original

    public IReadOnlyDictionary<string, ShapedDeclaration> Declarations => _byFragment;

    /// <summary>Plans the internal names for a program: fragment name → its text. The order of names numbers the fragments.</summary>
    public static Mangler Plan(IEnumerable<KeyValuePair<string, string>> fragments)
    {
        List<KeyValuePair<string, string>> list = fragments.OrderBy(f => f.Key, StringComparer.Ordinal).ToList();
        List<(string Key, MemberDeclarationSyntax? Member)> members = list.Select(f => (f.Key, Member: Member(f.Value))).ToList();

        // Additive globals: Screen, a name with a property definition and other parts, or any name defined more than once.
        List<string> shapes = members.Select(x => x.Member switch
        {
            PropertyDeclarationSyntax p when IsDefinitionProperty(p) => p.Identifier.Text,
            MethodDeclarationSyntax m when !IsVoid(m) && m.ParameterList.Parameters.Count > 0 &&
                                           m.ParameterList.Parameters.All(p => p.Modifiers.Count == 1 && p.Modifiers[0].IsKind(SyntaxKind.InKeyword)) => m.Identifier.Text,
            _ => null,
        }).OfType<string>().ToList();
        HashSet<string> additive = shapes.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        additive.Add("Screen");

        // Per-entity variables: components, then (to a fixed point) per-entity definitions over them.
        HashSet<string> perEntity = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string _, MemberDeclarationSyntax? m) in members)
            if (m is FieldDeclarationSyntax { Declaration.Type: GenericNameSyntax { Identifier.Text: "Component" } } f && f.Declaration.Variables.Count == 1)
                perEntity.Add(f.Declaration.Variables[0].Identifier.Text);
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach ((string _, MemberDeclarationSyntax? m) in members)
                if (m is MethodDeclarationSyntax method && !additive.Contains(method.Identifier.Text) && IsPerEntityShape(method, perEntity) && perEntity.Add(method.Identifier.Text))
                    changed = true;
        }


        Mangler mangler = new Mangler();
        for (int i = 0; i < members.Count; i++)
        {
            (string? fragment, MemberDeclarationSyntax? member) = members[i];
            ShapedDeclaration shaped = member switch
            {
                MethodDeclarationSyntax { Identifier.Text: "On" } m when IsVoid(m) =>
                    new ShapedDeclaration(fragment, DeclarationShape.Reaction, "On", null, [], Mangle("On", i), Start(m.Identifier)),
                PropertyDeclarationSyntax p when IsDefinitionProperty(p) =>
                    new ShapedDeclaration(fragment, DeclarationShape.GlobalDefinition, p.Identifier.Text, p.Type.ToString(), [], Mangle(p.Identifier.Text, i), Start(p.Identifier)),
                MethodDeclarationSyntax m when IsPerEntityShape(m, perEntity) =>
                    new ShapedDeclaration(fragment, additive.Contains(m.Identifier.Text) ? DeclarationShape.DefinitionPart : DeclarationShape.PerEntityDefinition,
                        m.Identifier.Text, m.ReturnType.ToString(), m.ParameterList.Parameters.Select(p => p.Identifier.Text).ToList(),
                        Mangle(m.Identifier.Text, i), Start(m.Identifier)),
                _ => new ShapedDeclaration(fragment, DeclarationShape.Other, "", null, [], null, -1),
            };
            mangler._byFragment[fragment] = shaped;
            if (shaped.Mangled is { } mangled) mangler._original[mangled] = shaped.Name;
        }
        return mangler;
    }

    /// <summary>A fragment's text with its declaration's identifier replaced by the internal name (same length).</summary>
    public string Apply(string fragment, string text)
    {
        if (!_byFragment.TryGetValue(fragment, out ShapedDeclaration? d) || d.Mangled is null || d.IdentifierStart < 0) return text;
        if (d.IdentifierStart + d.Name.Length > text.Length || text.Substring(d.IdentifierStart, d.Name.Length) != d.Name) return text;
        return string.Concat(text.AsSpan(0, d.IdentifierStart), d.Mangled, text.AsSpan(d.IdentifierStart + d.Name.Length));
    }

    /// <summary>Replaces internal names in a text (a diagnostic message, generated source) with the names they stand for.</summary>
    public string Unmangle(string text)
    {
        if (_original.Count == 0 || !text.Any(c => c >= First && c < First + 20000)) return text;
        StringBuilder sb = new StringBuilder(text);
        foreach ((string? mangled, string? original) in _original.OrderByDescending(m => m.Key.Length)) sb.Replace(mangled, original);
        return sb.ToString();
    }

    /// <summary>
    /// The variables the definitions declare, as members code can read: <c>bool GameOver;</c> for a global definition,
    /// <c>Component&lt;float&gt; Speed;</c> for a per-entity one. <c>Screen</c> is a built-in. Names that are also state are left out.
    /// </summary>
    public string DeclarationsTree(IEnumerable<string> stateNames)
    {
        HashSet<string> state = stateNames.ToHashSet(StringComparer.Ordinal);
        StringBuilder sb = new StringBuilder("partial class RippleProgram\n{\n");
        foreach (IGrouping<string, ShapedDeclaration>? group in _byFragment.Values.Where(d => d.Shape is not (DeclarationShape.Other or DeclarationShape.Reaction))
                     .GroupBy(d => d.Name).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            if (group.Key == "Screen" || state.Contains(group.Key)) continue;
            ShapedDeclaration first = group.First();
            sb.AppendLine(first.Shape == DeclarationShape.PerEntityDefinition
                ? $"    private Component<{first.Type}> {group.Key};"
                : $"    private {first.Type} {group.Key};");
        }
        return sb.Append("}\n").ToString();
    }

    public static string Mangle(string name, int index) =>
        (name.Length > 1 ? name[..^1] : "") + (char)(First + index);

    public static bool IsMangled(string name) => name.Length > 0 && name[^1] >= First && name[^1] < First + 20000;

    private static MemberDeclarationSyntax? Member(string text)
    {
        SyntaxList<MemberDeclarationSyntax>? members = CSharpSyntaxTree.ParseText(Analyzer.WrapperPrefix + text + Analyzer.WrapperSuffix, RoslynSetup.ParseOptions)
            .GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault()?.Members;
        return members is { Count: 1 } ? members.Value[0] : null;
    }

    private static int Start(SyntaxToken identifier) => identifier.SpanStart - Analyzer.WrapperPrefix.Length;

    private static bool IsVoid(MethodDeclarationSyntax m) => m.ReturnType is PredefinedTypeSyntax p && p.Keyword.IsKind(SyntaxKind.VoidKeyword);

    /// <summary>A get-only property with a body: <c>T X => …;</c> or <c>T X { get { … } }</c> / <c>{ get => …; }</c>.</summary>
    public static bool IsDefinitionProperty(PropertyDeclarationSyntax p) =>
        p.ExpressionBody is not null ||
        p.AccessorList is { Accessors: [{ Keyword.RawKind: (int)SyntaxKind.GetKeyword } get] } && (get.Body is not null || get.ExpressionBody is not null);

    /// <summary>A method returning a value whose parameters are all <c>in</c> and named after per-entity variables.</summary>
    private static bool IsPerEntityShape(MethodDeclarationSyntax m, IReadOnlySet<string> perEntity) =>
        !IsVoid(m) && m.TypeParameterList is null && m.ParameterList.Parameters.Count > 0 &&
        m.ParameterList.Parameters.All(p => p.Modifiers.Count == 1 && p.Modifiers[0].IsKind(SyntaxKind.InKeyword) && perEntity.Contains(p.Identifier.Text));
}
