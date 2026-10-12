using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using Ripple.Builtins;

namespace Ripple.Core;

internal enum AccessKind { Read, Write, ReadWrite, PreviousRead }

/// <param name="SpawnInit">A component write to an entity spawned in the same listener (<c>var e = Spawn(); Position[e] = ...</c>).</param>
internal sealed record Access(string Variable, AccessKind Kind, Location Location, bool SpawnInit = false);

internal sealed record NamedUse(string Name, Location Location);

internal sealed record UseError(string Code, string Message, Location Location);

/// <summary>Everything the analyzer needs to know about one method body or initializer.</summary>
internal sealed class BodyFacts
{
    public List<Access> Accesses { get; } = [];
    public List<NamedUse> DrawingCalls { get; } = [];
    public List<NamedUse> HelperCalls { get; } = [];
    public List<NamedUse> ListenerCalls { get; } = [];
    public List<UseError> Errors { get; } = [];
}

/// <summary>Symbols of the program being analyzed, used to recognize variables and built-ins.</summary>
internal sealed class ProgramSymbols
{
    public required INamedTypeSymbol Program { get; init; }
    public required INamedTypeSymbol ProgramBase { get; init; }
    public required INamedTypeSymbol ComponentDefinition { get; init; }
    public required INamedTypeSymbol EventDefinition { get; init; }
    public required INamedTypeSymbol EntityType { get; init; }
    public required INamedTypeSymbol PreviousAttribute { get; init; }

