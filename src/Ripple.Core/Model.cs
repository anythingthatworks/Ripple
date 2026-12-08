using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ripple.Core;

/// <summary>
/// A variable's shape (REACTIONS_SPEC 3.1): a global (one value), a component (one value per entity), or a built-in
/// variable of the world. Whether it is state or defined is <see cref="VariableDecl.Definition"/>.
/// </summary>
public enum VariableKind { Global, Component, Builtin }

/// <summary>Who owns a built-in variable (REACTIONS_SPEC 7): the world writes inputs and reads outputs.</summary>
public enum WorldRole { None, Input, Output }

/// <summary>A reaction iterates entities (per entity) or not.</summary>
public enum ListenerKind { Global, PerEntity }

/// <summary>How a trigger fires (REACTIONS_SPEC 4.1): on every write, or when the settled value differs from the start value.</summary>
public enum TriggerMode { OnSet, OnChange }

/// <summary>The trigger parameter's form: <c>T Name</c>, <c>Changed&lt;T&gt; Name</c> or <c>Written&lt;T&gt; Name</c> (each possibly in <c>Next&lt;…&gt;</c>).</summary>
public enum TriggerForm { Value, Changed, Written, Rising }

/// <summary>How a reaction's writes to a variable combine with other reactions' (REACTIONS_SPEC 5.2).</summary>
public enum WriteKind { Set, Add }

/// <summary>A variable: state (a global or component) or defined, or a built-in variable of the world.</summary>
public sealed class VariableDecl
{
    public required string Name { get; init; }
    public required VariableKind Kind { get; init; }

    /// <summary>Short display type (the element type for components and per-entity definitions).</summary>
    public required string TypeName { get; init; }

    /// <summary>Fully qualified value type for generated code, e.g. <c>global::System.Numerics.Vector2</c>.</summary>
    public string? FullTypeName { get; init; }

    public ITypeSymbol? ValueType { get; init; }
    public ExpressionSyntax? Initializer { get; init; }
    public string? Fragment { get; init; }

    /// <summary>For built-ins: an input the world writes, or an output it reads.</summary>
    public WorldRole World { get; init; }

    /// <summary>[Watch]: live play pauses when it becomes true.</summary>
    public bool Watch { get; init; }

    /// <summary>[View]: a picture of the program (SVG markup) the editor draws next to its values.</summary>
    public bool View { get; init; }

    /// <summary>The definition of a defined variable (REACTIONS_SPEC 3.2); null for state.</summary>
    public DefinitionDecl? Definition { get; set; }

    public bool IsDefined => Definition is not null;

    /// <summary>One value per entity: a component or a per-entity definition.</summary>
    public bool PerEntity => Kind == VariableKind.Component;
}

/// <summary>
/// A definition (REACTIONS_SPEC 3.2): the code that computes a defined variable from what it reads. A global definition
/// has one part, or, if additive (3.3), several parts keyed by their entity sets whose values sum. A per-entity
/// definition has one part with <c>in</c> component parameters.
/// </summary>
public sealed class DefinitionDecl
{
    public required string Variable { get; init; }
    public required bool PerEntity { get; init; }
    public required bool Additive { get; init; }
    public required string TypeName { get; init; }
    public required string FullTypeName { get; init; }
    public ITypeSymbol? ValueType { get; init; }

    /// <summary>The parts, in the order they sum: by key (the entity set; the global part, with none, first).</summary>
    public List<DefinitionPart> Parts { get; } = [];

    /// <summary>Everything the definition reads, over all parts (its <c>in</c> components included).</summary>
    public SortedSet<string> Reads { get; } = new(StringComparer.Ordinal);

    /// <summary>The fragment of the first part, for navigation.</summary>
    public string Fragment => Parts.FirstOrDefault()?.Fragment ?? Variable;
}

/// <summary>One part of a definition: a property (no entity set) or a method with <c>in</c> component parameters.</summary>
public sealed class DefinitionPart
{
    public required string Fragment { get; init; }

