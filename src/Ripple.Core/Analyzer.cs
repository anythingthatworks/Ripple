using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Ripple.Builtins;

namespace Ripple.Core;

/// <summary>The result of analyzing a program: declarations, the graph of variables and functions, and diagnostics.</summary>
public sealed class ProgramAnalysis
{
    public required ProgramSource Source { get; init; }
    public required CSharpCompilation Compilation { get; init; }
    public required SyntaxTree PreludeTree { get; init; }

    /// <summary>Fragment name → parsed tree (the fragment wrapped in <c>partial class RippleProgram</c>).</summary>
    public required IReadOnlyDictionary<string, SyntaxTree> Trees { get; init; }

    public required IReadOnlyDictionary<string, VariableDecl> Variables { get; init; }

    /// <summary>The functions (TRIGGERS_SPEC 1), by name.</summary>
    public required IReadOnlyDictionary<string, ListenerDecl> Listeners { get; init; }
    public required IReadOnlyDictionary<string, HelperDecl> Helpers { get; init; }
    public required IReadOnlyList<DataTypeDecl> DataTypes { get; init; }
    public required ProgramGraph Graph { get; init; }
    public required IReadOnlyList<RippleDiagnostic> Diagnostics { get; init; }

    public bool HasErrors => Diagnostics.Any(d => d.IsError);

    public IEnumerable<ListenerDecl> OrderedListeners => Graph.Order.Select(n => Listeners[n]);

    /// <summary>Whether anything cares about a variable's settled value: an on-change trigger or a read (TRIGGERS_SPEC 6).</summary>
    public bool IsSettledValueUsed(string variable) =>
        Listeners.Values.Any(l => l.Reads.Contains(variable) || l.Triggers.Any(t => t.Variable == variable && t.Mode == TriggerMode.OnChange));
}

/// <summary>Analyzes a Ripple program against the language rules and builds its graph (TRIGGERS_SPEC).</summary>
public static class Analyzer
{
    public const string WrapperPrefix = "partial class RippleProgram\n{\n#line 1\n";
    public const string WrapperSuffix = "\n#line default\n}\n";

    // Roslyn errors that the Ripple model makes irrelevant: helpers are instance methods in the
    // analysis compilation, so calling them from a field initializer would otherwise be rejected.
    private static readonly HashSet<string> SuppressedRoslynErrors = ["CS0236"];

    private static readonly Regex UsingOrNamespace = new(@"^\s*(using\s+[\w.]+\s*;|using\s+static\s|namespace\s)", RegexOptions.Multiline);

    public static ProgramAnalysis Analyze(ProgramSource source) => new Run(source).Execute();

    private sealed class Run(ProgramSource source)
    {
        private readonly List<RippleDiagnostic> _diags = new(source.Diagnostics);
        private readonly Dictionary<string, SyntaxTree> _trees = new(StringComparer.Ordinal);
        private readonly Dictionary<SyntaxTree, string> _fragmentOfTree = new();
        private readonly Dictionary<string, MemberDeclarationSyntax> _members = new(StringComparer.Ordinal);
        private readonly HashSet<string> _broken = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _fragmentKinds = new(StringComparer.Ordinal);

        private readonly Dictionary<string, ListenerDecl> _listeners = new(StringComparer.Ordinal);
        private readonly Dictionary<string, HelperDecl> _helpers = new(StringComparer.Ordinal);
        private readonly List<DataTypeDecl> _dataTypes = [];
        private readonly HashSet<string> _conflicts = new(StringComparer.Ordinal);

        private ProgramSymbols _symbols = null!;
        private CSharpCompilation _compilation = null!;

        public ProgramAnalysis Execute()
        {
            foreach (var fragment in source.Fragments) Parse(fragment);
            CheckDuplicateNames();

            var prelude = CSharpSyntaxTree.ParseText(RoslynSetup.Prelude, RoslynSetup.ParseOptions, path: "<prelude>", encoding: Encoding.UTF8);
            _compilation = CSharpCompilation.Create("RippleAnalysis", [prelude, .. _trees.Values], RoslynSetup.References, RoslynSetup.CompilationOptions);
            _symbols = new ProgramSymbols
            {
                Program = _compilation.GetTypeByMetadataName("RippleProgram")!,
                ProgramBase = _compilation.GetTypeByMetadataName(typeof(ProgramBase).FullName!)!,
                ComponentDefinition = _compilation.GetTypeByMetadataName("Ripple.Builtins.Component`1")!,
                EntityType = _compilation.GetTypeByMetadataName(typeof(Entity).FullName!)!,
                PreviousAttribute = _compilation.GetTypeByMetadataName(typeof(PreviousAttribute).FullName!)!,
                WrittenDefinition = _compilation.GetTypeByMetadataName("Ripple.Builtins.Written`1")!,
                ChangedDefinition = _compilation.GetTypeByMetadataName("Ripple.Builtins.Changed`1")!,
            };

            ReportCompileErrors();
            // Variables first, so functions can recognize trigger and iteration parameters by name.
            foreach (var (name, member) in _members.Where(m => m.Value is not MethodDeclarationSyntax)) Declare(name, member);
            foreach (var (name, member) in _members.Where(m => m.Value is MethodDeclarationSyntax)) Declare(name, member);
            foreach (var (name, member) in _members) Validate(name, member);
            foreach (var (name, member) in _members) ScanApis(name, member);
            foreach (var (name, member) in _members) ScanIterationOrder(name, member);
            CheckSetConflicts();

            var graph = BuildGraph();
            var diagnostics = _diags
                .Distinct()
                .OrderBy(d => d.Fragment ?? "", StringComparer.Ordinal)
                .ThenBy(d => d.Line).ThenBy(d => d.Column).ThenBy(d => d.Code, StringComparer.Ordinal)
                .ToList();
            graph = new ProgramGraph
            {
                Nodes = graph.Nodes, Edges = graph.Edges, Order = graph.Order, Fragments = graph.Fragments,
                Diagnostics = diagnostics, Cycles = graph.Cycles,
            };

            return new ProgramAnalysis
            {
                Source = source,
                Compilation = _compilation,
                PreludeTree = prelude,
                Trees = _trees,
                Variables = _symbols.Variables,
                Listeners = _listeners,
                Helpers = _helpers,
                DataTypes = _dataTypes,
                Graph = graph,
                Diagnostics = diagnostics,
            };
        }

