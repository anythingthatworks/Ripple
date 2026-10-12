using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Ripple.Builtins;

namespace Ripple.Core;

/// <summary>The result of analyzing a program: declarations, the read/write graph, and diagnostics.</summary>
public sealed class ProgramAnalysis
{
    public required ProgramSource Source { get; init; }
    public required CSharpCompilation Compilation { get; init; }
    public required SyntaxTree PreludeTree { get; init; }

    /// <summary>Fragment name → parsed tree (the fragment wrapped in <c>partial class RippleProgram</c>).</summary>
    public required IReadOnlyDictionary<string, SyntaxTree> Trees { get; init; }

    public required IReadOnlyDictionary<string, VariableDecl> Variables { get; init; }
    public required IReadOnlyDictionary<string, ListenerDecl> Listeners { get; init; }
    public required IReadOnlyDictionary<string, HelperDecl> Helpers { get; init; }
    public required IReadOnlyList<DataTypeDecl> DataTypes { get; init; }
    public required ProgramGraph Graph { get; init; }
    public required IReadOnlyList<RippleDiagnostic> Diagnostics { get; init; }

    public bool HasErrors => Diagnostics.Any(d => d.IsError);

    /// <summary>Variables that some listener reads through Previous; only these are snapshotted.</summary>
    public IReadOnlySet<string> PreviousReadVariables =>
        Listeners.Values.SelectMany(l => l.PreviousReads).ToHashSet(StringComparer.Ordinal);

    public IEnumerable<ListenerDecl> OrderedListeners => Graph.Order.Select(n => Listeners[n]);
}

