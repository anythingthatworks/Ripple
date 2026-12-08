using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Ripple.Core;

/// <summary>
/// The APIs Ripple programs may not use (RP015): I/O, networking, threads, reflection, interop, randomness, per-process hash codes and
/// wall-clock time. Shared by the analyzer and the editor's completion, so both agree.
/// </summary>
public static class ApiRules
{
    public static readonly IReadOnlyList<string> BannedNamespaces =
    [
        "System.IO", "System.Net", "System.Threading", "System.Reflection", "System.Runtime.InteropServices",
        "System.Runtime.Loader", "System.Diagnostics", "System.Security", "Microsoft.Win32",
    ];

    public static readonly IReadOnlySet<string> BannedTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "System.Random", "System.Console", "System.Environment", "System.Activator", "System.AppDomain",
        "System.Type", "System.GC", "System.DateTime", "System.DateTimeOffset", "System.TimeZoneInfo",
        "System.Runtime.CompilerServices.Unsafe", "System.Runtime.CompilerServices.RuntimeHelpers", "System.HashCode",
    };

    /// <summary>Single methods banned on otherwise allowed types (type name + "." + method name).</summary>
    public static readonly IReadOnlySet<string> BannedMethods = new HashSet<string>(StringComparer.Ordinal) { "System.Guid.NewGuid" };

    public static bool IsDisallowed(ISymbol symbol) => BannedReason(symbol) is not null;

    /// <summary>The same rule for a type known only by its namespace and name (completion items from unimported namespaces).</summary>
    public static bool IsDisallowedTypeName(string ns, string name) =>
        BannedNamespaces.Any(b => ns == b || ns.StartsWith(b + ".", StringComparison.Ordinal)) || BannedTypes.Contains(ns + "." + name);

    /// <summary>Why a symbol may not be used, or null if it may. Namespaces count when they are (inside) a banned one.</summary>
    public static string? BannedReason(ISymbol symbol)
    {
        if (symbol is INamespaceSymbol ns)
        {
            string name = ns.ToDisplayString();
            foreach (string banned in BannedNamespaces)
                if (name == banned || name.StartsWith(banned + ".", StringComparison.Ordinal))
                    return $"'{name}' is not allowed: Ripple programs may not use I/O, networking, threads, reflection, or interop.";
            return null;
        }

        if (symbol is IMethodSymbol { Name: "GetType", Parameters.Length: 0 })
            return "'GetType()' (reflection) is not allowed in Ripple programs.";

        if (symbol is IMethodSymbol { Name: "GetHashCode", Parameters.Length: 0 })
            return "'GetHashCode()' is not allowed: hash codes of strings and many other values differ between processes, so anything built on them is not reproducible. Compare values with ==, or key Chaos on the values themselves.";

        if (symbol is IMethodSymbol method && method.ContainingType is { } owner &&
            BannedMethods.Contains(TypeName(owner) + "." + method.Name))
            return method.Name == "NewGuid"
                ? "'Guid.NewGuid()' is not allowed: it differs in every run. Use Chaos(keys) for reproducible variety, or RunSeed for a value that differs between runs."
                : $"'{owner.Name}.{method.Name}' is not allowed in Ripple programs.";

        ITypeSymbol? type = symbol as ITypeSymbol ?? symbol.ContainingType;
        while (type is not null)
        {
            string full = TypeName(type);
            if (BannedTypes.Contains(full))
            {
                return full switch
                {
                    "System.Random" => "System.Random is not allowed; use Chaos(keys), ChaosRange(min, max, keys) or ChaosDirection(keys): pure functions of keys from the game's logic, so runs and replays are reproducible.",
                    "System.HashCode" => "System.HashCode is not allowed: it is seeded differently in every process, so anything built on it is not reproducible.",
                    "System.DateTime" or "System.DateTimeOffset" or "System.TimeZoneInfo" => $"'{full}' is not allowed; use the built-in variable Time so runs are reproducible.",
                    "System.Console" => "System.Console (I/O) is not allowed; show values with the editor's live overlay or draw them from a sink.",
                    _ => $"'{full}' is not allowed in Ripple programs.",
                };
            }
            string containing = type.ContainingNamespace?.ToDisplayString() ?? "";
            foreach (string banned in BannedNamespaces)
                if (containing == banned || containing.StartsWith(banned + ".", StringComparison.Ordinal))
                    return $"'{full}' ({banned}) is not allowed: Ripple programs may not use I/O, networking, threads, reflection, or interop.";
            type = type.ContainingType;
        }
        return null;
    }

    private static string TypeName(ITypeSymbol type) =>
        type.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat.WithGenericsOptions(SymbolDisplayGenericsOptions.None));
}

/// <summary>The constructs RP006 rejects, by keyword. Shared by the analyzer and the editor's completion.</summary>
public static class ConstructRules
{
    /// <summary>Modifier keywords that are never allowed, with the reason the analyzer reports.</summary>
    public static readonly IReadOnlyDictionary<SyntaxKind, string> DisallowedModifiers = new Dictionary<SyntaxKind, string>
    {
        [SyntaxKind.StaticKeyword] = "'static' is not allowed: every declaration already belongs to the one program",
        [SyntaxKind.AsyncKeyword] = "'async' is not allowed: listeners run synchronously within a frame",
        [SyntaxKind.UnsafeKeyword] = "'unsafe' code is not allowed",
        [SyntaxKind.ExternKeyword] = "'extern' is not allowed",
        [SyntaxKind.VolatileKeyword] = "'volatile' is not allowed",
    };