        // ------------------------------------------------------------------ parsing

        private void Parse(Fragment fragment)
        {
            var tree = CSharpSyntaxTree.ParseText(WrapperPrefix + fragment.Text + WrapperSuffix, RoslynSetup.ParseOptions, path: fragment.Path, encoding: Encoding.UTF8);
            _trees[fragment.Name] = tree;
            _fragmentOfTree[tree] = fragment.Name;
            _fragmentKinds[fragment.Name] = "invalid";

            if (UsingOrNamespace.Match(fragment.Text) is { Success: true } m)
            {
                var line = fragment.Text[..m.Index].Count(c => c == '\n') + 1;
                Error(Codes.DisallowedConstruct, $"'{m.Value.Trim()}' is not allowed in a fragment. Fragments contain only a declaration; the compiler provides the usings System, System.Numerics, System.Linq, System.Collections.Immutable and Ripple.Builtins.", fragment.Name, line, 1);
                _broken.Add(fragment.Name);
                return;
            }

            var syntaxErrors = tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
            foreach (var d in syntaxErrors)
                Error(Codes.SyntaxError, $"{d.Id}: {d.GetMessage()}", d.Location);
            if (syntaxErrors.Count > 0) _broken.Add(fragment.Name);

            var root = (CompilationUnitSyntax)tree.GetRoot();
            if (root.Members.Count != 1 || root.Members[0] is not ClassDeclarationSyntax wrapper)
            {
                Error(Codes.OneDeclarationPerFile, "A fragment must contain exactly one declaration, with no namespace or class around it.", fragment.Name);
                _broken.Add(fragment.Name);
                return;
            }

            if (wrapper.Members.Count == 0)
            {
                if (syntaxErrors.Count == 0)
                    Error(Codes.OneDeclarationPerFile, "The fragment is empty; it must contain exactly one declaration.", fragment.Name);
                _broken.Add(fragment.Name);
                return;
            }

            if (wrapper.Members.Count > 1)
            {
                var names = string.Join(", ", wrapper.Members.Select(DeclaredName));
                Error(Codes.OneDeclarationPerFile, $"The fragment contains {wrapper.Members.Count} declarations ({names}); move each into its own file named after it.", fragment.Name);
                _broken.Add(fragment.Name);
                return;
            }

            var member = wrapper.Members[0];
            if (member is FieldDeclarationSyntax { Declaration.Variables.Count: > 1 } multi)
            {
                Error(Codes.OneDeclarationPerFile, $"Declare one variable per fragment ({string.Join(", ", multi.Declaration.Variables.Select(v => v.Identifier.Text))}); split them into separate files.", multi.GetLocation());
                _broken.Add(fragment.Name);
                return;
            }

            var declared = DeclaredName(member);
            if (declared != fragment.Name)
                Error(Codes.FileNameMismatch, $"The fragment declares '{declared}' but the file is named '{fragment.Name}.cs'. Rename the file to '{declared}.cs' or the declaration to '{fragment.Name}'.", fragment.Name);
            if (BuiltinNames.IsReserved(declared))
                Error(Codes.ReservedName, $"'{declared}' is reserved by Ripple (a built-in or internal name); choose another name.", fragment.Name);

            CheckSyntaxRules(fragment.Name, member);
            _members[fragment.Name] = member;
        }

        private static string DeclaredName(MemberDeclarationSyntax member) => member switch
        {
            FieldDeclarationSyntax f => f.Declaration.Variables.FirstOrDefault()?.Identifier.Text ?? "?",
            MethodDeclarationSyntax m => m.Identifier.Text,
            BaseTypeDeclarationSyntax t => t.Identifier.Text,
            DelegateDeclarationSyntax d => d.Identifier.Text,
            PropertyDeclarationSyntax p => p.Identifier.Text,
            EventFieldDeclarationSyntax e => e.Declaration.Variables.FirstOrDefault()?.Identifier.Text ?? "?",
            _ => member.Kind().ToString(),
        };

        private void CheckDuplicateNames()
        {
            foreach (var group in _members.GroupBy(m => DeclaredName(m.Value)).Where(g => g.Count() > 1))
            {
                var files = string.Join(", ", group.Select(g => g.Key + ".cs"));
                foreach (var (fragment, _) in group)
                    Error(Codes.DuplicateName, $"'{group.Key}' is declared in more than one fragment ({files}); names must be unique.", fragment);
            }
        }

