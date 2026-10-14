using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ripple.Core;

/// <summary>A variable's shape (TRIGGERS_SPEC 3.1): a global, a component table, or a built-in variable of the world.</summary>
public enum VariableKind { Global, Component, Builtin }

/// <summary>Who owns a built-in variable (TRIGGERS_SPEC 4): the world writes inputs and reads outputs.</summary>
public enum WorldRole { None, Input, Output }

/// <summary>A function iterates entities (per-entity) or not.</summary>
public enum ListenerKind { Global, PerEntity }

/// <summary>How a trigger fires (TRIGGERS_SPEC 1): on every write, or when the settled value differs from the start value.</summary>
public enum TriggerMode { OnSet, OnChange }

/// <summary>The trigger parameter's form: <c>T Name</c>, <c>Changed&lt;T&gt; Name</c> or <c>Written&lt;T&gt; Name</c>.</summary>
public enum TriggerForm { Value, Changed, Written }

/// <summary>How a function's writes to a variable combine with other functions' (TRIGGERS_SPEC 6).</summary>
public enum WriteKind { Set, Add }

/// <summary>A state variable: a global, a component table, or a built-in variable of the world.</summary>
public sealed class VariableDecl
{
    public required string Name { get; init; }
    public required VariableKind Kind { get; init; }

    /// <summary>Short display type (the element type for components).</summary>
    public required string TypeName { get; init; }

    /// <summary>Fully qualified value type for generated code, e.g. <c>global::System.Numerics.Vector2</c>.</summary>
    public string? FullTypeName { get; init; }

    public ITypeSymbol? ValueType { get; init; }
    public ExpressionSyntax? Initializer { get; init; }
    public string? Fragment { get; init; }

    /// <summary>For built-ins: an input the world writes, or an output it reads.</summary>
    public WorldRole World { get; init; }
}

/// <summary>
/// A trigger parameter (TRIGGERS_SPEC 3.3): a by-value parameter named after a variable. <see cref="Deferred"/> is set by
/// the ordering when this edge is the one chosen to break a feedback loop (5.3).
/// </summary>
public sealed class TriggerDecl
{
    public required string Variable { get; init; }
    public required TriggerMode Mode { get; init; }
    public required TriggerForm Form { get; init; }

    /// <summary>The trigger names a component: the function runs per entity whose entry was written or changed.</summary>
    public required bool IsComponent { get; init; }

    /// <summary>The value type the parameter carries, fully qualified (the element type for components).</summary>
    public required string FullTypeName { get; init; }

    public bool Deferred { get; set; }
}

/// <summary>A per-entity <c>ref</c>/<c>in</c> parameter named after a component (iteration, as before).</summary>
public sealed record ListenerParam(string Component, RefKind RefKind, string FullTypeName)
{
    public bool IsRef => RefKind == RefKind.Ref;
}

/// <summary>What a function parameter is, in declaration order (the generated runner passes them in this order).</summary>
public enum ParameterRole { Entity, Trigger, Iteration }

public sealed record ParameterSlot(ParameterRole Role, int Index);

/// <summary>
/// A function (TRIGGERS_SPEC 1): it runs when one of its trigger variables is written or changes, and reads and writes
/// variables. (The class keeps its old name, ListenerDecl.)
/// </summary>
public sealed class ListenerDecl
{
    public required string Name { get; init; }
    public required ListenerKind Kind { get; init; }
    public required string Fragment { get; init; }
    public required IMethodSymbol Symbol { get; init; }
    public required MethodDeclarationSyntax Syntax { get; init; }

    /// <summary>The trigger parameters, in declaration order.</summary>
    public IReadOnlyList<TriggerDecl> Triggers { get; init; } = [];

    /// <summary>The per-entity iteration parameters (<c>ref</c>/<c>in</c>), in declaration order.</summary>
    public IReadOnlyList<ListenerParam> Params { get; init; } = [];

    /// <summary>Every parameter in declaration order, with what it is.</summary>
    public IReadOnlyList<ParameterSlot> Slots { get; init; } = [];

    public bool HasEntityParam { get; init; }

    /// <summary>Variables read in the body (the start snapshot, TRIGGERS_SPEC 2.1). Read edges never cause runs or ordering.</summary>
    public SortedSet<string> Reads { get; } = new(StringComparer.Ordinal);

    /// <summary>Variables written.</summary>
    public SortedSet<string> Writes { get; } = new(StringComparer.Ordinal);

    /// <summary>For each written variable, whether every write adds (<c>+=</c>, <c>-=</c>, <c>++</c>, <c>--</c>) or some sets.</summary>
    public Dictionary<string, WriteKind> WriteKinds { get; } = new(StringComparer.Ordinal);

    /// <summary>Components this function writes only to entities it just spawned (initialization: no ordering, no triggers this instant).</summary>
    public SortedSet<string> SpawnInitWrites { get; } = new(StringComparer.Ordinal);

    /// <summary>Helpers it calls (not graph edges).</summary>
    public SortedSet<string> Calls { get; } = new(StringComparer.Ordinal);

    /// <summary>Where each trigger, read, write and helper call happens.</summary>
    public List<EdgeSite> Sites { get; } = [];

    /// <summary>The trigger mode: on-set (exactly one trigger) or on-change.</summary>
    public TriggerMode Mode => Triggers.Any(t => t.Mode == TriggerMode.OnSet) ? TriggerMode.OnSet : TriggerMode.OnChange;

    /// <summary>The triggers name components: one run per triggering entity.</summary>
    public bool HasComponentTrigger => Triggers.Any(t => t.IsComponent);

    public WriteKind KindOfWrite(string variable) => WriteKinds.GetValueOrDefault(variable, WriteKind.Set);

    /// <summary>Whether a write to the variable orders this function before the variable's trigger listeners (spawn initialization does not).</summary>
    public bool OrdersWrite(string variable) => Writes.Contains(variable) && !SpawnInitWrites.Contains(variable);

    public bool TriggersOn(string variable) => Triggers.Any(t => t.Variable == variable);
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

/// <summary>
/// One source location behind an edge from or to a function or helper. <see cref="Kind"/> is an edge kind (onSet, onChange,
/// read, write, spawnInit) or "call"; for writes, <see cref="Mark"/> says "set" or "add".
/// </summary>
public sealed record EdgeSite(string Target, string Kind, SourceLocation Location, string? Mark = null);

public enum DataTypeKind { Record, Struct, Enum, Constant }

/// <summary>A record, struct, enum, or named constant. Not part of the graph.</summary>
public sealed record DataTypeDecl(string Name, DataTypeKind Kind, string Fragment);