    public Dictionary<string, VariableDecl> Variables { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Listeners { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Helpers { get; } = new(StringComparer.Ordinal);

    public bool IsProgramMember(ISymbol? s) => s is not null && SymbolEqualityComparer.Default.Equals(s.ContainingType?.OriginalDefinition, Program);

    public bool IsBuiltinMember(ISymbol? s) => s is not null && SymbolEqualityComparer.Default.Equals(s.ContainingType?.OriginalDefinition, ProgramBase);

    public bool TryGetVariable(IFieldSymbol field, out VariableDecl variable)
    {
        variable = null!;
        return IsProgramMember(field) && !field.IsConst && Variables.TryGetValue(field.Name, out variable!);
    }

    public bool IsTable(ITypeSymbol? type, out bool isEvent)
    {
        isEvent = false;
        if (type is not INamedTypeSymbol { IsGenericType: true } named) return false;
        var def = named.OriginalDefinition;
        if (SymbolEqualityComparer.Default.Equals(def, ComponentDefinition)) return true;
        if (SymbolEqualityComparer.Default.Equals(def, EventDefinition)) { isEvent = true; return true; }
        return false;
    }
}

/// <summary>
/// Walks a method body's <see cref="IOperation"/> tree and records every read, write and previous-read
/// of a program variable, including inside lambdas and local functions (section 5.1).
/// </summary>
internal static class AccessCollector
{
    public static BodyFacts Collect(IOperation root, ProgramSymbols symbols)
    {
        var facts = new BodyFacts();
        var privateSpawned = PrivateSpawnedLocals(root, symbols);
        foreach (var op in root.DescendantsAndSelf())
        {
            switch (op)
            {
                case IFieldReferenceOperation field when symbols.TryGetVariable(field.Field, out var variable):
                    if (IsPreviousArgument(field, symbols)) break; // handled at the Previous(...) call
                    RecordVariableUse(field, variable, facts, privateSpawned);
                    break;

                case IPropertyReferenceOperation prop when symbols.IsBuiltinMember(prop.Property) && BuiltinNames.Variables.ContainsKey(prop.Property.Name):
                    facts.Accesses.Add(new(prop.Property.Name, AccessKind.Read, prop.Syntax.GetLocation()));
                    break;

                case IPropertyReferenceOperation prop when symbols.IsBuiltinMember(prop.Property):
                    facts.Errors.Add(new(Codes.ReservedName, $"'{prop.Property.Name}' is internal to the runtime and cannot be used.", prop.Syntax.GetLocation()));
                    break;

                case IInvocationOperation call when symbols.IsBuiltinMember(call.TargetMethod):
                    RecordBuiltinCall(call, symbols, facts);
                    break;

                case IInvocationOperation call when symbols.IsProgramMember(call.TargetMethod):
                    RecordProgramCall(call.TargetMethod.Name, call.Syntax.GetLocation(), symbols, facts);
                    break;

                case IMethodReferenceOperation mref when symbols.IsProgramMember(mref.Method):
                    RecordProgramCall(mref.Method.Name, mref.Syntax.GetLocation(), symbols, facts);
                    break;

                case IMethodReferenceOperation mref when symbols.IsBuiltinMember(mref.Method):
                    facts.Errors.Add(new(Codes.DisallowedConstruct,
                        $"Built-in '{mref.Method.Name}' cannot be used as a method group; call it directly.", mref.Syntax.GetLocation()));
                    break;
            }
        }
        return facts;
    }

    private static void RecordProgramCall(string name, Location location, ProgramSymbols symbols, BodyFacts facts)
    {
        if (symbols.Listeners.Contains(name)) facts.ListenerCalls.Add(new(name, location));
        else if (symbols.Helpers.Contains(name)) facts.HelperCalls.Add(new(name, location));
    }

    private static void RecordBuiltinCall(IInvocationOperation call, ProgramSymbols symbols, BodyFacts facts)
    {
        var name = call.TargetMethod.Name;
        var location = call.Syntax.GetLocation();
        if (BuiltinNames.EntityFunctions.Contains(name))
        {
            facts.Accesses.Add(new(BuiltinNames.Entities, AccessKind.Write, location));
        }
        else if (BuiltinNames.DrawingFunctions.Contains(name))
        {
            facts.DrawingCalls.Add(new(name, location));
        }
        else if (BuiltinNames.RandomFunctions.Contains(name))
        {
            var replacement = name == "RandomRange" ? "ChaosRange(min, max, keys...)" : "Chaos(keys...)";
            facts.Errors.Add(new(Codes.Randomness,
                $"'{name}' is not available: one shared random stream makes every edit shift every random value after it, so a replay with new code diverges where the edit never touched. " +
                $"Use {replacement}, a pure function of keys from the game's logic (loop indices, wave numbers, event fields, positions; never entity ids). The 'Use Chaos' quick fix proposes keys.",
                location));
        }
        else if (name == BuiltinNames.Previous)
        {
            var arg = call.Arguments.Length == 1 ? SkipConversions(call.Arguments[0].Value) : null;
            if (arg is IFieldReferenceOperation f && symbols.TryGetVariable(f.Field, out var variable))
            {
                facts.Accesses.Add(new(variable.Name, AccessKind.PreviousRead, location));
                if (variable.Kind is VariableKind.Component or VariableKind.Event)
                {
                    var use = ClassifyTableUse(call, variable.Kind == VariableKind.Event, NoLocals);
                    if (use.Error is not null)
                        facts.Errors.Add(new(Codes.ComponentAliasing, $"Previous({variable.Name}): {use.Error}", location));
                    else if (use.Kind != AccessKind.Read)
                        facts.Errors.Add(new(Codes.InvalidPrevious,
                            $"Previous({variable.Name}) is read-only; write to '{variable.Name}' itself instead.", location));
                }
            }
            else
            {
                facts.Errors.Add(new(Codes.InvalidPrevious,
                    "Previous(...) must be applied directly to a program variable, e.g. Previous(Score) or Previous(Position)[e].", location));
            }
        }
    }

    private static void RecordVariableUse(IFieldReferenceOperation field, VariableDecl variable, BodyFacts facts, IReadOnlySet<ILocalSymbol> privateSpawned)
    {
        var location = field.Syntax.GetLocation();
        if (variable.Kind is VariableKind.Component or VariableKind.Event)
        {
            var use = ClassifyTableUse(field, variable.Kind == VariableKind.Event, privateSpawned);
            if (use.Error is not null)
            {
                facts.Errors.Add(new(Codes.ComponentAliasing, $"'{variable.Name}': {use.Error}", location));
                return;
            }
            Add(facts, variable.Name, use.Kind, location, use.SpawnInit);
            return;
        }

        Add(facts, variable.Name, ClassifyValueUse(field), location);
    }

    private static void Add(BodyFacts facts, string variable, AccessKind kind, Location location, bool spawnInit = false)
    {
        if (kind == AccessKind.ReadWrite)
        {
            facts.Accesses.Add(new(variable, AccessKind.Read, location));
            facts.Accesses.Add(new(variable, AccessKind.Write, location));
        }
        else
        {
            facts.Accesses.Add(new(variable, kind, location, spawnInit));
        }
    }

    private static readonly IReadOnlySet<ILocalSymbol> NoLocals = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);

    private static bool IsPrivateSpawnedLocal(IOperation? index, IReadOnlySet<ILocalSymbol> privateSpawned) =>
        index is not null && SkipConversions(index) is ILocalReferenceOperation local && privateSpawned.Contains(local.Local);

    /// <summary>
    /// Locals declared as <c>var e = Spawn();</c> whose entity id never leaves the listener. A just-spawned
    /// entity is invisible to queries until next frame, so as long as nobody else can learn its id, writes to
    /// its components cannot be observed by any other listener this frame. The id stays private when every
    /// use of the local is a component index (<c>Position[e]</c>), <c>Has</c>/<c>TryGet</c>/<c>Remove</c>, or
    /// <c>Destroy(e)</c>. Anything else (emitting it, storing it, passing it to a helper, reassigning the
    /// local) lets the id escape.
    /// </summary>
    private static IReadOnlySet<ILocalSymbol> PrivateSpawnedLocals(IOperation root, ProgramSymbols symbols)
    {
        var candidates = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);
        foreach (var op in root.DescendantsAndSelf())
        {
            if (op is IVariableDeclaratorOperation { Initializer.Value: var value } declarator &&
                SkipConversions(value) is IInvocationOperation { Arguments.Length: 0 } call &&
                symbols.IsBuiltinMember(call.TargetMethod) && call.TargetMethod.Name == "Spawn")
            {
                candidates.Add(declarator.Symbol);
            }
        }
        if (candidates.Count == 0) return NoLocals;

        foreach (var op in root.DescendantsAndSelf())
            if (op is ILocalReferenceOperation reference && candidates.Contains(reference.Local) && !IsPrivateUse(reference, symbols))
                candidates.Remove(reference.Local);
        return candidates;
    }

