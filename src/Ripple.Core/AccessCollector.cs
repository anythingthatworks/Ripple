using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using Ripple.Builtins;

namespace Ripple.Core;

internal enum AccessKind { Read, Write }

/// <param name="Add">A write that adds (<c>+=</c>, <c>-=</c>, <c>++</c>, <c>--</c> on the variable itself); otherwise it sets.</param>
/// <param name="SpawnInit">A component write to an entity spawned in the same function (<c>var e = Spawn(); Position[e] = ...</c>).</param>
internal sealed record Access(string Variable, AccessKind Kind, Location Location, bool Add = false, bool SpawnInit = false);

internal sealed record NamedUse(string Name, Location Location);

internal sealed record UseError(string Code, string Message, Location Location, Severity Severity = Severity.Error);

/// <summary>Everything the analyzer needs to know about one method body or initializer.</summary>
internal sealed class BodyFacts
{
    public List<Access> Accesses { get; } = [];
    public List<NamedUse> HelperCalls { get; } = [];
    public List<NamedUse> ListenerCalls { get; } = [];

    /// <summary>Calls to Spawn and Destroy: they change which entities exist, so only functions may make them.</summary>
    public List<NamedUse> EntityCalls { get; } = [];
    public List<UseError> Errors { get; } = [];
}

/// <summary>Symbols of the program being analyzed, used to recognize variables and built-ins.</summary>
internal sealed class ProgramSymbols
{
    public required INamedTypeSymbol Program { get; init; }
    public required INamedTypeSymbol ProgramBase { get; init; }
    public required INamedTypeSymbol ComponentDefinition { get; init; }
    public required INamedTypeSymbol EntityType { get; init; }
    public required INamedTypeSymbol PreviousAttribute { get; init; }
    public required INamedTypeSymbol WrittenDefinition { get; init; }
    public required INamedTypeSymbol ChangedDefinition { get; init; }
    public required INamedTypeSymbol NextDefinition { get; init; }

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

    public bool IsComponent(ITypeSymbol? type) =>
        type is INamedTypeSymbol { IsGenericType: true } named && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, ComponentDefinition);

    /// <summary>The removed <c>Event&lt;T&gt;</c> (TRIGGERS_SPEC 3.4), recognized by name so the analyzer can explain.</summary>
    public static bool IsRemovedEvent(ITypeSymbol? type) =>
        type is INamedTypeSymbol { Name: "Event", IsGenericType: true, TypeArguments.Length: 1 };
}

