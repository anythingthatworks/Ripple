using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ripple.Core;

public enum VariableKind { Global, Component, Event, Builtin }

public enum ListenerKind { Global, PerEntity }

/// <summary>A state variable: a global, a component table, an event channel, or a built-in.</summary>
public sealed class VariableDecl
{
    public required string Name { get; init; }
    public required VariableKind Kind { get; init; }

    /// <summary>Short display type (the component/event element type for tables and events).</summary>
    public required string TypeName { get; init; }

    /// <summary>Fully qualified element type for generated code, e.g. <c>global::System.Numerics.Vector2</c>.</summary>
    public string? FullTypeName { get; init; }

    public ITypeSymbol? ValueType { get; init; }
    public ExpressionSyntax? Initializer { get; init; }
    public string? Fragment { get; init; }
}

public sealed record ListenerParam(string Component, RefKind RefKind, bool IsPrevious, string FullTypeName)
{
    public bool IsRef => RefKind == RefKind.Ref;
}

/// <summary>A global or per-entity listener, with the reads and writes extracted from its body.</summary>
public sealed class ListenerDecl
{
    public required string Name { get; init; }
    public required ListenerKind Kind { get; init; }
    public required string Fragment { get; init; }
    public required IMethodSymbol Symbol { get; init; }
    public required MethodDeclarationSyntax Syntax { get; init; }
    public IReadOnlyList<ListenerParam> Params { get; init; } = [];
    public bool HasEntityParam { get; init; }

    public SortedSet<string> Reads { get; } = new(StringComparer.Ordinal);
    public SortedSet<string> Writes { get; } = new(StringComparer.Ordinal);
    public SortedSet<string> PreviousReads { get; } = new(StringComparer.Ordinal);

    /// <summary>Components this listener writes only to entities it just spawned (initialization, not ownership).</summary>
    public SortedSet<string> SpawnInitWrites { get; } = new(StringComparer.Ordinal);
    public SortedSet<string> Calls { get; } = new(StringComparer.Ordinal);

    /// <summary>Where each read, write, previous-read and helper call happens, keyed by (target, edge kind).</summary>
    public List<EdgeSite> Sites { get; } = [];

    /// <summary>A listener that writes no variables. Sinks run in the draw phase and may draw.</summary>
    public bool IsSink => Writes.Count == 0;

    public bool ReadsAndWrites(string variable) => Reads.Contains(variable) && Writes.Contains(variable);

    /// <summary>Whether a write to the variable orders this listener before the variable's readers (spawn initialization does not).</summary>
    public bool OrdersWrite(string variable) => Writes.Contains(variable) && !SpawnInitWrites.Contains(variable);
}

/// <summary>A pure helper method.</summary>
public sealed class HelperDecl
{
    public required string Name { get; init; }
    public required string Fragment { get; init; }
    public required IMethodSymbol Symbol { get; init; }
    public SortedSet<string> Calls { get; } = new(StringComparer.Ordinal);

    /// <summary>Where this helper calls other helpers.</summary>
    public List<EdgeSite> Sites { get; } = [];
}

/// <summary>One source location behind an edge from or to a listener/helper.</summary>
public sealed record EdgeSite(string Target, string Kind, SourceLocation Location);

public enum DataTypeKind { Record, Struct, Enum, Constant }

/// <summary>A record, struct, enum, or named constant. Not part of the graph.</summary>
public sealed record DataTypeDecl(string Name, DataTypeKind Kind, string Fragment);