        private void CheckSyntaxRules(string fragment, MemberDeclarationSyntax member)
        {
            switch (member)
            {
                case FieldDeclarationSyntax field:
                    if (field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword))
                        Error(Codes.DisallowedConstruct, "Variables change by assignment, so 'readonly' is not allowed. Use 'const' for a named constant.", field.GetLocation());
                    if (field.Declaration.Type is GenericNameSyntax { Identifier.Text: "Event", TypeArgumentList.Arguments.Count: 1 } evt)
                    {
                        Error(Codes.EventRemoved, $"Event<T> was removed: an event is an ordinary variable that functions trigger on for every write. Declare '{evt.TypeArgumentList.Arguments[0]} {field.Declaration.Variables[0].Identifier.Text} = default;' (or a component, for one per entity) and listen with a 'Written<{evt.TypeArgumentList.Arguments[0]}> {field.Declaration.Variables[0].Identifier.Text}' parameter.", field.Declaration.Type.GetLocation());
                        _broken.Add(fragment);
                    }
                    break;
                case MethodDeclarationSyntax method:
                    if (method.Body is null && method.ExpressionBody is null)
                        Error(Codes.DisallowedConstruct, $"Method '{method.Identifier.Text}' needs a body.", method.GetLocation());
                    break;
                case RecordDeclarationSyntax record:
                    foreach (var m in record.Members.Where(m => m is not (PropertyDeclarationSyntax or ConstructorDeclarationSyntax)))
                        Error(Codes.RecordMember, $"Record '{record.Identifier.Text}' may only contain properties and constructors; '{DeclaredName(m)}' is not allowed. Move behavior into a helper, e.g. 'float Area(Shape s) => ...'.", m.GetLocation());
                    break;
                case StructDeclarationSyntax @struct:
                    foreach (var m in @struct.Members.Where(m => m is not (PropertyDeclarationSyntax or ConstructorDeclarationSyntax or FieldDeclarationSyntax)))
                        Error(Codes.RecordMember, $"Struct '{@struct.Identifier.Text}' may only contain fields, properties and constructors; '{DeclaredName(m)}' is not allowed. Move behavior into a helper.", m.GetLocation());
                    break;
                case EnumDeclarationSyntax:
                    break;
                case ClassDeclarationSyntax c:
                    Error(Codes.DisallowedConstruct, $"Classes are not allowed ('{c.Identifier.Text}'). Declare data as a record, e.g. 'record {c.Identifier.Text}(int X);', and behavior as functions or helpers.", c.Identifier.GetLocation());
                    break;
                case InterfaceDeclarationSyntax i:
                    Error(Codes.DisallowedConstruct, $"Interfaces are not allowed ('{i.Identifier.Text}').", i.Identifier.GetLocation());
                    break;
                case PropertyDeclarationSyntax p:
                    Error(Codes.DisallowedConstruct, $"Properties are not allowed at top level ('{p.Identifier.Text}'). Declare a variable instead, e.g. '{p.Type} {p.Identifier.Text} = default;'.", p.Identifier.GetLocation());
                    break;
                case EventFieldDeclarationSyntax e:
                    Error(Codes.DisallowedConstruct, "C# events are not allowed; declare a variable and trigger on it, e.g. 'ShipHit LastShipHit = default;' and 'void Shake(Written<ShipHit> LastShipHit)'.", e.GetLocation());
                    break;
                default:
                    Error(Codes.DisallowedConstruct, $"A {member.Kind()} is not allowed in a Ripple program.", member.GetLocation());
                    break;
            }

            foreach (var token in member.DescendantTokens())
            {
                if (token.IsKind(SyntaxKind.AsyncKeyword) && token.Parent is IdentifierNameSyntax) continue; // 'async' used as a name
                if (ConstructRules.DisallowedModifiers.TryGetValue(token.Kind(), out var what))
                    Error(Codes.DisallowedConstruct, what + ".", token.GetLocation());
            }

            foreach (var node in member.DescendantNodes())
            {
                var what = node switch
                {
                    AwaitExpressionSyntax => "'await' is not allowed: functions run synchronously within an instant.",
                    LockStatementSyntax => "'lock' is not allowed: Ripple programs are single-threaded.",
                    FixedStatementSyntax or PointerTypeSyntax or FunctionPointerTypeSyntax => "Pointers and 'fixed' are not allowed.",
                    ClassDeclarationSyntax c when c != member => $"Nested class '{c.Identifier.Text}' is not allowed; declare records in their own fragment.",
                    InterfaceDeclarationSyntax => "Interfaces are not allowed.",
                    _ => null,
                };
                if (what is not null) Error(Codes.DisallowedConstruct, what, node.GetLocation());
            }
        }

        private void ReportCompileErrors()
        {
            foreach (var d in _compilation.GetDiagnostics())
            {
                if (d.Severity != DiagnosticSeverity.Error || SuppressedRoslynErrors.Contains(d.Id)) continue;
                var tree = d.Location.SourceTree;
                if (tree is null || !_fragmentOfTree.TryGetValue(tree, out var fragment))
                {
                    Error(Codes.CompileError, $"{d.Id}: {d.GetMessage()}", (string?)null);
                    continue;
                }
                if (_broken.Contains(fragment)) continue; // syntax errors already reported
                Error(Codes.CompileError, $"{d.Id}: {d.GetMessage()}", d.Location);
            }
        }


        // ------------------------------------------------------------------ declarations

        private SemanticModel Model(string fragment) => _compilation.GetSemanticModel(_trees[fragment]);