    private static bool IsPrivateUse(ILocalReferenceOperation reference, ProgramSymbols symbols)
    {
        IOperation cur = reference;
        while (cur.Parent is IConversionOperation conv) cur = conv;
        if (cur.Parent is not IArgumentOperation argument) return false;
        return argument.Parent switch
        {
            IPropertyReferenceOperation { Property.IsIndexer: true } indexer => symbols.IsTable(indexer.Instance?.Type, out var isEvent) && !isEvent,
            IInvocationOperation call when symbols.IsBuiltinMember(call.TargetMethod) => call.TargetMethod.Name == "Destroy",
            IInvocationOperation call => symbols.IsTable(call.Instance?.Type, out var isEvent) && !isEvent &&
                                         call.TargetMethod.Name is "Has" or "TryGet" or "Remove",
            _ => false,
        };
    }

    private static bool IsPreviousArgument(IOperation op, ProgramSymbols symbols)
    {
        var cur = op;
        while (cur.Parent is IConversionOperation conv) cur = conv;
        return cur.Parent is IArgumentOperation { Parent: IInvocationOperation call } &&
               symbols.IsBuiltinMember(call.TargetMethod) && call.TargetMethod.Name == BuiltinNames.Previous;
    }

    private static IOperation SkipConversions(IOperation op)
    {
        while (op is IConversionOperation conv) op = conv.Operand;
        return op;
    }

    private readonly record struct TableUse(AccessKind Kind, string? Error = null, bool SpawnInit = false);