    /// <summary>The C# member that computes it (its internal name; see <see cref="Mangler"/>).</summary>
    public required string MemberName { get; init; }
    public required MemberDeclarationSyntax Syntax { get; init; }
    public required ISymbol Symbol { get; init; }

    /// <summary>The <c>in</c> parameters, in declaration order: the per-entity variables the part is computed for.</summary>
    public required IReadOnlyList<ListenerParam> Params { get; init; }

    /// <summary>The entity set as a key: the <c>in</c> variables sorted by name, space-separated ("" for a global part).</summary>
    public string Key => string.Join(" ", Params.Select(p => p.Component).Order(StringComparer.Ordinal));

    public SortedSet<string> Reads { get; } = new(StringComparer.Ordinal);
    public SortedSet<string> Calls { get; } = new(StringComparer.Ordinal);
    public List<EdgeSite> Sites { get; } = [];
}

/// <summary>A trigger parameter (REACTIONS_SPEC 4.1): a by-value parameter named after a variable.</summary>
public sealed class TriggerDecl
{
    public required string Variable { get; init; }
    public required TriggerMode Mode { get; init; }
    public required TriggerForm Form { get; init; }

    /// <summary>The trigger names a per-entity variable: the reaction runs per entity whose value was written or changed.</summary>
    public required bool IsComponent { get; init; }

    /// <summary>The value type the parameter carries, fully qualified (the element type for per-entity variables).</summary>
    public required string FullTypeName { get; init; }

    /// <summary><c>Next&lt;…&gt;</c>: delivered at the start of the next instant (REACTIONS_SPEC 6).</summary>
    public bool Next { get; init; }

    /// <summary>The runtime's name for a trigger delivered next instant.</summary>
    public bool Deferred => Next;
}

/// <summary>A per-entity <c>ref</c>/<c>in</c> parameter named after a per-entity variable.</summary>
public sealed record ListenerParam(string Component, RefKind RefKind, string FullTypeName)
{
    public bool IsRef => RefKind == RefKind.Ref;
}

/// <summary>What a reaction parameter is, in declaration order (the generated runner passes them in this order).</summary>
public enum ParameterRole { Entity, Trigger, Iteration }

public sealed record ParameterSlot(ParameterRole Role, int Index);

/// <summary>
/// A reaction's key (REACTIONS_SPEC 4.2): its trigger (variable, kind, and whether it is <c>Next</c>) and its iteration set.
/// At most one reaction per key. <see cref="Id"/> is also its file name (10).
/// </summary>
public sealed record ReactionKey(string Variable, TriggerMode Mode, bool Next, IReadOnlyList<string> Iteration, bool Entity, bool Rising = false)
{
    /// <summary>"on Written DeltaTime per Position Velocity", "on Next Blink", "on Written Hit with Entity".</summary>
    public string Id =>
        "on " + (Next ? "Next " : "") + (Mode == TriggerMode.OnSet ? "Written " : "") + (Rising ? "Rising " : "") + Variable +
        (Iteration.Count > 0 ? " per " + string.Join(" ", Iteration) : "") + (Entity ? " with Entity" : "");

    /// <summary>"each frame, per Position, Velocity", "when CanFire changes", "next frame, on every Blink write".</summary>
    public string Label(Func<string, bool>? isTag = null)
    {
        string when = (Mode, Variable) switch
        {
            (TriggerMode.OnSet, "DeltaTime") => "each frame",
            (TriggerMode.OnSet, _) => $"on every {Variable} write",
            _ when Rising => $"when {Variable} becomes true",
            _ => $"when {Variable} changes",
        };
        if (Next) when = "next frame, " + when;
        if (Iteration.Count == 0) return when;
        string? tag = isTag is null ? null : Iteration.FirstOrDefault(isTag);
        return when + ", per " + (tag ?? string.Join(", ", Iteration));
    }

    public bool Equals(ReactionKey? other) => other is not null && Id == other.Id;
    public override int GetHashCode() => Id.GetHashCode(StringComparison.Ordinal);
}

