using Microsoft.CodeAnalysis;

namespace Ripple.Core;

/// <summary>
/// Decides whether a type is immutable enough to hold program state: every change to state must be
/// visible as an assignment to a variable (section 4.1).
/// </summary>
public static class TypeRules
{
    /// <summary>Whether a type may hold program state (RP008).</summary>
    public static bool IsImmutable(ITypeSymbol type) => WhyMutable(type) is null;

    /// <summary>Whether values of the type can be summed with +: numbers, strings, or a type with an operator + of its own.</summary>
    public static bool HasAddition(ITypeSymbol type) =>
        type.SpecialType is >= SpecialType.System_SByte and <= SpecialType.System_Double or SpecialType.System_String ||
        type.GetMembers("op_Addition").OfType<IMethodSymbol>().Any(m => m.Parameters.Length == 2 && SymbolEqualityComparer.Default.Equals(m.Parameters[0].Type, type));

    /// <summary>Returns null if the type is allowed, otherwise a human-readable reason.</summary>
    public static string? WhyMutable(ITypeSymbol type) => WhyMutable(type, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default));

    private static string? WhyMutable(ITypeSymbol type, HashSet<ITypeSymbol> visiting)
    {
        if (type is IErrorTypeSymbol) return null; // already reported as a compile error
        if (!visiting.Add(type)) return null;     // recursive record; judged by its other members
        try
        {
            switch (type.SpecialType)
            {
                case SpecialType.System_Boolean:
                case SpecialType.System_Char:
                case SpecialType.System_SByte:
                case SpecialType.System_Byte:
                case SpecialType.System_Int16:
                case SpecialType.System_UInt16:
                case SpecialType.System_Int32:
                case SpecialType.System_UInt32:
                case SpecialType.System_Int64:
                case SpecialType.System_UInt64:
                case SpecialType.System_Decimal:
                case SpecialType.System_Single:
                case SpecialType.System_Double:
                case SpecialType.System_String:
                case SpecialType.System_DateTime:
                    return null;
                case SpecialType.System_Object:
                    return "'object' can hold any mutable value";
            }

            if (type.TypeKind == TypeKind.Enum) return null;
            if (type is IArrayTypeSymbol) return $"arrays are mutable; use ImmutableArray<{((IArrayTypeSymbol)type).ElementType.ToDisplayString()}> instead";
            if (type is ITypeParameterSymbol) return "generic type parameters are not allowed in state";
            if (type is IPointerTypeSymbol or IFunctionPointerTypeSymbol) return "pointers are not allowed";
            if (type.TypeKind == TypeKind.Delegate) return "delegates can capture mutable state";
            if (type is not INamedTypeSymbol named) return $"'{type.ToDisplayString()}' is not a supported state type";

            var ns = named.ContainingNamespace?.ToDisplayString() ?? "";

            if (ns == "Ripple.Builtins")
            {
                return named.Name is "Entity" or "Color" or "InputState" or "Key" or "DrawList" or "Written" or "Changed" or "ClientInput" or "ClientAction" || named.BaseType?.Name == "DrawCommand" || named.Name == "DrawCommand"
                    ? null
                    : $"'{named.Name}' cannot be stored in a variable";
            }

            if (named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
                return WhyMutable(named.TypeArguments[0], visiting);

            if (ns == "System.Collections.Immutable")
            {
                foreach (var arg in named.TypeArguments)
                    if (WhyMutable(arg, visiting) is { } reason)
                        return $"element type '{arg.ToDisplayString()}' is mutable: {reason}";
                return null;
            }

            if (named.IsTupleType)
            {
                foreach (var element in named.TupleElements)
                    if (WhyMutable(element.Type, visiting) is { } reason)
                        return $"tuple element '{element.Name}' is mutable: {reason}";
                return null;
            }

            if (named.TypeKind == TypeKind.Struct)
            {
                // Structs have copy semantics, so assigning a member is visible as a write to the
                // variable. Their fields must still not point at shared mutable objects.
                foreach (var field in named.GetMembers().OfType<IFieldSymbol>())
                {
                    if (field.IsStatic || field.IsConst) continue;
                    if (WhyMutable(field.Type, visiting) is { } reason)
                        return $"field '{field.Name}' of struct '{named.Name}' is mutable: {reason}";
                }
                return null;
            }

            if (named.TypeKind == TypeKind.Class && named.IsRecord)
            {
                foreach (var member in named.GetMembers())
                {
                    if (member.IsStatic) continue;
                    if (member is IPropertySymbol { SetMethod: { IsInitOnly: false } } prop)
                        return $"record '{named.Name}' has a settable property '{prop.Name}'; use 'init' instead of 'set'";
                    if (member is IFieldSymbol field && !field.IsReadOnly && !field.IsImplicitlyDeclared)
                        return $"record '{named.Name}' has a mutable field '{field.Name}'";
                    if (member is IFieldSymbol f2 && WhyMutable(f2.Type, visiting) is { } reason)
                        return $"record '{named.Name}' member '{f2.AssociatedSymbol?.Name ?? f2.Name}' is mutable: {reason}";
                }
                return null;
            }

            return $"'{type.ToDisplayString()}' is a mutable reference type";
        }
        finally
        {
            visiting.Remove(type);
        }
    }
}