    /// <summary>Every keyword whose construct RP006 rejects: the modifiers above plus await, lock, fixed, class, interface, namespace.</summary>
    public static readonly IReadOnlySet<string> DisallowedKeywords = new HashSet<string>(
        DisallowedModifiers.Keys.Select(k => SyntaxFacts.GetText(k))
            .Concat(["await", "lock", "fixed", "class", "interface", "namespace", "event"]),
        StringComparer.Ordinal);
}

/// <summary>
/// RP024: which iterations visit items in hash order, and which element types hash differently in each process. Shared by
/// the analyzer and its quick fix.
/// </summary>
public static class HashOrder
{
    /// <summary>Order-insensitive LINQ methods: calling them on a hash-ordered collection is fine.</summary>
    private static readonly IReadOnlySet<string> OrderInsensitive = new HashSet<string>(StringComparer.Ordinal)
    {
        "Count", "LongCount", "Any", "All", "Contains", "ToImmutableHashSet", "ToHashSet", "ToImmutableSortedSet",
        "ToImmutableSortedDictionary", "ToImmutableDictionary", "ToDictionary", "Order", "OrderBy", "OrderByDescending",
        "OrderDescending", "Min", "Max", "MinBy", "MaxBy",
    };

    /// <summary>A hash-ordered immutable collection being iterated, and the element (or key) type whose hash decides the order.</summary>
    public sealed record Iteration(string Collection, ITypeSymbol Key, string Sorted);

    /// <summary>
    /// The hash-ordered collection a <c>foreach</c> or an order-sensitive LINQ call iterates, or null. <c>.Keys</c> and
    /// <c>.Values</c> of an ImmutableDictionary are ordered by its keys.
    /// </summary>
    public static Iteration? Iterated(ExpressionSyntaxInfo source)
    {
        ITypeSymbol? type = source.Type;
        if (source.MemberName is "Keys" or "Values" && source.ReceiverType is { } receiver) type = receiver;
        if (type is not INamedTypeSymbol { IsGenericType: true } named || named.ContainingNamespace?.ToDisplayString() != "System.Collections.Immutable")
            return null;
        return named.Name switch
        {
            "ImmutableHashSet" => new Iteration("ImmutableHashSet", named.TypeArguments[0], "ImmutableSortedSet"),
            "ImmutableDictionary" => new Iteration("ImmutableDictionary", named.TypeArguments[0], "ImmutableSortedDictionary"),
            _ => null,
        };
    }

    public static ExpressionSyntaxInfo Describe(SemanticModel model, Microsoft.CodeAnalysis.CSharp.Syntax.ExpressionSyntax source) =>
        source is Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax access
            ? new ExpressionSyntaxInfo(model.GetTypeInfo(source).Type, access.Name.Identifier.Text, model.GetTypeInfo(access.Expression).Type)
            : new ExpressionSyntaxInfo(model.GetTypeInfo(source).Type, null, null);

    /// <summary>Whether a LINQ (or other extension) method observes iteration order.</summary>
    public static bool IsOrderSensitive(IMethodSymbol method) =>
        method.IsExtensionMethod && method.ContainingNamespace?.ToDisplayString() is "System.Linq" or "System.Collections.Immutable" &&
        !OrderInsensitive.Contains(method.Name);

    /// <summary>Why a type's hash differs between processes, or null if it is the same in every process.</summary>
    public static string? WhyUnstable(ITypeSymbol type) => WhyUnstable(type, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default));

    private static string? WhyUnstable(ITypeSymbol type, HashSet<ITypeSymbol> seen)
    {
        if (!seen.Add(type)) return null;
        if (type.SpecialType == SpecialType.System_String) return "strings hash differently in each process";
        if (type.TypeKind == TypeKind.Enum || type.SpecialType is >= SpecialType.System_Boolean and <= SpecialType.System_Double or SpecialType.System_Decimal)
            return null;
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
            return WhyUnstable(nullable.TypeArguments[0], seen);
        if (type is INamedTypeSymbol { IsTupleType: true })
            return "tuples hash through System.HashCode, which is seeded differently in each process";
        string ns = type.ContainingNamespace?.ToDisplayString() ?? "";
        if (ns == "System.Numerics")
            return $"{type.Name} hashes through System.HashCode, which is seeded differently in each process";
        // Records, structs and record structs (the program's own and the built-ins such as Entity and Color) hash their
        // fields with fixed arithmetic, so they are as stable as their fields.
        if (type.IsRecord || type.TypeKind == TypeKind.Struct)
        {
            foreach (IFieldSymbol? field in type.GetMembers().OfType<IFieldSymbol>().Where(f => !f.IsStatic && !f.IsConst))
                if (WhyUnstable(field.Type, seen) is { } inner)
                    return $"{type.Name} contains {(field.IsImplicitlyDeclared ? field.AssociatedSymbol?.Name ?? field.Name : field.Name)}, and {inner}";
            return null;
        }
        if (type.IsReferenceType) return $"{type.Name} hashes by reference, so its order is not even the same from one run to the next";
        return null;
    }

    /// <summary>Whether the Sorted variant can order this element type without a custom comparer.</summary>
    public static bool IsComparable(ITypeSymbol type) =>
        type.SpecialType != SpecialType.None || type.TypeKind == TypeKind.Enum ||
        type.AllInterfaces.Any(i => i.Name == "IComparable" && i.ContainingNamespace?.ToDisplayString() == "System");
}

/// <summary>What <see cref="HashOrder.Iterated"/> needs to know about an iterated expression.</summary>
/// <param name="Type">The expression's type.</param>
/// <param name="MemberName">The member name when the expression is a member access (<c>d.Keys</c>), else null.</param>
/// <param name="ReceiverType">The type of that member access's receiver, else null.</param>
public sealed record ExpressionSyntaxInfo(ITypeSymbol? Type, string? MemberName, ITypeSymbol? ReceiverType);