/// <summary>
/// A reaction (REACTIONS_SPEC 4): it runs when its trigger fires, and reads and writes variables. It has no name: its id
/// is its key. (The class keeps its old name, ListenerDecl.)
/// </summary>
public sealed class ListenerDecl
{
    /// <summary>The key's id ("on Written DeltaTime per Position Velocity"), unique in the program.</summary>
    public required string Name { get; init; }

    /// <summary>The C# method's internal name (unique, see <see cref="Mangler"/>).</summary>
    public required string MethodName { get; init; }
    public required ListenerKind Kind { get; init; }
    public required string Fragment { get; init; }
    public required IMethodSymbol Symbol { get; init; }
    public required MethodDeclarationSyntax Syntax { get; init; }
    public ReactionKey? Key { get; init; }

    /// <summary>The editor's label, from the key ("each frame, per Position, Velocity").</summary>
    public string Label { get; set; } = "";

    /// <summary>The trigger parameters (exactly one in a valid program), in declaration order.</summary>
    public IReadOnlyList<TriggerDecl> Triggers { get; init; } = [];

    /// <summary>The per-entity iteration parameters (<c>ref</c>/<c>in</c>), in declaration order.</summary>
    public IReadOnlyList<ListenerParam> Params { get; init; } = [];

    /// <summary>Every parameter in declaration order, with what it is.</summary>
    public IReadOnlyList<ParameterSlot> Slots { get; init; } = [];

    public bool HasEntityParam { get; init; }

    /// <summary>Variables read in the body (the start snapshot, REACTIONS_SPEC 4.3). Read edges never cause runs or ordering.</summary>
    public SortedSet<string> Reads { get; } = new(StringComparer.Ordinal);

    /// <summary>Variables written.</summary>
    public SortedSet<string> Writes { get; } = new(StringComparer.Ordinal);

    /// <summary>For each written variable, whether every write adds (<c>+=</c>, <c>-=</c>, <c>++</c>, <c>--</c>) or some sets.</summary>
    public Dictionary<string, WriteKind> WriteKinds { get; } = new(StringComparer.Ordinal);

    /// <summary>Components this reaction writes only to entities it just spawned (initialization: no ordering, no triggers this instant).</summary>
    public SortedSet<string> SpawnInitWrites { get; } = new(StringComparer.Ordinal);

    /// <summary>Components the entities it spawns are given (for derived groups, REACTIONS_SPEC 8.4).</summary>
    public SortedSet<string> SpawnsWith => SpawnInitWrites;

    /// <summary>Helpers it calls (not graph edges).</summary>
    public SortedSet<string> Calls { get; } = new(StringComparer.Ordinal);

    /// <summary>Where each trigger, read, write and helper call happens.</summary>
    public List<EdgeSite> Sites { get; } = [];

    /// <summary>The trigger mode: on-set or on-change.</summary>
    public TriggerMode Mode => Triggers.Any(t => t.Mode == TriggerMode.OnSet) ? TriggerMode.OnSet : TriggerMode.OnChange;

    /// <summary>The trigger names a per-entity variable: one run per triggering entity.</summary>
    public bool HasComponentTrigger => Triggers.Any(t => t.IsComponent);

    public WriteKind KindOfWrite(string variable) => WriteKinds.GetValueOrDefault(variable, WriteKind.Set);

    /// <summary>Whether a write to the variable orders this reaction before the variable's listeners (spawn initialization does not).</summary>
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
/// One source location behind an edge from or to a reaction, definition or helper. <see cref="Kind"/> is an edge kind
/// (trigger, next, defines, read, write, spawnInit) or "call"; for writes, <see cref="Mark"/> says "set" or "add".
/// </summary>
public sealed record EdgeSite(string Target, string Kind, SourceLocation Location, string? Mark = null);

public enum DataTypeKind { Record, Struct, Enum, Constant }

/// <summary>A record, struct, enum, or named constant. Not part of the graph.</summary>
public sealed record DataTypeDecl(string Name, DataTypeKind Kind, string Fragment);