/// <summary>
/// Walks a method body's <see cref="IOperation"/> tree and records every read and write of a program variable or a world
/// variable, including inside lambdas and local functions, and whether each write sets or adds (TRIGGERS_SPEC 6).
/// </summary>
internal static class AccessCollector
{
    /// <param name="function">The function whose body this is, so writes through its <c>ref</c> iteration parameters count as writes of the component.</param>
    public static BodyFacts Collect(IOperation root, ProgramSymbols symbols, ListenerDecl? function = null)
    {
        BodyFacts facts = new BodyFacts();
        IReadOnlySet<ILocalSymbol> privateSpawned = PrivateSpawnedLocals(root, symbols);
        foreach (IOperation op in root.DescendantsAndSelf())
        {
            switch (op)
            {
                case IFieldReferenceOperation field when symbols.TryGetVariable(field.Field, out VariableDecl? variable):
                    RecordVariableUse(field, variable, facts, privateSpawned);
                    break;

                case IFieldReferenceOperation field when SymbolEqualityComparer.Default.Equals(field.Field.ContainingType, symbols.Program)
                                                       && ProgramSymbols.IsRemovedEvent(field.Field.Type):
                    break; // reported where the event is declared

                case IPropertyReferenceOperation { Property.Name: "Keys" } prop when symbols.IsBuiltinMember(prop.Property):
                    facts.Errors.Add(new(Codes.KeysRemoved,
                        "'Keys' was removed: every key is a variable of its own. Read one (KeySpace, KeyLeft, …), or trigger on it with a parameter: 'void Fire(bool KeySpace)' runs when Space goes down or up.",
                        prop.Syntax.GetLocation()));
                    break;

                case IPropertyReferenceOperation prop when symbols.IsBuiltinMember(prop.Property) && BuiltinNames.Variables.ContainsKey(prop.Property.Name):
                    RecordBuiltinUse(prop, facts);
                    break;

                case IPropertyReferenceOperation prop when symbols.IsBuiltinMember(prop.Property):
                    facts.Errors.Add(new(Codes.ReservedName, $"'{prop.Property.Name}' is internal to the runtime and cannot be used.", prop.Syntax.GetLocation()));
                    break;

                case IParameterReferenceOperation parameter when function is not null && IsRefIteration(function, parameter.Parameter):
                    RecordIterationWrite(parameter, facts);
                    break;

                case IInvocationOperation call when symbols.IsBuiltinMember(call.TargetMethod):
                    RecordBuiltinCall(call, facts);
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

    private static bool IsRefIteration(ListenerDecl function, IParameterSymbol parameter) =>
        SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, function.Symbol) &&
        function.Params.Any(p => p.IsRef && p.Component == parameter.Name);

    private static void RecordProgramCall(string name, Location location, ProgramSymbols symbols, BodyFacts facts)
    {
        if (symbols.Listeners.Contains(name)) facts.ListenerCalls.Add(new(name, location));
        else if (symbols.Helpers.Contains(name)) facts.HelperCalls.Add(new(name, location));
    }

    private static void RecordBuiltinCall(IInvocationOperation call, BodyFacts facts)
    {
        string name = call.TargetMethod.Name;
        Location location = call.Syntax.GetLocation();
        if (BuiltinNames.EntityFunctions.Contains(name)) facts.EntityCalls.Add(new(name, location));
        if (BuiltinNames.RandomFunctions.Contains(name))
        {
            string replacement = name == "RandomRange" ? "ChaosRange(min, max, keys...)" : "Chaos(keys...)";
            facts.Errors.Add(new(Codes.Randomness,
                $"'{name}' is not available: one shared random stream makes every edit shift every random value after it, so a replay with new code diverges where the edit never touched. " +
                $"Use {replacement}, a pure function of keys from the game's logic (loop indices, wave numbers, event fields, positions; never entity ids). The 'Use Chaos' quick fix proposes keys.",
                location));
        }
        else if (name == BuiltinNames.Previous)
        {
            // Previous(X) is X now: reads see the start of the instant. The argument is recorded as an ordinary read.
            facts.Errors.Add(new(Codes.PreviousNotNeeded,
                "Previous(...) is no longer needed: every read already sees the value at the start of the instant. Remove it.",
                location, Severity.Warning));
        }
    }

    private static void RecordVariableUse(IFieldReferenceOperation field, VariableDecl variable, BodyFacts facts, IReadOnlySet<ILocalSymbol> privateSpawned)
    {
        Location location = field.Syntax.GetLocation();
        if (variable.Kind == VariableKind.Component)
        {
            TableUse use = ClassifyTableUse(field, privateSpawned);
            if (use.Error is not null)
            {
                facts.Errors.Add(new(use.ErrorCode ?? Codes.ComponentAliasing, $"'{variable.Name}': {use.Error}", location));
                return;
            }
            Add(facts, variable.Name, use.Use, location, use.SpawnInit);
            return;
        }

        ValueUse value = ClassifyValueUse(field);
        if (value.Error is not null) facts.Errors.Add(new(Codes.VariableByRef, $"'{variable.Name}': {value.Error}", location));
        Add(facts, variable.Name, value, location);
    }

    private static void RecordBuiltinUse(IPropertyReferenceOperation prop, BodyFacts facts)
    {
        string name = prop.Property.Name;
        Location location = prop.Syntax.GetLocation();
        ValueUse value = ClassifyValueUse(prop);
        if (value.Error is not null) facts.Errors.Add(new(Codes.VariableByRef, $"'{name}': {value.Error}", location));
        Add(facts, name, value, location);
    }

    /// <summary>A write through a per-entity function's <c>ref</c> parameter is a write of the component for that entity.</summary>
    private static void RecordIterationWrite(IParameterReferenceOperation parameter, BodyFacts facts)
    {
        ValueUse value = ClassifyValueUse(parameter);
        if (!value.Writes) return; // reading the parameter: the read is the parameter itself
        facts.Accesses.Add(new(parameter.Parameter.Name, AccessKind.Write, parameter.Syntax.GetLocation(), value.Add));
    }

    private static void Add(BodyFacts facts, string variable, ValueUse use, Location location, bool spawnInit = false)
    {
        if (use.Reads) facts.Accesses.Add(new(variable, AccessKind.Read, location));
        if (use.Writes) facts.Accesses.Add(new(variable, AccessKind.Write, location, use.Add, spawnInit));
    }

    private static readonly IReadOnlySet<ILocalSymbol> NoLocals = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);

    private static bool IsPrivateSpawnedLocal(IOperation? index, IReadOnlySet<ILocalSymbol> privateSpawned) =>
        index is not null && SkipConversions(index) is ILocalReferenceOperation local && privateSpawned.Contains(local.Local);

    /// <summary>
    /// Locals declared as <c>var e = Spawn();</c> whose entity id never leaves the function. A just-spawned entity does not
    /// exist until the next instant, so as long as nobody else can learn its id, writes to its components only initialize it.
    /// The id stays private when every use of the local is a component index (<c>Position[e]</c>),
    /// <c>Has</c>/<c>TryGet</c>/<c>Remove</c>, or <c>Destroy(e)</c>.
    /// </summary>
    private static IReadOnlySet<ILocalSymbol> PrivateSpawnedLocals(IOperation root, ProgramSymbols symbols)
    {
        HashSet<ILocalSymbol> candidates = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);
        foreach (IOperation op in root.DescendantsAndSelf())
        {
            if (op is IVariableDeclaratorOperation { Initializer.Value: var value } declarator &&
                SkipConversions(value) is IInvocationOperation { Arguments.Length: 0 } call &&
                symbols.IsBuiltinMember(call.TargetMethod) && call.TargetMethod.Name == "Spawn")
            {
                candidates.Add(declarator.Symbol);
            }
        }
        if (candidates.Count == 0) return NoLocals;

        foreach (IOperation op in root.DescendantsAndSelf())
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
            IPropertyReferenceOperation { Property.IsIndexer: true } indexer => symbols.IsComponent(indexer.Instance?.Type),
            IInvocationOperation call when symbols.IsBuiltinMember(call.TargetMethod) => call.TargetMethod.Name == "Destroy",
            IInvocationOperation call => symbols.IsComponent(call.Instance?.Type) && call.TargetMethod.Name is "Has" or "TryGet" or "Remove",
            _ => false,
        };
    }

    private static IOperation SkipConversions(IOperation op)
    {
        while (op is IConversionOperation conv) op = conv.Operand;
        return op;
    }

    /// <summary>How a value is used. <see cref="Add"/>: every write is an addition to the value itself.</summary>
    internal readonly record struct ValueUse(bool Reads, bool Writes, bool Add = false, string? Error = null)
    {
        public static readonly ValueUse Read = new(true, false);
    }

    private readonly record struct TableUse(ValueUse Use, string? Error = null, string? ErrorCode = null, bool SpawnInit = false);

    /// <summary>How a component table expression is used.</summary>
    private static TableUse ClassifyTableUse(IOperation table, IReadOnlySet<ILocalSymbol> privateSpawned)
    {
        IOperation cur = table;
        while (cur.Parent is IConversionOperation conv) cur = conv;
        const string allowed = "use [entity], .Has, .TryGet, .Remove, .Count, or foreach";

        switch (cur.Parent)
        {
            case IPropertyReferenceOperation prop when prop.Instance == cur:
                if (prop.Property.IsIndexer)
                {
                    ValueUse use = ClassifyValueUse(prop);
                    if (use.Error is not null) return new(use, use.Error, Codes.VariableByRef);
                    return new(use, SpawnInit: use.Writes && IsPrivateSpawnedLocal(prop.Arguments.FirstOrDefault()?.Value, privateSpawned));
                }
                if (prop.Property.Name == "Count") return new(ValueUse.Read);
                return new(ValueUse.Read, $"'.{prop.Property.Name}' is not available on a component table; {allowed}.");

            case IInvocationOperation call when call.Instance == cur:
                return call.TargetMethod.Name switch
                {
                    "Has" or "TryGet" or "GetEnumerator" => new(ValueUse.Read),
                    "Remove" => new(new ValueUse(false, true), SpawnInit: IsPrivateSpawnedLocal(call.Arguments.FirstOrDefault()?.Value, privateSpawned)),
                    _ => new(ValueUse.Read, $"'.{call.TargetMethod.Name}(...)' is not available on a component table; {allowed}."),
                };

            case IForEachLoopOperation loop when loop.Collection == cur:
                return new(ValueUse.Read);

            case IArgumentOperation { Parent: IInvocationOperation call }
                when call.TargetMethod.ContainingNamespace?.ToDisplayString() == "System.Linq":
                return new(ValueUse.Read);

            default:
                return new(ValueUse.Read,
                    $"a component table cannot be stored, passed around, or assigned; {allowed} directly so every read and write stays visible.");
        }
    }

    /// <summary>
    /// How a value (a global, a built-in variable, a component entry or a <c>ref</c> parameter) is used. A write is an
    /// addition when the variable itself is the target of <c>+=</c> or <c>-=</c> (with an addition or subtraction operator)
    /// or of <c>++</c>/<c>--</c>; assigning a member (<c>Pos.X = 1</c>) sets the whole value.
    /// </summary>
    internal static ValueUse ClassifyValueUse(IOperation op)
    {
        IOperation cur = op;
        bool member = false;

        // ShipPos.X = 3 writes ShipPos: climb through members of value types.
        while (true)
        {
            IOperation? parent = cur.Parent;
            if (cur.Type?.IsValueType == true &&
                ((parent is IFieldReferenceOperation pf && pf.Instance == cur) ||
                 (parent is IPropertyReferenceOperation pp && pp.Instance == cur)))
            {
                cur = parent;
                member = true;
                continue;
            }
            break;
        }

        switch (cur.Parent)
        {
            case ISimpleAssignmentOperation a when a.Target == cur:
                return new(member, true);
            case ICompoundAssignmentOperation a when a.Target == cur:
                // An add does not read: its effect is the amount (TRIGGERS_SPEC 6). A function that also sets the variable reads it
                // after all (see the analyzer's ValidateFunction).
                return a.OperatorKind is BinaryOperatorKind.Add or BinaryOperatorKind.Subtract && !member ? new(false, true, true) : new(true, true);
            case ICoalesceAssignmentOperation a when a.Target == cur:
                return new(true, true);
            case IIncrementOrDecrementOperation i when i.Target == cur:
                return member ? new(true, true) : new(false, true, true);
            case IArgumentOperation arg when arg.Parameter?.RefKind is RefKind.Ref or RefKind.Out:
                return new(true, true, false,
                    op is IParameterReferenceOperation ? null : "a variable cannot be passed by ref or out: every write must be an assignment the runtime sees. Assign the method's result instead.");
            case ITupleOperation tuple:
                IOperation t = tuple;
                while (t.Parent is ITupleOperation outer) t = outer;
                return t.Parent is IDeconstructionAssignmentOperation d && d.Target == t ? new(false, true) : ValueUse.Read;
            case IInvocationOperation call when call.Instance == cur && cur.Type is INamedTypeSymbol { IsValueType: true, IsReadOnly: false }
                                                && !call.TargetMethod.IsReadOnly && !call.TargetMethod.IsStatic:
                return op is IParameterReferenceOperation
                    ? new(true, true)
                    : new(true, true, false, $"'{call.TargetMethod.Name}' changes the value in place, which the runtime cannot see; assign a new value instead.");
            case IVariableInitializerOperation { Parent: IVariableDeclaratorOperation decl } when decl.Symbol.RefKind == RefKind.Ref:
                return op is IParameterReferenceOperation
                    ? new(true, true)
                    : new(true, true, false, "a 'ref' local to a variable is not allowed: every write must be an assignment the runtime sees.");
            default:
                return ValueUse.Read;
        }
    }
}