/// <summary>Analyzes a Ripple program against the language rules of section 4 and builds its graph (section 5.1).</summary>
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
        private readonly Dictionary<string, List<NamedUse>> _drawingCalls = new(StringComparer.Ordinal);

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
                EventDefinition = _compilation.GetTypeByMetadataName("Ripple.Builtins.Event`1")!,
                EntityType = _compilation.GetTypeByMetadataName(typeof(Entity).FullName!)!,
                PreviousAttribute = _compilation.GetTypeByMetadataName(typeof(PreviousAttribute).FullName!)!,
            };

            ReportCompileErrors();
            foreach (var (name, member) in _members) Declare(name, member);
            foreach (var (name, member) in _members) Validate(name, member);
            foreach (var (name, member) in _members) ScanApis(name, member);
            foreach (var (name, member) in _members) ScanIterationOrder(name, member);
            CheckDrawingInSinks();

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
                    Error(Codes.DisallowedConstruct, $"Classes are not allowed ('{c.Identifier.Text}'). Declare data as a record, e.g. 'record {c.Identifier.Text}(int X);', and behavior as listeners or helpers.", c.Identifier.GetLocation());
                    break;
                case InterfaceDeclarationSyntax i:
                    Error(Codes.DisallowedConstruct, $"Interfaces are not allowed ('{i.Identifier.Text}').", i.Identifier.GetLocation());
                    break;
                case PropertyDeclarationSyntax p:
                    Error(Codes.DisallowedConstruct, $"Properties are not allowed at top level ('{p.Identifier.Text}'). Declare a variable instead, e.g. '{p.Type} {p.Identifier.Text} = default;'.", p.Identifier.GetLocation());
                    break;
                case EventFieldDeclarationSyntax e:
                    Error(Codes.DisallowedConstruct, "C# events are not allowed; declare an Event<T> variable instead, e.g. 'Event<Hit> Hits;'.", e.GetLocation());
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
                    AwaitExpressionSyntax => "'await' is not allowed: listeners run synchronously within a frame.",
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

                    if (_symbols.IsTable(symbol.Type, out var isEvent))
                    {
                        var element = ((INamedTypeSymbol)symbol.Type).TypeArguments[0];
                        var kind = isEvent ? VariableKind.Event : VariableKind.Component;
                        if (declarator.Initializer is not null)
                            Error(Codes.InvalidVariable, $"{(isEvent ? "Event" : "Component")} '{name}' is created by the runtime; remove its initializer.", declarator.Initializer.GetLocation());
                        if (TypeRules.WhyMutable(element) is { } reason)
                            Error(Codes.MutableType, $"{(isEvent ? "Event" : "Component")} '{name}' has a mutable value type: {reason}. State must be immutable so every change is an assignment.", field.Declaration.Type.GetLocation());
                        _symbols.Variables[name] = new VariableDecl
                        {
                            Name = name, Kind = kind, Fragment = fragment, ValueType = element,
                            TypeName = element.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                            FullTypeName = element.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                        };
                        _fragmentKinds[fragment] = isEvent ? NodeKinds.Event : NodeKinds.Component;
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
                        _fragmentKinds[fragment] = NodeKinds.Global;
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

        private void DeclareMethod(string fragment, MethodDeclarationSyntax method, IMethodSymbol symbol)
        {
            var name = symbol.Name;
            if (!symbol.ReturnsVoid || symbol.IsGenericMethod)
            {
                DeclareHelper(fragment, name, symbol);
                return;
            }

            var parameters = symbol.Parameters;
            if (parameters.Length == 0)
            {
                _listeners[name] = new ListenerDecl { Name = name, Kind = ListenerKind.Global, Fragment = fragment, Symbol = symbol, Syntax = method };
                _symbols.Listeners.Add(name);
                return;
            }

            var hasEntity = SymbolEqualityComparer.Default.Equals(parameters[0].Type, _symbols.EntityType) && parameters[0].RefKind == RefKind.None;
            var rest = parameters.Skip(hasEntity ? 1 : 0).ToList();
            var byRef = rest.Count > 0 && rest.All(p => p.RefKind is RefKind.Ref or RefKind.In or RefKind.RefReadOnlyParameter);
            if (!byRef)
            {
                DeclareHelper(fragment, name, symbol);
                return;
            }

            var componentNames = _members.Values.OfType<FieldDeclarationSyntax>()
                .Select(f => f.Declaration.Variables[0].Identifier.Text).ToHashSet(StringComparer.Ordinal);
            var matched = rest.Where(p => componentNames.Contains(p.Name)).ToList();
            if (matched.Count == 0)
            {
                DeclareHelper(fragment, name, symbol);
                return;
            }

            var valid = true;
            var listenerParams = new List<ListenerParam>();
            foreach (var p in rest)
            {
                var location = p.Locations.FirstOrDefault();
                if (!componentNames.Contains(p.Name))
                {
                    Error(Codes.InvalidPerEntityListener, $"Per-entity listener '{name}': parameter '{p.Name}' does not name a component. Every ref/in parameter must be named after a component table, e.g. 'ref Vector2 Position'.", location);
                    valid = false;
                    continue;
                }

                var field = _symbols.Program.GetMembers(p.Name).OfType<IFieldSymbol>().FirstOrDefault();
                if (field is null || !_symbols.IsTable(field.Type, out var isEvent) || isEvent)
                {
                    Error(Codes.InvalidPerEntityListener, $"Per-entity listener '{name}': '{p.Name}' is not a component table, so it cannot be a ref/in parameter.", location);
                    valid = false;
                    continue;
                }

                var element = ((INamedTypeSymbol)field.Type).TypeArguments[0];
                if (!SymbolEqualityComparer.Default.Equals(element, p.Type))
                {
                    Error(Codes.InvalidPerEntityListener, $"Per-entity listener '{name}': parameter '{p.Name}' has type '{p.Type.ToDisplayString()}' but component '{p.Name}' holds '{element.ToDisplayString()}'.", location);
                    valid = false;
                    continue;
                }

                var isPrevious = p.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, _symbols.PreviousAttribute));
                var refKind = p.RefKind == RefKind.RefReadOnlyParameter ? RefKind.In : p.RefKind;
                if (isPrevious && refKind == RefKind.Ref)
                {
                    Error(Codes.InvalidPrevious, $"Per-entity listener '{name}': [Previous] parameter '{p.Name}' must be 'in', because the previous frame cannot be written.", location);
                    valid = false;
                    continue;
                }

                listenerParams.Add(new ListenerParam(p.Name, refKind, isPrevious, element.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));
            }

            if (!valid) return;
            _listeners[name] = new ListenerDecl
            {
                Name = name, Kind = ListenerKind.PerEntity, Fragment = fragment, Symbol = symbol, Syntax = method,
                Params = listenerParams, HasEntityParam = hasEntity,
            };
            _symbols.Listeners.Add(name);
        }

        private void DeclareHelper(string fragment, string name, IMethodSymbol symbol)
        {
            _helpers[name] = new HelperDecl { Name = name, Fragment = fragment, Symbol = symbol };
            _symbols.Helpers.Add(name);
            _fragmentKinds[fragment] = NodeKinds.Helper;
        }

        // ------------------------------------------------------------------ validation

        /// <summary>Second pass: extract reads/writes and enforce purity and initializer rules.</summary>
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
                        Error(Codes.InvalidInitializer, a.Variable == BuiltinNames.Entities
                            ? $"The initializer of '{name}' calls Spawn/Destroy; initial values are computed once before the first frame and cannot change state. Spawn entities from a listener instead."
                            : $"The initializer of '{name}' reads '{a.Variable}'. Initial values must not depend on other variables; compute it in a listener instead.", a.Location);
                    foreach (var d in facts.DrawingCalls)
                        Error(Codes.DrawingOutsideSink, $"The initializer of '{name}' calls '{d.Name}'; drawing is only allowed in sinks.", d.Location);
                    foreach (var l in facts.ListenerCalls)
                        Error(Codes.ListenerCalled, $"The initializer of '{name}' calls listener '{l.Name}'. Listeners are run by the scheduler and cannot be called directly.", l.Location);
                    return;
                }

                case MethodDeclarationSyntax method:
                {
                    var name = method.Identifier.Text;
                    if (model.GetOperation(method) is not { } op) return;
                    var facts = AccessCollector.Collect(op, _symbols);
                    ReportUseErrors(facts);
                    foreach (var l in facts.ListenerCalls)
                        Error(Codes.ListenerCalled, $"'{name}' calls listener '{l.Name}'. Listeners are run by the scheduler and cannot be called directly; move shared logic into a helper.", l.Location);

                    if (_listeners.TryGetValue(name, out var listener))
                    {
                        foreach (var a in facts.Accesses)
                        {
                            switch (a.Kind)
                            {
                                case AccessKind.Read: listener.Reads.Add(a.Variable); break;
                                case AccessKind.Write: listener.Writes.Add(a.Variable); break;
                                case AccessKind.PreviousRead: listener.PreviousReads.Add(a.Variable); break;
                            }
                            if (Site(a.Location, a.Kind == AccessKind.Write && a.SpawnInit) is { } site)
                                listener.Sites.Add(new(a.Variable, a.Kind switch
                                {
                                    AccessKind.Write => EdgeKinds.Write,
                                    AccessKind.PreviousRead => EdgeKinds.PreviousRead,
                                    _ => EdgeKinds.Read,
                                }, site));
                        }
                        foreach (var group in facts.Accesses.Where(a => a.Kind == AccessKind.Write).GroupBy(a => a.Variable))
                            if (group.All(a => a.SpawnInit)) listener.SpawnInitWrites.Add(group.Key);
                        foreach (var p in listener.Params)
                        {
                            if (p.IsPrevious) listener.PreviousReads.Add(p.Component);
                            else listener.Reads.Add(p.Component);
                            if (p.IsRef) listener.Writes.Add(p.Component);
                            // A ref/in parameter reads (and for ref, writes) the component where it is declared.
                            var declared = Site(listener.Symbol.Parameters.First(s => s.Name == p.Component).Locations.FirstOrDefault(), false);
                            if (declared is not null)
                            {
                                listener.Sites.Add(new(p.Component, p.IsPrevious ? EdgeKinds.PreviousRead : EdgeKinds.Read, declared));
                                if (p.IsRef) listener.Sites.Add(new(p.Component, EdgeKinds.Write, declared));
                            }
                        }
                        listener.SpawnInitWrites.ExceptWith(listener.Params.Where(p => p.IsRef).Select(p => p.Component));
                        foreach (var h in facts.HelperCalls)
                        {
                            listener.Calls.Add(h.Name);
                            if (Site(h.Location, false) is { } site) listener.Sites.Add(new(h.Name, EdgeKinds.Call, site));
                        }
                        _drawingCalls[name] = facts.DrawingCalls;
                    }
                    else if (_helpers.TryGetValue(name, out var helper))
                    {
                        foreach (var a in facts.Accesses.DistinctBy(a => (a.Variable, a.Kind == AccessKind.PreviousRead)))
                        {
                            var msg = a.Variable == BuiltinNames.Entities
                                ? $"Helper '{name}' calls Spawn/Destroy, which writes the built-in 'Entities'. Helpers must be pure; spawn or destroy from the listener that calls '{name}'."
                                : a.Kind == AccessKind.PreviousRead
                                    ? $"Helper '{name}' reads Previous({a.Variable}). Helpers must be pure; pass the value in as a parameter from the calling listener."
                                    : $"Helper '{name}' {(a.Kind == AccessKind.Write ? "writes" : "reads")} '{a.Variable}'. Helpers must be pure so every read and write is visible on a listener; pass the value in as a parameter{(a.Kind == AccessKind.Write ? " and return the result" : "")} instead.";
                            Error(Codes.ImpureHelper, msg, a.Location);
                        }
                        foreach (var d in facts.DrawingCalls)
                            Error(Codes.DrawingOutsideSink, $"Helper '{name}' calls '{d.Name}'. Drawing is only allowed directly in sinks; return the geometry from the helper and draw it in the sink.", d.Location);
                        foreach (var h in facts.HelperCalls)
                        {
                            helper.Calls.Add(h.Name);
                            if (Site(h.Location, false) is { } site) helper.Sites.Add(new(h.Name, EdgeKinds.Call, site));
                        }
                        _fragmentKinds[fragment] = NodeKinds.Helper;
                    }
                    return;
                }
            }
        }

        private void ReportUseErrors(BodyFacts facts)
        {
            foreach (var e in facts.Errors) Error(e.Code, e.Message, e.Location);
        }

        private void CheckDrawingInSinks()
        {
            foreach (var (name, listener) in _listeners)
            {
                _fragmentKinds[listener.Fragment] = listener.IsSink ? NodeKinds.Sink
                    : listener.Kind == ListenerKind.PerEntity ? NodeKinds.PerEntityListener : NodeKinds.GlobalListener;
                if (listener.IsSink || !_drawingCalls.TryGetValue(name, out var calls)) continue;
                foreach (var call in calls.DistinctBy(c => c.Name))
                    Error(Codes.DrawingOutsideSink,
                        $"'{call.Name}' can only be called from a sink (a listener that writes no variables), but '{name}' writes {string.Join(", ", listener.Writes)}. Move the drawing into a separate listener that only reads.",
                        call.Location);
            }
        }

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

        // ------------------------------------------------------------------ graph

        private ProgramGraph BuildGraph()
        {
            var listeners = _listeners.Values.ToList();
            var nodes = new List<GraphNode>();
            var edges = new List<GraphEdge>();

            var writersCount = new Dictionary<string, int>(StringComparer.Ordinal);
            // Writes that only initialize freshly spawned entities do not count as owning the variable.
            foreach (var l in listeners)
                foreach (var w in l.Writes.Except(l.SpawnInitWrites))
                    writersCount[w] = writersCount.GetValueOrDefault(w) + 1;

            // Built-ins appear only when used.
            var used = listeners.SelectMany(l => l.Reads.Concat(l.Writes).Concat(l.PreviousReads)).ToHashSet(StringComparer.Ordinal);
            foreach (var (name, type) in BuiltinNames.Variables)
            {
                if (!used.Contains(name)) continue;
                _symbols.Variables.TryAdd(name, new VariableDecl { Name = name, Kind = VariableKind.Builtin, TypeName = type });
            }

            foreach (var v in _symbols.Variables.Values.OrderBy(v => v.Name, StringComparer.Ordinal))
            {
                var kind = v.Kind switch
                {
                    VariableKind.Global => NodeKinds.Global,
                    VariableKind.Component => NodeKinds.Component,
                    VariableKind.Event => NodeKinds.Event,
                    _ => NodeKinds.Builtin,
                };
                var multi = v.Kind != VariableKind.Builtin && writersCount.GetValueOrDefault(v.Name) > 1;
                nodes.Add(new GraphNode(v.Name, kind, v.TypeName, v.Fragment, MultiWriter: multi ? true : null));
                if (multi)
                {
                    var writers = listeners.Where(l => l.Writes.Contains(v.Name) && !l.SpawnInitWrites.Contains(v.Name)).Select(l => l.Name).OrderBy(n => n, StringComparer.Ordinal);
                    Warning(Codes.MultiWriter,
                        $"'{v.Name}' is written by {writersCount[v.Name]} listeners ({string.Join(", ", writers)}). Multiple writers make it harder to see who owns this state; consider routing the writes through an event. (Initializing a just-spawned entity does not count.)",
                        v.Fragment);
                }
            }

            foreach (var l in listeners.OrderBy(l => l.Name, StringComparer.Ordinal))
            {
                var kind = l.IsSink ? NodeKinds.Sink : l.Kind == ListenerKind.PerEntity ? NodeKinds.PerEntityListener : NodeKinds.GlobalListener;
                nodes.Add(new GraphNode(l.Name, kind, Fragment: l.Fragment, PerEntity: l.Kind == ListenerKind.PerEntity ? true : null));
                foreach (var r in l.Reads.Where(r => _symbols.Variables.ContainsKey(r))) edges.Add(new(r, l.Name, EdgeKinds.Read, Locations: Locations(l.Sites, r, EdgeKinds.Read)));
                foreach (var w in l.Writes.Where(w => _symbols.Variables.ContainsKey(w))) edges.Add(new(l.Name, w, EdgeKinds.Write, l.SpawnInitWrites.Contains(w) ? true : null, Locations(l.Sites, w, EdgeKinds.Write)));
                foreach (var p in l.PreviousReads.Where(p => _symbols.Variables.ContainsKey(p))) edges.Add(new(p, l.Name, EdgeKinds.PreviousRead, Locations: Locations(l.Sites, p, EdgeKinds.PreviousRead)));
                foreach (var c in l.Calls) edges.Add(new(l.Name, c, EdgeKinds.Call, Locations: Locations(l.Sites, c, EdgeKinds.Call)));
            }

            foreach (var h in _helpers.Values.OrderBy(h => h.Name, StringComparer.Ordinal))
            {
                nodes.Add(new GraphNode(h.Name, NodeKinds.Helper, Fragment: h.Fragment));
                foreach (var c in h.Calls) edges.Add(new(h.Name, c, EdgeKinds.Call, Locations: Locations(h.Sites, c, EdgeKinds.Call)));
            }

            var ordering = GraphOrdering.Compute(listeners);
            _diags.AddRange(ordering.Diagnostics);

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