        /// <summary>First pass: classify every declaration so later passes can recognize names.</summary>
        private void Declare(string fragment, MemberDeclarationSyntax member)
        {
            var model = Model(fragment);
            switch (member)
            {
                case FieldDeclarationSyntax field:
                {
                    var declarator = field.Declaration.Variables[0];
                    if (model.GetDeclaredSymbol(declarator) is not IFieldSymbol symbol) return;
                    var name = symbol.Name;
                    if (field.Modifiers.Any(SyntaxKind.ConstKeyword))
                    {
                        _dataTypes.Add(new(name, DataTypeKind.Constant, fragment));
                        _fragmentKinds[fragment] = "constant";
                        return;
                    }
                    if (_broken.Contains(fragment)) return; // e.g. a removed Event<T>

                    if (_symbols.IsComponent(symbol.Type))
                    {
                        var element = ((INamedTypeSymbol)symbol.Type).TypeArguments[0];
                        if (declarator.Initializer is not null)
                            Error(Codes.InvalidVariable, $"Component '{name}' is created by the runtime; remove its initializer.", declarator.Initializer.GetLocation());
                        if (TypeRules.WhyMutable(element) is { } reason)
                            Error(Codes.MutableType, $"Component '{name}' has a mutable value type: {reason}. State must be immutable so every change is an assignment.", field.Declaration.Type.GetLocation());
                        _symbols.Variables[name] = new VariableDecl
                        {
                            Name = name, Kind = VariableKind.Component, Fragment = fragment, ValueType = element,
                            TypeName = element.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                            FullTypeName = element.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                        };
                        _fragmentKinds[fragment] = "component";
                    }
                    else
                    {
                        if (declarator.Initializer is null)
                            Error(Codes.InvalidVariable, $"Global variable '{name}' needs an initial value, e.g. '{field.Declaration.Type} {name} = default;'.", declarator.GetLocation());
                        if (TypeRules.WhyMutable(symbol.Type) is { } reason)
                            Error(Codes.MutableType, $"Global '{name}' has a mutable type: {reason}. State must be immutable so every change is an assignment.", field.Declaration.Type.GetLocation());
                        _symbols.Variables[name] = new VariableDecl
                        {
                            Name = name, Kind = VariableKind.Global, Fragment = fragment, ValueType = symbol.Type,
                            TypeName = symbol.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                            FullTypeName = symbol.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                            Initializer = declarator.Initializer?.Value,
                        };
                        _fragmentKinds[fragment] = "global";
                    }
                    return;
                }

                case MethodDeclarationSyntax method:
                {
                    if (model.GetDeclaredSymbol(method) is not { } symbol) return;
                    DeclareMethod(fragment, method, symbol);
                    return;
                }

                case RecordDeclarationSyntax r:
                    _dataTypes.Add(new(r.Identifier.Text, DataTypeKind.Record, fragment));
                    _fragmentKinds[fragment] = "record";
                    return;
                case StructDeclarationSyntax s:
                    _dataTypes.Add(new(s.Identifier.Text, DataTypeKind.Struct, fragment));
                    _fragmentKinds[fragment] = "struct";
                    return;
                case EnumDeclarationSyntax e:
                    _dataTypes.Add(new(e.Identifier.Text, DataTypeKind.Enum, fragment));
                    _fragmentKinds[fragment] = "enum";
                    return;
            }
        }

        /// <summary>The value type of a variable a parameter can name: a global's type, a component's element type, a built-in's type.</summary>
        private ITypeSymbol? VariableType(string name, out bool isComponent, out bool exists)
        {
            isComponent = false;
            exists = true;
            if (_symbols.Variables.TryGetValue(name, out var v) && v.Kind != VariableKind.Builtin)
            {
                isComponent = v.Kind == VariableKind.Component;
                return v.ValueType;
            }
            if (BuiltinNames.Variables.ContainsKey(name))
                return _symbols.ProgramBase.GetMembers(name).OfType<IPropertySymbol>().FirstOrDefault()?.Type;
            exists = false;
            return null;
        }

        /// <summary>
        /// A void method whose parameters are all triggers, an entity, or per-entity components is a function (TRIGGERS_SPEC 3.3).
        /// Anything else is a pure helper.
        /// </summary>
        private void DeclareMethod(string fragment, MethodDeclarationSyntax method, IMethodSymbol symbol)
        {
            var name = symbol.Name;
            if (!symbol.ReturnsVoid || symbol.IsGenericMethod)
            {
                DeclareHelper(fragment, name, symbol);
                return;
            }

            var triggers = new List<TriggerDecl>();
            var iteration = new List<ListenerParam>();
            var slots = new List<ParameterSlot>();
            var hasEntity = false;
            var problems = new List<(string Code, string Message, Location? Location)>();
            foreach (var p in symbol.Parameters)
            {
                var location = p.Locations.FirstOrDefault();
                if (p.RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(p.Type, _symbols.EntityType))
                {
                    if (hasEntity) problems.Add((Codes.InvalidFunction, $"Function '{name}' has more than one Entity parameter.", location));
                    hasEntity = true;
                    slots.Add(new ParameterSlot(ParameterRole.Entity, 0));
                    continue;
                }

                var type = VariableType(p.Name, out var isComponent, out var exists);
                if (p.RefKind is RefKind.Ref or RefKind.In or RefKind.RefReadOnlyParameter)
                {
                    // Per-entity iteration: ref/in parameters named after components.
                    if (!exists || !isComponent)
                    {
                        problems.Add((Codes.InvalidPerEntityListener, exists
                            ? $"Function '{name}': '{p.Name}' is not a component table, so it cannot be a ref/in parameter."
                            : $"Function '{name}': parameter '{p.Name}' does not name a component. Every ref/in parameter must be named after a component table, e.g. 'ref Vector2 Position'.", location));
                        continue;
                    }
                    if (!SymbolEqualityComparer.Default.Equals(type, p.Type))
                    {
                        problems.Add((Codes.InvalidPerEntityListener, $"Function '{name}': parameter '{p.Name}' has type '{p.Type.ToDisplayString()}' but component '{p.Name}' holds '{type!.ToDisplayString()}'.", location));
                        continue;
                    }
                    if (p.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, _symbols.PreviousAttribute)))
                        Warning(Codes.PreviousNotNeeded, $"[Previous] is no longer needed: '{p.Name}' already holds the value at the start of the instant. Remove it.", location);
                    var refKind = p.RefKind == RefKind.RefReadOnlyParameter ? RefKind.In : p.RefKind;
                    slots.Add(new ParameterSlot(ParameterRole.Iteration, iteration.Count));
                    iteration.Add(new ListenerParam(p.Name, refKind, p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));
                    continue;
                }