    /// <summary>How a component table or event channel expression is used.</summary>
    private static TableUse ClassifyTableUse(IOperation table, bool isEvent, IReadOnlySet<ILocalSymbol> privateSpawned)
    {
        var cur = table;
        while (cur.Parent is IConversionOperation conv) cur = conv;
        var what = isEvent ? "an event" : "a component table";
        var allowed = isEvent
            ? "use .Emit(...), .Count, or foreach"
            : "use [entity], .Has, .TryGet, .Remove, .Count, or foreach";

        switch (cur.Parent)
        {
            case IPropertyReferenceOperation prop when prop.Instance == cur:
                if (prop.Property.IsIndexer)
                {
                    var kind = ClassifyValueUse(prop);
                    return new(kind, SpawnInit: kind == AccessKind.Write && IsPrivateSpawnedLocal(prop.Arguments.FirstOrDefault()?.Value, privateSpawned));
                }
                if (prop.Property.Name == "Count") return new(AccessKind.Read);
                return new(AccessKind.Read, $"'.{prop.Property.Name}' is not available on {what}; {allowed}.");

            case IInvocationOperation call when call.Instance == cur:
                return call.TargetMethod.Name switch
                {
                    "Has" or "TryGet" or "GetEnumerator" => new(AccessKind.Read),
                    "Remove" when !isEvent => new(AccessKind.Write),
                    "Emit" when isEvent => new(AccessKind.Write),
                    _ => new(AccessKind.Read, $"'.{call.TargetMethod.Name}(...)' is not available on {what}; {allowed}."),
                };

            case IForEachLoopOperation loop when loop.Collection == cur:
                return new(AccessKind.Read);

            case IArgumentOperation { Parent: IInvocationOperation call }
                when call.TargetMethod.ContainingNamespace?.ToDisplayString() == "System.Linq":
                return new(AccessKind.Read);

            default:
                return new(AccessKind.Read,
                    $"{what} cannot be stored, passed around, or assigned; {allowed} directly so every read and write stays visible.");
        }
    }

    /// <summary>How a value (a global variable or a component indexer) is used: read, written, or both.</summary>
    private static AccessKind ClassifyValueUse(IOperation op)
    {
        var cur = op;

        // ShipPos.X = 3 writes ShipPos: climb through members of value types.
        while (true)
        {
            var parent = cur.Parent;
            if (cur.Type?.IsValueType == true &&
                ((parent is IFieldReferenceOperation pf && pf.Instance == cur) ||
                 (parent is IPropertyReferenceOperation pp && pp.Instance == cur)))
            {
                cur = parent;
                continue;
            }
            break;
        }

        switch (cur.Parent)
        {
            case ISimpleAssignmentOperation a when a.Target == cur:
                return AccessKind.Write;
            case ICompoundAssignmentOperation a when a.Target == cur:
                return AccessKind.ReadWrite;
            case ICoalesceAssignmentOperation a when a.Target == cur:
                return AccessKind.ReadWrite;
            case IIncrementOrDecrementOperation i when i.Target == cur:
                return AccessKind.ReadWrite;
            case IArgumentOperation arg:
                return arg.Parameter?.RefKind switch
                {
                    RefKind.Ref => AccessKind.ReadWrite,
                    RefKind.Out => AccessKind.Write,
                    _ => AccessKind.Read,
                };
            case ITupleOperation tuple:
                IOperation t = tuple;
                while (t.Parent is ITupleOperation outer) t = outer;
                return t.Parent is IDeconstructionAssignmentOperation d && d.Target == t ? AccessKind.Write : AccessKind.Read;
            case IInvocationOperation call when call.Instance == cur && cur.Type is INamedTypeSymbol { IsValueType: true, IsReadOnly: false }
                                                && !call.TargetMethod.IsReadOnly && !call.TargetMethod.IsStatic:
                return AccessKind.ReadWrite; // a mutating struct method
            case IVariableInitializerOperation { Parent: IVariableDeclaratorOperation decl } when decl.Symbol.RefKind == RefKind.Ref:
                return AccessKind.ReadWrite; // ref var x = ref Score;
            default:
                return AccessKind.Read;
        }
    }
}