                if (p.RefKind != RefKind.None || !exists)
                {
                    // A parameter that is not a trigger, an entity or a component: the method is a helper.
                    DeclareHelper(fragment, name, symbol);
                    return;
                }

                // A trigger: T Name (on change), Changed<T> Name (on change), Written<T> Name (on set).
                var (mode, form, carried) = p.Type is INamedTypeSymbol { IsGenericType: true } wrapper && wrapper.TypeArguments.Length == 1
                    ? SymbolEqualityComparer.Default.Equals(wrapper.OriginalDefinition, _symbols.WrittenDefinition)
                        ? (TriggerMode.OnSet, TriggerForm.Written, wrapper.TypeArguments[0])
                        : SymbolEqualityComparer.Default.Equals(wrapper.OriginalDefinition, _symbols.ChangedDefinition)
                            ? (TriggerMode.OnChange, TriggerForm.Changed, wrapper.TypeArguments[0])
                            : (TriggerMode.OnChange, TriggerForm.Value, p.Type)
                    : (TriggerMode.OnChange, TriggerForm.Value, p.Type);
                if (type is null || !SymbolEqualityComparer.Default.Equals(carried, type))
                {
                    var want = type?.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) ?? "?";
                    problems.Add((Codes.InvalidTrigger,
                        $"Function '{name}': parameter '{p.Name}' names the variable {p.Name} ({want}) but has type '{p.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}'. A trigger parameter is '{want} {p.Name}' or 'Changed<{want}> {p.Name}' (runs when it changes) or 'Written<{want}> {p.Name}' (runs on every write).",
                        location));
                    continue;
                }
                slots.Add(new ParameterSlot(ParameterRole.Trigger, triggers.Count));
                triggers.Add(new TriggerDecl
                {
                    Variable = p.Name, Mode = mode, Form = form, IsComponent = isComponent,
                    FullTypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                });
            }

            foreach (var (code, message, location) in problems) Error(code, message, location);

            var where = method.Identifier.GetLocation();
            if (triggers.Count == 0 && problems.All(p => p.Code != Codes.InvalidTrigger))
                Error(Codes.NoTrigger,
                    $"Function '{name}' has no trigger, so it could never run. Add a parameter named after the variable it should run on, e.g. 'Written<float> DeltaTime' to run every frame, or 'int Score' to run when Score changes.",
                    where);
            var onSet = triggers.Count(t => t.Mode == TriggerMode.OnSet);
            if (onSet > 1)
                Error(Codes.MixedTriggers, $"Function '{name}' has {onSet} on-set triggers ({string.Join(", ", triggers.Where(t => t.Mode == TriggerMode.OnSet).Select(t => t.Variable))}); a function runs once per write of exactly one variable. Split it into one function per variable.", where);
            else if (onSet == 1 && triggers.Count > 1)
                Error(Codes.MixedTriggers, $"Function '{name}' mixes an on-set trigger (Written<…>) with on-change triggers; a function has either exactly one on-set trigger or one or more on-change triggers.", where);
            var componentTriggers = triggers.Count(t => t.IsComponent);
            if (componentTriggers > 0 && componentTriggers < triggers.Count)
                Error(Codes.InvalidFunction, $"Function '{name}' triggers on both components and globals; per-entity and global triggers cannot be combined.", where);
            if (componentTriggers > 0 && !hasEntity)
                Error(Codes.InvalidFunction, $"Function '{name}' triggers on a component, so it runs once per entity: add an 'Entity e' parameter to know which one.", where);
            if (hasEntity && componentTriggers == 0 && iteration.Count == 0)
                Error(Codes.InvalidFunction, $"Function '{name}' has an Entity parameter but no component to run per entity for: trigger on a component, or add ref/in component parameters.", where);

            _listeners[name] = new ListenerDecl
            {
                Name = name,
                Kind = iteration.Count > 0 || componentTriggers > 0 ? ListenerKind.PerEntity : ListenerKind.Global,
                Fragment = fragment, Symbol = symbol, Syntax = method,
                Triggers = triggers, Params = iteration, Slots = slots, HasEntityParam = hasEntity,
            };
            _symbols.Listeners.Add(name);
            _fragmentKinds[fragment] = NodeKinds.Function;
        }

        private void DeclareHelper(string fragment, string name, IMethodSymbol symbol)
        {
            _helpers[name] = new HelperDecl { Name = name, Fragment = fragment, Symbol = symbol };
            _symbols.Helpers.Add(name);
            _fragmentKinds[fragment] = "helper";
        }

        // ------------------------------------------------------------------ validation

        /// <summary>Second pass: extract reads, writes (set or add) and triggers, and enforce purity and initializer rules.</summary>
        private void Validate(string fragment, MemberDeclarationSyntax member)
        {
            var model = Model(fragment);
            switch (member)
            {
                case FieldDeclarationSyntax field when field.Declaration.Variables[0].Initializer is { } init
                                                       && _symbols.Variables.ContainsKey(field.Declaration.Variables[0].Identifier.Text):
                {
                    var name = field.Declaration.Variables[0].Identifier.Text;
                    if (model.GetOperation(init) is not { } op) return;
                    var facts = AccessCollector.Collect(op, _symbols);
                    ReportUseErrors(facts);
                    foreach (var a in facts.Accesses.DistinctBy(a => a.Variable))
                        Error(Codes.InvalidInitializer, $"The initializer of '{name}' reads '{a.Variable}'. Initial values must not depend on other variables; compute it in a function instead.", a.Location);
                    foreach (var l in facts.ListenerCalls)
                        Error(Codes.ListenerCalled, $"The initializer of '{name}' calls function '{l.Name}'. Functions run when their triggers fire and cannot be called directly.", l.Location);
                    return;
                }

                case MethodDeclarationSyntax method:
                {
                    var name = method.Identifier.Text;
                    if (model.GetOperation(method) is not { } op) return;
                    _listeners.TryGetValue(name, out var function);
                    var facts = AccessCollector.Collect(op, _symbols, function);
                    ReportUseErrors(facts);
                    foreach (var l in facts.ListenerCalls)
                        Error(Codes.ListenerCalled, $"'{name}' calls function '{l.Name}'. Functions run when their triggers fire and cannot be called directly; move shared logic into a helper.", l.Location);

                    if (function is not null) ValidateFunction(function, facts);
                    else if (_helpers.TryGetValue(name, out var helper))
                    {
                        foreach (var a in facts.Accesses.DistinctBy(a => a.Variable))
                        {
                            Error(Codes.ImpureHelper,
                                $"Helper '{name}' {(a.Kind == AccessKind.Write ? "writes" : "reads")} '{a.Variable}'. Helpers must be pure so every read and write is visible on a function; pass the value in as a parameter{(a.Kind == AccessKind.Write ? " and return the result" : "")} instead.",
                                a.Location);
                        }
                        foreach (var call in facts.EntityCalls)
                            Error(Codes.ImpureHelper, $"Helper '{name}' calls {call.Name}. Helpers must be pure; spawn and destroy entities in a function.", call.Location);
                        foreach (var h in facts.HelperCalls)
                        {
                            helper.Calls.Add(h.Name);
                            if (Site(h.Location, false) is { } site) helper.Sites.Add(new(h.Name, EdgeKinds.Call, site));
                        }
                    }
                    return;
                }
            }
        }

        private void ValidateFunction(ListenerDecl function, BodyFacts facts)
        {
            var adds = new Dictionary<string, bool>(StringComparer.Ordinal); // variable → every write so far adds
            foreach (var a in facts.Accesses)
            {
                if (a.Kind == AccessKind.Read)
                {
                    function.Reads.Add(a.Variable);
                    if (Site(a.Location, false) is { } read) function.Sites.Add(new(a.Variable, EdgeKinds.Read, read));
                    continue;
                }
                function.Writes.Add(a.Variable);
                // Writes that only initialize a just-spawned entity trigger nothing and do not decide how the function merges.
                adds[a.Variable] = adds.GetValueOrDefault(a.Variable, true) && (a.Add || a.SpawnInit);
                if (Site(a.Location, a.SpawnInit) is { } write)
                    function.Sites.Add(new(a.Variable, a.SpawnInit ? EdgeKinds.SpawnInit : EdgeKinds.Write, write, a.Add ? "add" : "set"));
            }
            foreach (var group in facts.Accesses.Where(a => a.Kind == AccessKind.Write).GroupBy(a => a.Variable))
                if (group.All(a => a.SpawnInit)) function.SpawnInitWrites.Add(group.Key);
            // In a function that sets the variable, `X += a` is `X = X + a`: it reads X too.
            foreach (var a in facts.Accesses.Where(a => a.Kind == AccessKind.Write && a.Add && !adds[a.Variable]))
            {
                function.Reads.Add(a.Variable);
                if (Site(a.Location, false) is { } read) function.Sites.Add(new(a.Variable, EdgeKinds.Read, read));
            }

            // Triggers, and per-entity parameters: the component is read (and for ref, written) where the parameter is declared.
            var symbol = function.Symbol;
            foreach (var t in function.Triggers)
                if (Site(symbol.Parameters.First(s => s.Name == t.Variable).Locations.FirstOrDefault(), false) is { } trigger)
                    function.Sites.Add(new(t.Variable, t.Mode == TriggerMode.OnSet ? EdgeKinds.OnSet : EdgeKinds.OnChange, trigger));
            foreach (var p in function.Params)
            {
                function.Reads.Add(p.Component);
                var parameter = symbol.Parameters.First(s => s.Name == p.Component);
                var declared = Site(parameter.Locations.FirstOrDefault(), false);
                if (declared is not null) function.Sites.Add(new(p.Component, EdgeKinds.Read, declared));
                if (!p.IsRef) continue;
                function.Writes.Add(p.Component);
                // A ref parameter is written back for every entity; its writes add only if every assignment adds and the
                // type can subtract (the runtime adds the difference the function made).
                if (!adds.ContainsKey(p.Component)) adds[p.Component] = false;
                if (adds[p.Component] && !CanSubtract(parameter.Type)) adds[p.Component] = false;
                if (declared is not null && !function.Sites.Any(s => s.Target == p.Component && s.Kind == EdgeKinds.Write))
                    function.Sites.Add(new(p.Component, EdgeKinds.Write, declared, "set"));
            }
            function.SpawnInitWrites.ExceptWith(function.Params.Where(p => p.IsRef).Select(p => p.Component));
            foreach (var (variable, add) in adds) function.WriteKinds[variable] = add ? WriteKind.Add : WriteKind.Set;

            foreach (var h in facts.HelperCalls)
            {
                function.Calls.Add(h.Name);
                if (Site(h.Location, false) is { } site) function.Sites.Add(new(h.Name, EdgeKinds.Call, site));
            }
        }

        private static bool CanSubtract(ITypeSymbol type) =>
            type.SpecialType is >= SpecialType.System_SByte and <= SpecialType.System_Double ||
            type.GetMembers("op_Subtraction").OfType<IMethodSymbol>().Any(m => m.Parameters.Length == 2 &&
                SymbolEqualityComparer.Default.Equals(m.Parameters[0].Type, type) && SymbolEqualityComparer.Default.Equals(m.Parameters[1].Type, type));

        private void ReportUseErrors(BodyFacts facts)
        {
            foreach (var e in facts.Errors) _diags.Add(At(e.Severity, e.Code, e.Message, e.Location));
        }

        // ------------------------------------------------------------------ set conflicts (TRIGGERS_SPEC 6)

        /// <summary>
        /// Two or more functions setting a variable is a conflict only if something cares about its settled value (an on-change
        /// trigger or a read). It is an error when two setters run on the same world input written every instant (one would
        /// always lose), and a warning otherwise.
        /// </summary>
        private void CheckSetConflicts()
        {
            var functions = _listeners.Values.ToList();
            var written = functions.SelectMany(f => f.Writes).Distinct(StringComparer.Ordinal).OrderBy(v => v, StringComparer.Ordinal);
            foreach (var variable in written)
            {
                var setters = functions.Where(f => f.OrdersWrite(variable) && f.KindOfWrite(variable) == WriteKind.Set)
                    .OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
                if (setters.Count < 2) continue;
                var cared = functions.Any(f => f.Reads.Contains(variable) || f.Triggers.Any(t => t.Variable == variable && t.Mode == TriggerMode.OnChange));
                if (!cared) continue;
                _conflicts.Add(variable);
                var fragment = _symbols.Variables.TryGetValue(variable, out var decl) ? decl.Fragment : null;
                var names = string.Join(", ", setters.Select(s => s.Name));
                var shared = setters.SelectMany(s => s.Triggers.Where(t => t.Mode == TriggerMode.OnSet && BuiltinNames.Inputs.ContainsKey(t.Variable)).Select(t => t.Variable))
                    .GroupBy(v => v).FirstOrDefault(g => g.Count() > 1)?.Key;
                if (shared is not null)
                    Error(Codes.SetConflict,
                        $"'{variable}' is set by {names}, which run on every write to {shared} (every instant), so all but the last in schedule order would always lose. Merge them into one function, or make the writes additions (+=, -=) so they combine.",
                        fragment);
                else
                    _diags.Add(new RippleDiagnostic(Severity.Warning, Codes.SetConflict,
                        $"'{variable}' is set by {names}. If more than one runs in the same instant, the last in schedule order wins and the others are lost (a set conflict). Use += or -= if the writes should combine.",
                        fragment));
            }
        }

        // ------------------------------------------------------------------ graph

        private ProgramGraph BuildGraph()
        {
            var functions = _listeners.Values.ToList();
            var ordering = GraphOrdering.Compute(functions); // sets Deferred on the trigger edges it defers
            _diags.AddRange(ordering.Diagnostics);

            // Built-in variables appear when used.
            var used = functions.SelectMany(f => f.Reads.Concat(f.Writes).Concat(f.Triggers.Select(t => t.Variable))).ToHashSet(StringComparer.Ordinal);
            foreach (var (name, type) in BuiltinNames.Variables)
            {
                if (!used.Contains(name)) continue;
                _symbols.Variables.TryAdd(name, new VariableDecl
                {
                    Name = name, Kind = VariableKind.Builtin, TypeName = type,
                    World = BuiltinNames.Inputs.ContainsKey(name) ? WorldRole.Input : WorldRole.Output,
                    ValueType = _symbols.ProgramBase.GetMembers(name).OfType<IPropertySymbol>().FirstOrDefault()?.Type,
                    FullTypeName = _symbols.ProgramBase.GetMembers(name).OfType<IPropertySymbol>().FirstOrDefault()?.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                });
            }

            var nodes = new List<GraphNode>();
            foreach (var v in _symbols.Variables.Values.OrderBy(v => v.Name, StringComparer.Ordinal))
            {
                var world = v.World switch { WorldRole.Input => "input", WorldRole.Output => "output", _ => null };
                nodes.Add(new GraphNode(v.Name, NodeKinds.Variable, v.TypeName, v.Fragment,
                    Component: v.Kind == VariableKind.Component ? true : null, World: world, Conflict: _conflicts.Contains(v.Name) ? true : null));
            }

            var edges = new List<GraphEdge>();
            foreach (var f in functions.OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                nodes.Add(new GraphNode(f.Name, NodeKinds.Function, Fragment: f.Fragment, PerEntity: f.Kind == ListenerKind.PerEntity ? true : null));
                foreach (var t in f.Triggers.Where(t => _symbols.Variables.ContainsKey(t.Variable)))
                {
                    var kind = t.Mode == TriggerMode.OnSet ? EdgeKinds.OnSet : EdgeKinds.OnChange;
                    edges.Add(new(t.Variable, f.Name, kind, Deferred: t.Deferred ? true : null, Locations: Locations(f.Sites, t.Variable, kind)));
                }
                foreach (var r in f.Reads.Where(r => _symbols.Variables.ContainsKey(r)))
                    edges.Add(new(r, f.Name, EdgeKinds.Read, Locations: Locations(f.Sites, r, EdgeKinds.Read)));
                foreach (var w in f.Writes.Where(w => _symbols.Variables.ContainsKey(w)))
                {
                    if (f.SpawnInitWrites.Contains(w))
                        edges.Add(new(f.Name, w, EdgeKinds.SpawnInit, Locations: Locations(f.Sites, w, EdgeKinds.SpawnInit)));
                    else
                        edges.Add(new(f.Name, w, EdgeKinds.Write, f.KindOfWrite(w) == WriteKind.Add ? "add" : "set",
                            Locations: Locations(f.Sites, w, EdgeKinds.Write)));
                }
            }

            return new ProgramGraph
            {
                Nodes = nodes,
                Edges = edges,
                Order = ordering.Order,
                Cycles = ordering.Cycles,
                Diagnostics = [],
                Fragments = _fragmentKinds.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => new FragmentInfo(k.Key, k.Value)).ToList(),
            };
        }

        private static IReadOnlyList<SourceLocation> Locations(List<EdgeSite> sites, string target, string kind) =>
            sites.Where(s => s.Target == target && s.Kind == kind).Select(s => s.Location)
                .DistinctBy(l => (l.Fragment, l.Line, l.Column))
                .OrderBy(l => l.Fragment, StringComparer.Ordinal).ThenBy(l => l.Line).ThenBy(l => l.Column)
                .ToList();

        // ------------------------------------------------------------------ disallowed APIs (rule data in ApiRules)

        private void ScanApis(string fragment, MemberDeclarationSyntax member)
        {
            var model = Model(fragment);
            var reported = new HashSet<string>(StringComparer.Ordinal);
            foreach (var node in member.DescendantNodesAndSelf())
            {
                if (node is SimpleNameSyntax simple && simple.Identifier.Text.StartsWith("__", StringComparison.Ordinal))
                {
                    Error(Codes.ReservedName, $"Names starting with '__' are reserved for generated code ('{simple.Identifier.Text}').", simple.GetLocation());
                    continue;
                }
                if (node is not (SimpleNameSyntax or PredefinedTypeSyntax)) continue;
                var info = model.GetSymbolInfo(node);
                var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
                if (symbol is null) continue;
                // Namespaces are judged by the names in them, as before, so a 'System.IO' prefix alone is not reported twice.
                var banned = symbol is INamespaceSymbol ? null : ApiRules.BannedReason(symbol);
                if (banned is not null && reported.Add(banned))
                    Error(Codes.DisallowedApi, banned, node.GetLocation());
            }
        }

        // ------------------------------------------------------------------ hash-ordered iteration (RP024, rule data in HashOrder)

        private void ScanIterationOrder(string fragment, MemberDeclarationSyntax member)
        {
            var model = Model(fragment);
            foreach (var node in member.DescendantNodes())
            {
                var source = node switch
                {
                    CommonForEachStatementSyntax loop => loop.Expression,
                    InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } => access.Expression,
                    _ => null,
                };
                if (source is null || HashOrder.Iterated(HashOrder.Describe(model, source)) is not { } iteration) continue;
                // A call iterates only if it is an order-sensitive extension method (looked up last: most calls are not on these collections).
                if (node is InvocationExpressionSyntax call && (model.GetSymbolInfo(call).Symbol is not IMethodSymbol method || !HashOrder.IsOrderSensitive(method))) continue;
                if (HashOrder.WhyUnstable(iteration.Key) is not { } reason) continue;
                var key = iteration.Key.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
                _diags.Add(At(Severity.Warning, Codes.UnstableOrder,
                    $"'{source}' is a {iteration.Collection}<{key}{(iteration.Collection == "ImmutableDictionary" ? ", ..." : "")}>, which is visited in hash order, and {reason}, so the order (and anything that depends on it) can differ between runs. Use {iteration.Sorted} instead.",
                    source.GetLocation()));
            }
        }

        /// <summary>The fragment, line, column and trimmed source line of a location inside a fragment.</summary>
        private SourceLocation? Site(Location? location, bool spawnInit)
        {
            if (location?.SourceTree is not { } tree || !_fragmentOfTree.TryGetValue(tree, out var fragment)) return null;
            var mapped = location.GetMappedLineSpan().StartLinePosition;
            var raw = location.GetLineSpan().StartLinePosition.Line;
            var text = tree.GetText().Lines[raw].ToString().Trim();
            return new SourceLocation(fragment, mapped.Line + 1, mapped.Character + 1, text, spawnInit ? true : null);
        }

        // ------------------------------------------------------------------ diagnostics helpers

        private void Error(string code, string message, string? fragment, int line = 0, int column = 0) =>
            _diags.Add(new RippleDiagnostic(Severity.Error, code, message, fragment, line, column));

        private void Warning(string code, string message, string? fragment) =>
            _diags.Add(new RippleDiagnostic(Severity.Warning, code, message, fragment));

        private void Error(string code, string message, Location? location) => _diags.Add(At(Severity.Error, code, message, location));

        private void Warning(string code, string message, Location? location) => _diags.Add(At(Severity.Warning, code, message, location));

        private RippleDiagnostic At(Severity severity, string code, string message, Location? location)
        {
            if (location?.SourceTree is { } tree && _fragmentOfTree.TryGetValue(tree, out var fragment))
            {
                var span = location.GetMappedLineSpan();
                return new RippleDiagnostic(severity, code, message, fragment, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1,
                    span.EndLinePosition.Line + 1, span.EndLinePosition.Character + 1);
            }
            return new RippleDiagnostic(severity, code, message);
        }
    }
}
