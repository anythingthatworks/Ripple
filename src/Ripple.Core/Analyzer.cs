using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;
using Ripple.Builtins;

namespace Ripple.Core;

/// <summary>The result of analyzing a program: declarations, the graph of variables and reactions, and diagnostics.</summary>
public sealed class ProgramAnalysis
{
    public required ProgramSource Source { get; init; }
    public required CSharpCompilation Compilation { get; init; }
    public required SyntaxTree PreludeTree { get; init; }

    /// <summary>The generated tree that declares defined variables as members code can read (see <see cref="Mangler"/>).</summary>
    public required SyntaxTree DeclarationsTree { get; init; }

    /// <summary>The internal names given to reactions and definitions.</summary>
    public required Mangler Mangler { get; init; }

    /// <summary>Fragment name → parsed tree (the fragment, with internal names, wrapped in <c>partial class RippleProgram</c>).</summary>
    public required IReadOnlyDictionary<string, SyntaxTree> Trees { get; init; }

    public required IReadOnlyDictionary<string, VariableDecl> Variables { get; init; }

    /// <summary>The reactions (REACTIONS_SPEC 4), by id (their key).</summary>
    public required IReadOnlyDictionary<string, ListenerDecl> Listeners { get; init; }

    /// <summary>The definitions (REACTIONS_SPEC 3.2), by the variable they define.</summary>
    public required IReadOnlyDictionary<string, DefinitionDecl> Definitions { get; init; }

    public required IReadOnlyDictionary<string, HelperDecl> Helpers { get; init; }
    public required IReadOnlyList<DataTypeDecl> DataTypes { get; init; }
    public required ProgramGraph Graph { get; init; }
    public required IReadOnlyList<RippleDiagnostic> Diagnostics { get; init; }

    /// <summary>The name each fragment should have (REACTIONS_SPEC 10): reactions after their key, parts after their entity set.</summary>
    public required IReadOnlyDictionary<string, string> ExpectedFragmentNames { get; init; }

    public bool HasErrors => Diagnostics.Any(d => d.IsError);

    public IEnumerable<ListenerDecl> OrderedListeners => Graph.Order.Where(Listeners.ContainsKey).Select(n => Listeners[n]);

    /// <summary>The reaction or definition declared in a fragment, if any.</summary>
    public ListenerDecl? ReactionIn(string fragment) => Listeners.Values.FirstOrDefault(l => l.Fragment == fragment);

    /// <summary>
    /// Whether anything cares about a variable's settled value (REACTIONS_SPEC 5.2): a change trigger, a definition that
    /// reads it, or a reaction that reads it.
    /// </summary>
    public bool IsSettledValueUsed(string variable) =>
        Listeners.Values.Any(l => l.Reads.Contains(variable) || l.Triggers.Any(t => t.Variable == variable && t.Mode == TriggerMode.OnChange)) ||
        Definitions.Values.Any(d => d.Reads.Contains(variable));
}

/// <summary>Analyzes a Ripple program against the language rules and builds its graph (REACTIONS_SPEC).</summary>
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
        private readonly Dictionary<string, string> _expectedNames = new(StringComparer.Ordinal);

        private readonly Dictionary<string, ListenerDecl> _listeners = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ListenerDecl> _reactionOfFragment = new(StringComparer.Ordinal);
        private readonly Dictionary<string, DefinitionDecl> _definitions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, DefinitionPart> _partOfFragment = new(StringComparer.Ordinal);
        private readonly Dictionary<string, HelperDecl> _helpers = new(StringComparer.Ordinal);
        private readonly List<DataTypeDecl> _dataTypes = [];
        private readonly HashSet<string> _conflicts = new(StringComparer.Ordinal);

        private Mangler _mangler = null!;
        private ProgramSymbols _symbols = null!;
        private CSharpCompilation _compilation = null!;

        public ProgramAnalysis Execute()
        {
            _mangler = Mangler.Plan(source.Fragments.Select(f => KeyValuePair.Create(f.Name, f.Text)));
            foreach (Fragment fragment in source.Fragments) Parse(fragment);
            CheckDuplicateNames();

            SyntaxTree prelude = CSharpSyntaxTree.ParseText(RoslynSetup.Prelude, RoslynSetup.ParseOptions, path: "<prelude>", encoding: Encoding.UTF8);
            IEnumerable<string> stateNames = _members.Values.OfType<FieldDeclarationSyntax>().Select(f => f.Declaration.Variables[0].Identifier.Text);
            SyntaxTree declarations = CSharpSyntaxTree.ParseText(_mangler.DeclarationsTree(stateNames), RoslynSetup.ParseOptions, path: "<definitions>", encoding: Encoding.UTF8);
            _compilation = CSharpCompilation.Create("RippleAnalysis", [prelude, declarations, .. _trees.Values], RoslynSetup.References, RoslynSetup.CompilationOptions);
            _symbols = new ProgramSymbols
            {
                Program = _compilation.GetTypeByMetadataName("RippleProgram")!,
                ProgramBase = _compilation.GetTypeByMetadataName(typeof(ProgramBase).FullName!)!,
                ComponentDefinition = _compilation.GetTypeByMetadataName("Ripple.Builtins.Component`1")!,
                EntityType = _compilation.GetTypeByMetadataName(typeof(Entity).FullName!)!,
                PreviousAttribute = _compilation.GetTypeByMetadataName(typeof(PreviousAttribute).FullName!)!,
                WrittenDefinition = _compilation.GetTypeByMetadataName("Ripple.Builtins.Written`1")!,
                ChangedDefinition = _compilation.GetTypeByMetadataName("Ripple.Builtins.Changed`1")!,
                NextDefinition = _compilation.GetTypeByMetadataName("Ripple.Builtins.Next`1")!,
            };

            ReportCompileErrors();
            // State first, then definitions (so per-entity definitions are variables), then reactions and helpers.
            foreach ((string? name, MemberDeclarationSyntax? member) in _members.Where(m => m.Value is FieldDeclarationSyntax or BaseTypeDeclarationSyntax)) Declare(name, member);
            DeclareDefinitions();
            foreach ((string? name, MemberDeclarationSyntax? member) in _members.Where(m => m.Value is MethodDeclarationSyntax && !_partOfFragment.ContainsKey(m.Key))) Declare(name, member);
            foreach ((string? name, MemberDeclarationSyntax? member) in _members) Validate(name, member);
            foreach ((string? name, MemberDeclarationSyntax? member) in _members) ScanApis(name, member);
            foreach ((string? name, MemberDeclarationSyntax? member) in _members) ScanIterationOrder(name, member);
            foreach ((string? name, MemberDeclarationSyntax? member) in _members) ScanImplicitTypes(name, member);
            CheckKeys();
            CheckSetConflicts();
            CheckInputs();
            CheckFragmentNames();

            ProgramGraph graph = BuildGraph();
            List<RippleDiagnostic> diagnostics = _diags
                .Select(d => d with { Message = _mangler.Unmangle(d.Message) })
                .Distinct()
                .OrderBy(d => d.Fragment ?? "", StringComparer.Ordinal)
                .ThenBy(d => d.Line).ThenBy(d => d.Column).ThenBy(d => d.Code, StringComparer.Ordinal)
                .ToList();
            graph = new ProgramGraph
            {
                Nodes = graph.Nodes, Edges = graph.Edges, Order = graph.Order, Fragments = graph.Fragments,
                Diagnostics = diagnostics, Loops = graph.Loops, Groups = graph.Groups,
            };

            return new ProgramAnalysis
            {
                Source = source,
                Compilation = _compilation,
                PreludeTree = prelude,
                DeclarationsTree = declarations,
                Mangler = _mangler,
                Trees = _trees,
                Variables = _symbols.Variables,
                Listeners = _listeners,
                Definitions = _definitions,
                Helpers = _helpers,
                DataTypes = _dataTypes,
                Graph = graph,
                Diagnostics = diagnostics,
                ExpectedFragmentNames = _expectedNames,
            };
        }

        // ------------------------------------------------------------------ parsing

        private void Parse(Fragment fragment)
        {
            string text = _mangler.Apply(fragment.Name, fragment.Text);
            SyntaxTree tree = CSharpSyntaxTree.ParseText(WrapperPrefix + text + WrapperSuffix, RoslynSetup.ParseOptions, path: fragment.Path, encoding: Encoding.UTF8);
            _trees[fragment.Name] = tree;
            _fragmentOfTree[tree] = fragment.Name;
            _fragmentKinds[fragment.Name] = "invalid";

            if (UsingOrNamespace.Match(fragment.Text) is { Success: true } m)
            {
                int line = fragment.Text[..m.Index].Count(c => c == '\n') + 1;
                Error(Codes.DisallowedConstruct, $"'{m.Value.Trim()}' is not allowed in a fragment. Fragments contain only a declaration; the compiler provides the usings System, System.Numerics, System.Linq, System.Collections.Immutable and Ripple.Builtins.", fragment.Name, line, 1);
                _broken.Add(fragment.Name);
                return;
            }

            List<Diagnostic> syntaxErrors = tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
            foreach (Diagnostic? d in syntaxErrors)
                Error(Codes.SyntaxError, $"{d.Id}: {d.GetMessage()}", d.Location);
            if (syntaxErrors.Count > 0) _broken.Add(fragment.Name);

            CompilationUnitSyntax root = (CompilationUnitSyntax)tree.GetRoot();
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
                string names = string.Join(", ", wrapper.Members.Select(DeclaredName));
                Error(Codes.OneDeclarationPerFile, $"The fragment contains {wrapper.Members.Count} declarations ({names}); move each into its own file named after it.", fragment.Name);
                _broken.Add(fragment.Name);
                return;
            }

            MemberDeclarationSyntax member = wrapper.Members[0];
            if (member is FieldDeclarationSyntax { Declaration.Variables.Count: > 1 } multi)
            {
                Error(Codes.OneDeclarationPerFile, $"Declare one variable per fragment ({string.Join(", ", multi.Declaration.Variables.Select(v => v.Identifier.Text))}); split them into separate files.", multi.GetLocation());
                _broken.Add(fragment.Name);
                return;
            }

            string declared = DeclaredName(member);
            if (Shape(fragment.Name) is DeclarationShape.Other && BuiltinNames.IsReserved(declared))
                Error(Codes.ReservedName, $"'{declared}' is reserved by Ripple (a built-in or internal name); choose another name.", fragment.Name);

            CheckSyntaxRules(fragment.Name, member);
            _members[fragment.Name] = member;
        }

        private DeclarationShape Shape(string fragment) =>
            _mangler.Declarations.TryGetValue(fragment, out ShapedDeclaration? d) ? d.Shape : DeclarationShape.Other;

        /// <summary>A declaration's name as users see it (a definition's variable; "On" for a reaction).</summary>
        private string DeclaredName(string fragment, MemberDeclarationSyntax member) =>
            _mangler.Declarations.TryGetValue(fragment, out ShapedDeclaration? d) && d.Shape != DeclarationShape.Other ? d.Name : DeclaredName(member);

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

        /// <summary>Names must be unique, except a reaction's (it has none) and the parts of one additive definition.</summary>
        private void CheckDuplicateNames()
        {
            IEnumerable<(string Fragment, string Name, bool Definition)> named = _members.Where(m => Shape(m.Key) is not (DeclarationShape.Reaction or DeclarationShape.GlobalDefinition or DeclarationShape.PerEntityDefinition or DeclarationShape.DefinitionPart))
                .Select(m => (Fragment: m.Key, Name: DeclaredName(m.Value), Definition: false))
                .Concat(_members.Where(m => Shape(m.Key) is DeclarationShape.GlobalDefinition or DeclarationShape.PerEntityDefinition or DeclarationShape.DefinitionPart)
                    .GroupBy(m => DeclaredName(m.Key, m.Value)).Select(g => (Fragment: g.First().Key, Name: g.Key, Definition: true)));
            foreach (IGrouping<string, (string Fragment, string Name, bool Definition)>? group in named.GroupBy(n => n.Name).Where(g => g.Count() > 1))
            {
                string files = string.Join(", ", group.Select(g => g.Fragment + ".cs"));
                string message = group.Any(g => g.Definition) && group.Any(g => !g.Definition)
                    ? $"'{group.Key}' is declared both as state and with a definition ({files}). A variable is state (written by reactions) or defined, not both."
                    : $"'{group.Key}' is declared in more than one fragment ({files}); names must be unique.";
                foreach ((string? fragment, string _, bool _) in group)
                    Error(Codes.DuplicateName, message, fragment);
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
                        Error(Codes.EventRemoved, $"Event<T> was removed: an event is an ordinary variable that reactions trigger on for every write. Declare '{evt.TypeArgumentList.Arguments[0]} {field.Declaration.Variables[0].Identifier.Text} = default;' (or a component, for one per entity) and react with 'void On(Written<{evt.TypeArgumentList.Arguments[0]}> {field.Declaration.Variables[0].Identifier.Text})'.", field.Declaration.Type.GetLocation());
                        _broken.Add(fragment);
                    }
                    break;
                case MethodDeclarationSyntax method:
                    if (method.Body is null && method.ExpressionBody is null)
                        Error(Codes.DisallowedConstruct, $"Method '{DeclaredName(fragment, method)}' needs a body.", method.GetLocation());
                    break;
                case RecordDeclarationSyntax record:
                    foreach (MemberDeclarationSyntax? m in record.Members.Where(m => m is not (PropertyDeclarationSyntax or ConstructorDeclarationSyntax)))
                        Error(Codes.RecordMember, $"Record '{record.Identifier.Text}' may only contain properties and constructors; '{DeclaredName(m)}' is not allowed. Move behavior into a helper, e.g. 'float Area(Shape s) => ...'.", m.GetLocation());
                    break;
                case StructDeclarationSyntax @struct:
                    foreach (MemberDeclarationSyntax? m in @struct.Members.Where(m => m is not (PropertyDeclarationSyntax or ConstructorDeclarationSyntax or FieldDeclarationSyntax)))
                        Error(Codes.RecordMember, $"Struct '{@struct.Identifier.Text}' may only contain fields, properties and constructors; '{DeclaredName(m)}' is not allowed. Move behavior into a helper.", m.GetLocation());
                    break;
                case EnumDeclarationSyntax:
                    break;
                case ClassDeclarationSyntax c:
                    Error(Codes.DisallowedConstruct, $"Classes are not allowed ('{c.Identifier.Text}'). Declare data as a record, e.g. 'record {c.Identifier.Text}(int X);', and behavior as reactions, definitions or helpers.", c.Identifier.GetLocation());
                    break;
                case InterfaceDeclarationSyntax i:
                    Error(Codes.DisallowedConstruct, $"Interfaces are not allowed ('{i.Identifier.Text}').", i.Identifier.GetLocation());
                    break;
                case PropertyDeclarationSyntax p when !Mangler.IsDefinitionProperty(p):
                    Error(Codes.DisallowedConstruct, $"A property with a setter is not allowed ('{DeclaredName(fragment, p)}'). Declare a variable, e.g. '{p.Type} {DeclaredName(fragment, p)} = default;', or define one with a get-only property, e.g. '{p.Type} {DeclaredName(fragment, p)} => ...;'.", p.Identifier.GetLocation());
                    break;
                case PropertyDeclarationSyntax:
                    break;
                case EventFieldDeclarationSyntax e:
                    Error(Codes.DisallowedConstruct, "C# events are not allowed; declare a variable and react to it, e.g. 'ShipHit LastShipHit = default;' and 'void On(Written<ShipHit> LastShipHit)'.", e.GetLocation());
                    break;
                default:
                    Error(Codes.DisallowedConstruct, $"A {member.Kind()} is not allowed in a Ripple program.", member.GetLocation());
                    break;
            }

            foreach (SyntaxToken token in member.DescendantTokens())
            {
                if (token.IsKind(SyntaxKind.AsyncKeyword) && token.Parent is IdentifierNameSyntax) continue; // 'async' used as a name
                if (ConstructRules.DisallowedModifiers.TryGetValue(token.Kind(), out string? what))
                    Error(Codes.DisallowedConstruct, what + ".", token.GetLocation());
            }

            foreach (SyntaxNode node in member.DescendantNodes())
            {
                string? what = node switch
                {
                    AwaitExpressionSyntax => "'await' is not allowed: reactions run synchronously within an instant.",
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
            foreach (Diagnostic d in _compilation.GetDiagnostics())
            {
                if (d.Severity != DiagnosticSeverity.Error || SuppressedRoslynErrors.Contains(d.Id)) continue;
                SyntaxTree? tree = d.Location.SourceTree;
                if (tree is null || !_fragmentOfTree.TryGetValue(tree, out string? fragment))
                {
                    // Errors in the generated declarations repeat ones in the fragments (an unknown type, a duplicate name).
                    if (tree?.FilePath == "<definitions>") continue;
                    Error(Codes.CompileError, $"{d.Id}: {d.GetMessage()}", (string?)null);
                    continue;
                }
                if (_broken.Contains(fragment)) continue; // syntax errors already reported
                Error(Codes.CompileError, $"{d.Id}: {d.GetMessage()}", d.Location);
            }
        }

        // ------------------------------------------------------------------ declarations

        private SemanticModel Model(string fragment) => _compilation.GetSemanticModel(_trees[fragment]);

        /// <summary>First pass: state variables, types, reactions and helpers (definitions have their own pass).</summary>
        private void Declare(string fragment, MemberDeclarationSyntax member)
        {
            SemanticModel model = Model(fragment);
            switch (member)
            {
                case FieldDeclarationSyntax field:
                {
                        VariableDeclaratorSyntax declarator = field.Declaration.Variables[0];
                    if (model.GetDeclaredSymbol(declarator) is not IFieldSymbol symbol) return;
                        string name = symbol.Name;
                    if (field.Modifiers.Any(SyntaxKind.ConstKeyword))
                    {
                        _dataTypes.Add(new(name, DataTypeKind.Constant, fragment));
                        _fragmentKinds[fragment] = "constant";
                        _expectedNames[fragment] = name;
                        return;
                    }
                    if (_broken.Contains(fragment)) return; // e.g. a removed Event<T>
                    _expectedNames[fragment] = name;

                    if (_symbols.IsComponent(symbol.Type))
                    {
                            ITypeSymbol element = ((INamedTypeSymbol)symbol.Type).TypeArguments[0];
                        if (declarator.Initializer is not null)
                            Error(Codes.InvalidVariable, $"Component '{name}' is created by the runtime; remove its initializer.", declarator.Initializer.GetLocation());
                        if (TypeRules.WhyMutable(element) is { } reason)
                            Error(Codes.MutableType, $"Component '{name}' has a mutable value type: {reason}. State must be immutable so every change is an assignment.", field.Declaration.Type.GetLocation());
                        _symbols.Variables[name] = new VariableDecl
                        {
                            Name = name, Kind = VariableKind.Component, Fragment = fragment, ValueType = element,
                            TypeName = element.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                            FullTypeName = element.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                            World = RoleOf(symbol),
                        };
                        _fragmentKinds[fragment] = "component";
                    }
                    else
                    {
                        if (declarator.Initializer is null)
                            Error(Codes.InvalidVariable, $"Global variable '{name}' needs an initial value, e.g. '{field.Declaration.Type} {name} = default;', or a definition, e.g. '{field.Declaration.Type} {name} => ...;'.", declarator.GetLocation());
                        if (TypeRules.WhyMutable(symbol.Type) is { } reason)
                            Error(Codes.MutableType, $"Global '{name}' has a mutable type: {reason}. State must be immutable so every change is an assignment.", field.Declaration.Type.GetLocation());
                        _symbols.Variables[name] = new VariableDecl
                        {
                            Name = name, Kind = VariableKind.Global, Fragment = fragment, ValueType = symbol.Type,
                            TypeName = symbol.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                            FullTypeName = symbol.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                            Initializer = declarator.Initializer?.Value,
                            World = RoleOf(symbol),
                            Watch = IsWatch(symbol),
                            View = IsView(symbol),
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
                    _expectedNames[fragment] = r.Identifier.Text;
                    return;
                case StructDeclarationSyntax s:
                    _dataTypes.Add(new(s.Identifier.Text, DataTypeKind.Struct, fragment));
                    _fragmentKinds[fragment] = "struct";
                    _expectedNames[fragment] = s.Identifier.Text;
                    return;
                case EnumDeclarationSyntax e:
                    _dataTypes.Add(new(e.Identifier.Text, DataTypeKind.Enum, fragment));
                    _fragmentKinds[fragment] = "enum";
                    _expectedNames[fragment] = e.Identifier.Text;
                    return;
            }
        }

        /// <summary>
        /// The definitions (REACTIONS_SPEC 3.2, 3.3): get-only properties and methods over <c>in</c> per-entity variables,
        /// grouped by the variable they define. A per-entity definition becomes a variable before reactions are declared,
        /// so they can iterate over it.
        /// </summary>
        private void DeclareDefinitions()
        {
            List<IGrouping<string, KeyValuePair<string, MemberDeclarationSyntax>>> parts = _members.Where(m => Shape(m.Key) is DeclarationShape.GlobalDefinition or DeclarationShape.PerEntityDefinition or DeclarationShape.DefinitionPart)
                .GroupBy(m => DeclaredName(m.Key, m.Value)).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
            // A per-entity definition may take another per-entity definition: declare in dependency order (a few passes).
            List<IGrouping<string, KeyValuePair<string, MemberDeclarationSyntax>>> pending = parts.ToList();
            for (int pass = 0; pass < 8 && pending.Count > 0; pass++)
            {
                List<IGrouping<string, KeyValuePair<string, MemberDeclarationSyntax>>> next = new List<IGrouping<string, KeyValuePair<string, MemberDeclarationSyntax>>>();
                foreach (IGrouping<string, KeyValuePair<string, MemberDeclarationSyntax>>? group in pending)
                    if (!TryDeclareDefinition(group.Key, group.ToList(), final: pass == 7)) next.Add(group);
                pending = next;
            }
            foreach (IGrouping<string, KeyValuePair<string, MemberDeclarationSyntax>>? group in pending) TryDeclareDefinition(group.Key, group.ToList(), final: true);
        }

        private bool TryDeclareDefinition(string name, List<KeyValuePair<string, MemberDeclarationSyntax>> members, bool final)
        {
            bool isScreen = name == BuiltinNames.Screen;
            bool additive = isScreen || members.Count > 1;
            bool perEntity = !additive && members[0].Value is MethodDeclarationSyntax;

            // Parameters must name per-entity variables already declared; otherwise wait for them (unless final).
            List<(string Fragment, MemberDeclarationSyntax Member, ISymbol Symbol, List<ListenerParam> Params)> resolved = new List<(string Fragment, MemberDeclarationSyntax Member, ISymbol Symbol, List<ListenerParam> Params)>();
            foreach ((string? fragment, MemberDeclarationSyntax? member) in members)
            {
                SemanticModel model = Model(fragment);
                ISymbol? symbol = member switch
                {
                    PropertyDeclarationSyntax p => model.GetDeclaredSymbol(p),
                    MethodDeclarationSyntax m => model.GetDeclaredSymbol(m),
                    _ => null,
                };
                if (symbol is null) return true;
                List<ListenerParam> ps = new List<ListenerParam>();
                if (symbol is IMethodSymbol method)
                {
                    foreach (IParameterSymbol p in method.Parameters)
                    {
                        if (!_symbols.Variables.TryGetValue(p.Name, out VariableDecl? v) || !v.PerEntity)
                        {
                            if (!final) return false;
                            Error(Codes.InvalidDefinition, $"The definition of '{name}' takes 'in {p.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)} {p.Name}', but '{p.Name}' is not a component or a per-entity definition.", p.Locations.FirstOrDefault());
                            continue;
                        }
                        if (!SymbolEqualityComparer.Default.Equals(p.Type, v.ValueType))
                            Error(Codes.InvalidDefinition, $"The definition of '{name}': parameter '{p.Name}' has type '{p.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}' but '{p.Name}' holds '{v.TypeName}'.", p.Locations.FirstOrDefault());
                        ps.Add(new ListenerParam(p.Name, RefKind.In, p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));
                    }
                }
                resolved.Add((fragment, member, symbol, ps));
            }

            ITypeSymbol? type = resolved[0].Symbol switch { IPropertySymbol p => p.Type, IMethodSymbol m => m.ReturnType, _ => null };
            if (type is null) return true;
            foreach ((string Fragment, MemberDeclarationSyntax Member, ISymbol Symbol, List<ListenerParam> Params) r in resolved.Skip(1))
            {
                ITypeSymbol? other = r.Symbol switch { IPropertySymbol p => p.Type, IMethodSymbol m => m.ReturnType, _ => null };
                if (!SymbolEqualityComparer.Default.Equals(other, type))
                    Error(Codes.InvalidDefinition, $"The parts of '{name}' must all have the same type ('{type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}'), but one is '{other?.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}'.", r.Member.GetLocation());
            }
            if (additive && !TypeRules.HasAddition(type))
                Error(Codes.InvalidDefinition, $"'{name}' is defined in {members.Count} parts, so its type must have a + operator to sum them; '{type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}' has none.", resolved[0].Member.GetLocation());
            if (TypeRules.WhyMutable(type) is { } reason)
                Error(Codes.MutableType, $"Defined variable '{name}' has a mutable type: {reason}.", resolved[0].Member.GetLocation());

            DefinitionDecl definition = new DefinitionDecl
            {
                Variable = name, PerEntity = perEntity, Additive = additive, ValueType = type,
                TypeName = type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                FullTypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            };
            foreach ((string? fragment, MemberDeclarationSyntax? member, ISymbol? symbol, List<ListenerParam>? ps) in resolved)
            {
                DefinitionPart part = new DefinitionPart { Fragment = fragment, MemberName = symbol.Name, Syntax = member, Symbol = symbol, Params = ps };
                definition.Parts.Add(part);
                _partOfFragment[fragment] = part;
                _fragmentKinds[fragment] = "definition";
                _expectedNames[fragment] = additive && ps.Count > 0 ? $"{name} per {part.Key}" : name;
            }
            definition.Parts.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            foreach (IGrouping<string, DefinitionPart>? group in definition.Parts.GroupBy(p => p.Key).Where(g => g.Count() > 1))
                foreach (DefinitionPart? p in group)
                    Error(Codes.DuplicatePart, $"'{name}' has more than one part {(group.Key.Length == 0 ? "with no entity set" : $"per {group.Key}")} ({string.Join(", ", group.Select(x => x.Fragment + ".cs"))}). There is at most one part per entity set: merge them into one.", p.Fragment);

            _definitions[name] = definition;
            if (isScreen)
            {
                _symbols.Variables[name] = BuiltinVariable(name, WorldRole.Output);
                _symbols.Variables[name].Definition = definition;
            }
            else
            {
                _symbols.Variables[name] = new VariableDecl
                {
                    Name = name, Kind = perEntity ? VariableKind.Component : VariableKind.Global, Fragment = definition.Fragment,
                    ValueType = type, TypeName = definition.TypeName, FullTypeName = definition.FullTypeName, Definition = definition,
                    World = resolved.Any(r => RoleOf(r.Symbol) == WorldRole.Output) ? WorldRole.Output : WorldRole.None,
                    Watch = resolved.Any(r => IsWatch(r.Symbol)),
                    View = resolved.Any(r => IsView(r.Symbol)),
                };
            }
            return true;
        }

        /// <summary>[Input] or [Output] on a program variable: the host writes it, or reads it.</summary>
        private static bool IsWatch(ISymbol symbol) => symbol.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "Ripple.Builtins.WatchAttribute");

        private static bool IsView(ISymbol symbol) => symbol.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "Ripple.Builtins.ViewAttribute");

        private static WorldRole RoleOf(ISymbol symbol)
        {
            foreach (AttributeData a in symbol.GetAttributes())
                switch (a.AttributeClass?.ToDisplayString())
                {
                    case "Ripple.Builtins.InputAttribute": return WorldRole.Input;
                    case "Ripple.Builtins.OutputAttribute": return WorldRole.Output;
                }
            return WorldRole.None;
        }

        private VariableDecl BuiltinVariable(string name, WorldRole role) => new()
        {
            Name = name, Kind = VariableKind.Builtin, TypeName = BuiltinNames.Variables[name], World = role,
            ValueType = _symbols.ProgramBase.GetMembers(name).OfType<IPropertySymbol>().FirstOrDefault()?.Type,
            FullTypeName = _symbols.ProgramBase.GetMembers(name).OfType<IPropertySymbol>().FirstOrDefault()?.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
        };

        /// <summary>The value type of a variable a parameter can name: a global's type, a per-entity variable's element type, a built-in's type.</summary>
        private ITypeSymbol? VariableType(string name, out bool isComponent, out bool exists)
        {
            isComponent = false;
            exists = true;
            if (_symbols.Variables.TryGetValue(name, out VariableDecl? v) && v.Kind != VariableKind.Builtin)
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
        /// A void method whose parameters are all a trigger, an entity, or per-entity variables is a reaction (REACTIONS_SPEC 4).
        /// Anything else is a pure helper.
        /// </summary>
        private void DeclareMethod(string fragment, MethodDeclarationSyntax method, IMethodSymbol symbol)
        {
            string shown = DeclaredName(fragment, method);
            if (!symbol.ReturnsVoid || symbol.IsGenericMethod)
            {
                DeclareHelper(fragment, symbol.Name, symbol);
                return;
            }

            List<TriggerDecl> triggers = new List<TriggerDecl>();
            List<ListenerParam> iteration = new List<ListenerParam>();
            List<ParameterSlot> slots = new List<ParameterSlot>();
            bool hasEntity = false;
            List<(string Code, string Message, Location? Location)> problems = new List<(string Code, string Message, Location? Location)>();
            foreach (IParameterSymbol p in symbol.Parameters)
            {
                Location? location = p.Locations.FirstOrDefault();
                if (p.RefKind == RefKind.None && SymbolEqualityComparer.Default.Equals(p.Type, _symbols.EntityType))
                {
                    if (hasEntity) problems.Add((Codes.InvalidFunction, "A reaction takes at most one Entity parameter.", location));
                    hasEntity = true;
                    slots.Add(new ParameterSlot(ParameterRole.Entity, 0));
                    continue;
                }

                ITypeSymbol? type = VariableType(p.Name, out bool isComponent, out bool exists);
                if (p.RefKind is RefKind.Ref or RefKind.In or RefKind.RefReadOnlyParameter)
                {
                    // Per-entity iteration: ref/in parameters named after per-entity variables.
                    if (!exists || !isComponent)
                    {
                        problems.Add((Codes.InvalidPerEntityListener, exists
                            ? $"'{p.Name}' is not a component or a per-entity definition, so it cannot be a ref/in parameter."
                            : $"Parameter '{p.Name}' does not name a component. Every ref/in parameter must be named after a component or a per-entity definition, e.g. 'ref Vector2 Position'.", location));
                        continue;
                    }
                    if (!SymbolEqualityComparer.Default.Equals(type, p.Type))
                    {
                        problems.Add((Codes.InvalidPerEntityListener, $"Parameter '{p.Name}' has type '{p.Type.ToDisplayString()}' but '{p.Name}' holds '{type!.ToDisplayString()}'.", location));
                        continue;
                    }
                    if (p.RefKind == RefKind.Ref && _symbols.Variables[p.Name].IsDefined)
                        problems.Add((Codes.DefinedVariableWritten, $"'{p.Name}' is defined, so it cannot be a ref parameter: only state is written. Take it as 'in {p.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)} {p.Name}'.", location));
                    if (p.GetAttributes().Any(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, _symbols.PreviousAttribute)))
                        Warning(Codes.PreviousNotNeeded, $"[Previous] is no longer needed: '{p.Name}' already holds the value at the start of the instant. Remove it.", location);
                    RefKind refKind = p.RefKind == RefKind.RefReadOnlyParameter ? RefKind.In : p.RefKind;
                    slots.Add(new ParameterSlot(ParameterRole.Iteration, iteration.Count));
                    iteration.Add(new ListenerParam(p.Name, refKind, p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));
                    continue;
                }

                if (p.RefKind != RefKind.None || !exists)
                {
                    // A parameter that is not a trigger, an entity or a per-entity variable: the method is a helper.
                    DeclareHelper(fragment, symbol.Name, symbol);
                    return;
                }

                // A trigger: T X / Changed<T> X (when it changes), Written<T> X (every write), each possibly in Next<…>.
                ITypeSymbol carried = p.Type;
                bool next = false;
                if (carried is INamedTypeSymbol { IsGenericType: true, TypeArguments.Length: 1 } n && SymbolEqualityComparer.Default.Equals(n.OriginalDefinition, _symbols.NextDefinition))
                {
                    next = true;
                    carried = n.TypeArguments[0];
                }
                bool rising = carried is INamedTypeSymbol { IsGenericType: false, Name: "Rising" } r && r.ContainingNamespace?.ToDisplayString() == "Ripple.Builtins";
                (TriggerMode mode, TriggerForm form, ITypeSymbol? value) = rising
                    ? (TriggerMode.OnChange, TriggerForm.Rising, (ITypeSymbol)_compilation.GetSpecialType(SpecialType.System_Boolean))
                    : carried is INamedTypeSymbol { IsGenericType: true } wrapper && wrapper.TypeArguments.Length == 1
                    ? SymbolEqualityComparer.Default.Equals(wrapper.OriginalDefinition, _symbols.WrittenDefinition)
                        ? (TriggerMode.OnSet, TriggerForm.Written, wrapper.TypeArguments[0])
                        : SymbolEqualityComparer.Default.Equals(wrapper.OriginalDefinition, _symbols.ChangedDefinition)
                            ? (TriggerMode.OnChange, TriggerForm.Changed, wrapper.TypeArguments[0])
                            : (TriggerMode.OnChange, TriggerForm.Value, carried)
                    : (TriggerMode.OnChange, TriggerForm.Value, carried);
                if (type is null || !SymbolEqualityComparer.Default.Equals(value, type))
                {
                    string want = type?.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) ?? "?";
                    problems.Add((Codes.InvalidTrigger,
                        $"Parameter '{p.Name}' names the variable {p.Name} ({want}) but has type '{p.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}'. A trigger is '{want} {p.Name}' or 'Changed<{want}> {p.Name}' (runs when it changes), 'Written<{want}> {p.Name}' (runs on every write), 'Rising {p.Name}' (a bool: runs when it becomes true), or any of these in Next<…> (runs the next frame).",
                        location));
                    continue;
                }
                if (mode == TriggerMode.OnSet && _symbols.Variables.TryGetValue(p.Name, out VariableDecl? defined) && defined.IsDefined)
                    problems.Add((Codes.WrittenDefinition, $"'{p.Name}' is defined, not written, so 'Written<…>' never fires: react to its changes with '{type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)} {p.Name}' or 'Changed<…>'.", location));
                slots.Add(new ParameterSlot(ParameterRole.Trigger, triggers.Count));
                triggers.Add(new TriggerDecl
                {
                    Variable = p.Name, Mode = mode, Form = form, IsComponent = isComponent, Next = next,
                    FullTypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                });
            }

            foreach ((string? code, string? message, Location? location) in problems) Error(code, message, location);

            Location where = method.Identifier.GetLocation();
            if (triggers.Count == 0 && problems.All(p => p.Code != Codes.InvalidTrigger))
                Error(Codes.NoTrigger,
                    "This reaction has no trigger, so it could never run. Add a parameter named after the variable it should run on, e.g. 'Written<float> DeltaTime' to run every frame, or 'int Score' to run when Score changes.",
                    where);
            if (triggers.Count > 1)
                Error(Codes.MixedTriggers, $"A reaction has exactly one trigger, but this one has {triggers.Count} ({string.Join(", ", triggers.Select(t => t.Variable))}). Define a variable that combines them, e.g. 'bool Ready => {string.Join(" && ", triggers.Select(t => t.Variable))};', and react to that.", where);
            int componentTriggers = triggers.Count(t => t.IsComponent);
            if (componentTriggers > 0 && !hasEntity)
                Error(Codes.InvalidFunction, "This reaction triggers on a per-entity variable, so it runs once per entity: add an 'Entity e' parameter to know which one.", where);
            if (hasEntity && componentTriggers == 0 && iteration.Count == 0)
                Error(Codes.InvalidFunction, "This reaction has an Entity parameter but nothing to run per entity for: trigger on a per-entity variable, or add ref/in component parameters.", where);

            ReactionKey? key = triggers.Count == 1
                ? new ReactionKey(triggers[0].Variable, triggers[0].Mode, triggers[0].Next,
                    iteration.Select(p => p.Component).Distinct().Order(StringComparer.Ordinal).ToList(), hasEntity, triggers[0].Form == TriggerForm.Rising)
                : null;
            // A reaction is named by what it does (D101); one declared 'void On(...)' has no name and goes by its key.
            bool named = !Mangler.IsMangled(symbol.Name);
            string id = named ? symbol.Name : key?.Id ?? fragment;
            if (_listeners.ContainsKey(id)) id = $"{id} ({fragment})"; // a duplicate key: reported by CheckKeys
            ListenerDecl reaction = new ListenerDecl
            {
                Name = id, MethodName = symbol.Name, Key = key,
                Kind = iteration.Count > 0 || componentTriggers > 0 ? ListenerKind.PerEntity : ListenerKind.Global,
                Fragment = fragment, Symbol = symbol, Syntax = method,
                Triggers = triggers, Params = iteration, Slots = slots, HasEntityParam = hasEntity,
            };
            _listeners[id] = reaction;
            _reactionOfFragment[fragment] = reaction;
            _symbols.Listeners.Add(symbol.Name);
            _fragmentKinds[fragment] = NodeKinds.Reaction;
            if (named) _expectedNames[fragment] = symbol.Name;
            else if (key is not null) _expectedNames[fragment] = key.Id;
        }

        private void DeclareHelper(string fragment, string name, IMethodSymbol symbol)
        {
            _helpers[name] = new HelperDecl { Name = name, Fragment = fragment, Symbol = symbol };
            _symbols.Helpers.Add(name);
            _fragmentKinds[fragment] = "helper";
            _expectedNames[fragment] = name;
        }

        // ------------------------------------------------------------------ validation

        /// <summary>Second pass: extract reads, writes (set or add) and triggers, and enforce purity and initializer rules.</summary>
        private void Validate(string fragment, MemberDeclarationSyntax member)
        {
            SemanticModel model = Model(fragment);
            if (_partOfFragment.TryGetValue(fragment, out DefinitionPart? part))
            {
                ValidateDefinitionPart(fragment, part, model);
                return;
            }
            switch (member)
            {
                case FieldDeclarationSyntax field when field.Declaration.Variables[0].Initializer is { } init
                                                       && _symbols.Variables.ContainsKey(field.Declaration.Variables[0].Identifier.Text):
                {
                        string name = field.Declaration.Variables[0].Identifier.Text;
                    if (model.GetOperation(init) is not { } op) return;
                        BodyFacts facts = AccessCollector.Collect(op, _symbols);
                    ReportUseErrors(facts);
                    foreach (Access? a in facts.Accesses.DistinctBy(a => a.Variable))
                        Error(Codes.InvalidInitializer, $"The initializer of '{name}' reads '{a.Variable}'. Initial values must not depend on other variables; define the variable instead ('{field.Declaration.Type} {name} => ...;') or set it in a reaction.", a.Location);
                    return;
                }

                case MethodDeclarationSyntax method:
                {
                    if (model.GetOperation(method) is not { } op) return;
                    _reactionOfFragment.TryGetValue(fragment, out ListenerDecl? function);
                        BodyFacts facts = AccessCollector.Collect(op, _symbols, function);
                    ReportUseErrors(facts);
                    foreach (NamedUse l in facts.ListenerCalls)
                        Error(Codes.ListenerCalled, "A reaction cannot be called: it runs when its trigger fires. Move shared logic into a helper.", l.Location);

                    if (function is not null) ValidateFunction(function, facts);
                    else if (_helpers.TryGetValue(method.Identifier.Text, out HelperDecl? helper))
                    {
                        foreach (Access? a in facts.Accesses.DistinctBy(a => a.Variable))
                        {
                            Error(Codes.ImpureHelper,
                                $"Helper '{helper.Name}' {(a.Kind == AccessKind.Write ? "writes" : "reads")} '{a.Variable}'. Helpers must be pure so every read and write is visible on a reaction or definition; pass the value in as a parameter{(a.Kind == AccessKind.Write ? " and return the result" : "")} instead.",
                                a.Location);
                        }
                        foreach (NamedUse call in facts.EntityCalls)
                            Error(Codes.ImpureHelper, $"Helper '{helper.Name}' calls {call.Name}. Helpers must be pure; spawn and destroy entities in a reaction.", call.Location);
                        foreach (NamedUse h in facts.HelperCalls)
                        {
                            helper.Calls.Add(h.Name);
                            if (Site(h.Location, false) is { } site) helper.Sites.Add(new(h.Name, EdgeKinds.Call, site));
                        }
                    }
                    return;
                }
            }
        }

        /// <summary>A definition part may only read (REACTIONS_SPEC 3.2): no writes, spawns or destroys.</summary>
        private void ValidateDefinitionPart(string fragment, DefinitionPart part, SemanticModel model)
        {
            IOperation? op = part.Syntax switch
            {
                PropertyDeclarationSyntax { ExpressionBody: { } body } => model.GetOperation(body.Expression),
                PropertyDeclarationSyntax p => p.AccessorList?.Accessors.FirstOrDefault() is { } get
                    ? (IOperation?)(get.Body is not null ? model.GetOperation(get.Body) : get.ExpressionBody is not null ? model.GetOperation(get.ExpressionBody.Expression) : null)
                    : null,
                MethodDeclarationSyntax m => model.GetOperation(m),
                _ => null,
            };
            DefinitionDecl definition = _definitions[DeclaredName(fragment, part.Syntax)];
            foreach (ListenerParam p in part.Params)
            {
                part.Reads.Add(p.Component);
                definition.Reads.Add(p.Component);
                IParameterSymbol parameter = ((IMethodSymbol)part.Symbol).Parameters.First(s => s.Name == p.Component);
                if (Site(parameter.Locations.FirstOrDefault(), false) is { } site) part.Sites.Add(new(p.Component, EdgeKinds.Defines, site));
            }
            if (op is null) return;
            BodyFacts facts = AccessCollector.Collect(op, _symbols);
            ReportUseErrors(facts);
            foreach (Access a in facts.Accesses)
            {
                if (a.Kind == AccessKind.Write)
                {
                    Error(Codes.ImpureDefinition, $"The definition of '{definition.Variable}' writes '{a.Variable}'. A definition only computes its value from what it reads; write variables in a reaction.", a.Location);
                    continue;
                }
                if (a.Variable == definition.Variable)
                {
                    Error(Codes.DefinitionLoop, $"The definition of '{definition.Variable}' reads '{definition.Variable}' itself. A value that depends on its own past belongs in state, updated by a reaction.", a.Location);
                    continue;
                }
                part.Reads.Add(a.Variable);
                definition.Reads.Add(a.Variable);
                if (Site(a.Location, false) is { } site) part.Sites.Add(new(a.Variable, EdgeKinds.Defines, site));
            }
            foreach (NamedUse call in facts.EntityCalls)
                Error(Codes.ImpureDefinition, $"The definition of '{definition.Variable}' calls {call.Name}. A definition only computes a value; spawn and destroy entities in a reaction.", call.Location);
            foreach (NamedUse l in facts.ListenerCalls)
                Error(Codes.ListenerCalled, "A reaction cannot be called: it runs when its trigger fires.", l.Location);
            foreach (NamedUse h in facts.HelperCalls)
            {
                part.Calls.Add(h.Name);
                if (Site(h.Location, false) is { } site) part.Sites.Add(new(h.Name, EdgeKinds.Call, site));
            }
        }

        private void ValidateFunction(ListenerDecl function, BodyFacts facts)
        {
            Dictionary<string, bool> adds = new Dictionary<string, bool>(StringComparer.Ordinal); // variable → every write so far adds
            foreach (Access a in facts.Accesses)
            {
                if (a.Kind == AccessKind.Read)
                {
                    function.Reads.Add(a.Variable);
                    if (Site(a.Location, false) is { } read) function.Sites.Add(new(a.Variable, EdgeKinds.Read, read));
                    continue;
                }
                if (_symbols.Variables.TryGetValue(a.Variable, out VariableDecl? written) && written.IsDefined)
                {
                    Error(Codes.DefinedVariableWritten, $"'{a.Variable}' is defined{(written.Definition!.Additive ? " in parts" : "")}, so it cannot be written: its value always follows its definition. {(a.Variable == BuiltinNames.Screen ? "To draw, add a part: 'DrawList Screen => ...;' or 'DrawList Screen(in Vector2 Position) => ...;'." : "Write the variables it is defined from, or make it state.")}", a.Location);
                    continue;
                }
                function.Writes.Add(a.Variable);
                // Writes that only initialize a just-spawned entity trigger nothing and do not decide how the reaction merges.
                adds[a.Variable] = adds.GetValueOrDefault(a.Variable, true) && (a.Add || a.SpawnInit);
                if (Site(a.Location, a.SpawnInit) is { } write)
                    function.Sites.Add(new(a.Variable, a.SpawnInit ? EdgeKinds.SpawnInit : EdgeKinds.Write, write, a.Add ? "add" : "set"));
            }
            foreach (IGrouping<string, Access> group in facts.Accesses.Where(a => a.Kind == AccessKind.Write && function.Writes.Contains(a.Variable)).GroupBy(a => a.Variable))
                if (group.All(a => a.SpawnInit)) function.SpawnInitWrites.Add(group.Key);
            // In a reaction that sets the variable, `X += a` is `X = X + a`: it reads X too.
            foreach (Access? a in facts.Accesses.Where(a => a.Kind == AccessKind.Write && a.Add && adds.TryGetValue(a.Variable, out bool add) && !add))
            {
                function.Reads.Add(a.Variable);
                if (Site(a.Location, false) is { } read) function.Sites.Add(new(a.Variable, EdgeKinds.Read, read));
            }

            // Triggers, and per-entity parameters: the variable is read (and for ref, written) where the parameter is declared.
            IMethodSymbol symbol = function.Symbol;
            foreach (TriggerDecl t in function.Triggers)
                if (Site(symbol.Parameters.First(s => s.Name == t.Variable).Locations.FirstOrDefault(), false) is { } trigger)
                    function.Sites.Add(new(t.Variable, t.Next ? EdgeKinds.Next : EdgeKinds.Trigger, trigger, t.Mode == TriggerMode.OnSet ? "write" : "change"));
            foreach (ListenerParam p in function.Params)
            {
                function.Reads.Add(p.Component);
                IParameterSymbol parameter = symbol.Parameters.First(s => s.Name == p.Component);
                SourceLocation? declared = Site(parameter.Locations.FirstOrDefault(), false);
                if (declared is not null) function.Sites.Add(new(p.Component, EdgeKinds.Read, declared));
                if (!p.IsRef || _symbols.Variables[p.Component].IsDefined) continue;
                function.Writes.Add(p.Component);
                // A ref parameter is written back for every entity; its writes add only if every assignment adds and the
                // type can subtract (the runtime adds the difference the reaction made).
                if (!adds.ContainsKey(p.Component)) adds[p.Component] = false;
                if (adds[p.Component] && !CanSubtract(parameter.Type)) adds[p.Component] = false;
                if (declared is not null && !function.Sites.Any(s => s.Target == p.Component && s.Kind == EdgeKinds.Write))
                    function.Sites.Add(new(p.Component, EdgeKinds.Write, declared, "set"));
            }
            function.SpawnInitWrites.ExceptWith(function.Params.Where(p => p.IsRef).Select(p => p.Component));
            foreach ((string? variable, bool add) in adds) function.WriteKinds[variable] = add ? WriteKind.Add : WriteKind.Set;

            foreach (NamedUse h in facts.HelperCalls)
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
            foreach (UseError e in facts.Errors) _diags.Add(At(e.Severity, e.Code, e.Message, e.Location));
        }

        // ------------------------------------------------------------------ keys, conflicts, file names

        /// <summary>One block per key (REACTIONS_SPEC 4.2).</summary>
        private void CheckKeys()
        {
            foreach (IGrouping<string, ListenerDecl>? group in _reactionOfFragment.Values.Where(r => r.Key is not null).GroupBy(r => r.Key!.Id).Where(g => g.Count() > 1))
            {
                string files = string.Join(", ", group.Select(r => r.Fragment + ".cs").Order(StringComparer.Ordinal));
                foreach (ListenerDecl? r in group)
                    Error(Codes.DuplicateKey,
                        $"More than one reaction runs {r.Key!.Label()} ({files}). All the code that runs under the same circumstances lives in one block: merge them.",
                        r.Syntax.Identifier.GetLocation());
            }
        }

        /// <summary>
        /// Two reactions setting a variable whose settled value matters (a change trigger, a definition or a read) is a
        /// warning (REACTIONS_SPEC 5.2): if both run in one instant, the last in schedule order wins.
        /// </summary>
        /// <summary>An [Input] belongs to the host: the program reads it and triggers on it, and never writes it.</summary>
        private void CheckInputs()
        {
            foreach (ListenerDecl? f in _listeners.Values.OrderBy(f => f.Name, StringComparer.Ordinal))
                foreach (string? w in f.Writes.Order(StringComparer.Ordinal))
                    if (_symbols.Variables.TryGetValue(w, out VariableDecl? v) && v.Kind != VariableKind.Builtin && v.World == WorldRole.Input)
                        Error(Codes.InputWritten, $"'{w}' is an [Input]: the host writes it, so '{f.Label ?? f.Name}' cannot. Keep what the program derives from it in a variable of its own.", f.Fragment);
            foreach (VariableDecl? v in _symbols.Variables.Values.Where(v => v.World == WorldRole.Input && v.IsDefined && v.Kind != VariableKind.Builtin))
                Error(Codes.InputWritten, $"'{v.Name}' is defined, so it cannot be an [Input]: an input is state the host writes.", v.Fragment);
            foreach (VariableDecl? v in _symbols.Variables.Values.Where(v => v.Watch && (v.PerEntity || v.ValueType?.SpecialType != SpecialType.System_Boolean)))
                Error(Codes.InvalidWatch, $"'{v.Name}' is a [Watch], so it must be one bool (true pauses the program), e.g. '[Watch] bool {v.Name} => Score > 100;'.", v.Fragment);
            foreach (VariableDecl? v in _symbols.Variables.Values.Where(v => v.View && (v.PerEntity || v.ValueType?.SpecialType != SpecialType.System_String)))
                Error(Codes.InvalidView, $"'{v.Name}' is a [View], so it must be one string of SVG markup ('<svg viewBox=...>...</svg>') for the editor to draw.", v.Fragment);
        }

        /// <summary>
        /// Two reactions that each rise (and only rise) on a definition of the form <c>V == constant</c>, for the same V and different
        /// constants: they can never run in the same instant.
        /// </summary>
        private bool Exclusive(ListenerDecl f, ListenerDecl g)
        {
            if (f.Triggers is not [{ Form: TriggerForm.Rising, Next: false } tf] || g.Triggers is not [{ Form: TriggerForm.Rising, Next: false } tg]) return false;
            return EqualityOf(tf.Variable) is { } a && EqualityOf(tg.Variable) is { } b && a.Variable == b.Variable && a.Constant != b.Constant;
        }

        /// <summary>A global definition whose whole body is <c>V == constant</c> (either way round): (V, the constant's text).</summary>
        private (string Variable, string Constant)? EqualityOf(string defined)
        {
            if (!_definitions.TryGetValue(defined, out DefinitionDecl? d) || d.PerEntity || d.Parts is not [var part]) return null;
            ExpressionSyntax? body = part.Syntax switch
            {
                PropertyDeclarationSyntax { ExpressionBody: { } e } => e.Expression,
                _ => null,
            };
            if (body is not BinaryExpressionSyntax { RawKind: (int)SyntaxKind.EqualsExpression } eq) return null;
            (string? name, string? constant) = (eq.Left, eq.Right) switch
            {
                (IdentifierNameSyntax n, LiteralExpressionSyntax c) => (n.Identifier.Text, c.Token.ValueText),
                (LiteralExpressionSyntax c, IdentifierNameSyntax n) => (n.Identifier.Text, c.Token.ValueText),
                _ => (null, null),
            };
            return name is null ? null : (name, constant!);
        }

        private void CheckSetConflicts()
        {
            List<ListenerDecl> functions = _listeners.Values.ToList();
            IOrderedEnumerable<string> written = functions.SelectMany(f => f.Writes).Distinct(StringComparer.Ordinal).OrderBy(v => v, StringComparer.Ordinal);
            // One warning per set of reactions that can clash, naming every variable they all set (not one per variable).
            SortedDictionary<string, (List<ListenerDecl> Setters, List<string> Variables)> groups = new SortedDictionary<string, (List<ListenerDecl> Setters, List<string> Variables)>(StringComparer.Ordinal);
            foreach (string? variable in written)
            {
                List<ListenerDecl> setters = functions.Where(f => f.OrdersWrite(variable) && f.KindOfWrite(variable) == WriteKind.Set)
                    .OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
                if (setters.Count < 2) continue;
                // Reactions that rise on different values of one variable (Rising A, A => Phase == 1; Rising B, B => Phase == 2) never
                // run in the same instant: only the setters that can meet another are a conflict.
                setters = setters.Where(f => setters.Any(g => g != f && !Exclusive(f, g))).ToList();
                if (setters.Count < 2) continue;
                bool cared = functions.Any(f => f.Reads.Contains(variable) || f.Triggers.Any(t => t.Variable == variable && t.Mode == TriggerMode.OnChange)) ||
                            _definitions.Values.Any(d => d.Reads.Contains(variable));
                if (!cared) continue;
                _conflicts.Add(variable);
                string signature = string.Join("|", setters.Select(s => s.Name));
                if (!groups.TryGetValue(signature, out (List<ListenerDecl> Setters, List<string> Variables) group)) groups[signature] = group = (setters, []);
                group.Variables.Add(variable);
            }
            foreach ((List<ListenerDecl>? setters, List<string>? variables) in groups.Values)
            {
                string? fragment = _symbols.Variables.TryGetValue(variables[0], out VariableDecl? decl) ? decl.Fragment : null;
                string names = string.Join(", ", setters.Select(s => s.Key?.Label() ?? s.Name));
                string what = variables.Count == 1 ? $"'{variables[0]}' is" : $"{string.Join(", ", variables.Take(variables.Count - 1).Select(v => $"'{v}'"))} and '{variables[^1]}' are each";
                _diags.Add(new RippleDiagnostic(Severity.Warning, Codes.SetConflict,
                    $"{what} set by more than one reaction ({names}). If they run in the same instant, the last in schedule order wins and the others are lost (a set conflict). Use += or -= if the writes should combine.",
                    fragment));
            }
        }

        /// <summary>Each fragment is named after what it declares (REACTIONS_SPEC 10).</summary>
        private void CheckFragmentNames()
        {
            foreach ((string? fragment, string? expected) in _expectedNames)
            {
                if (expected == fragment) continue;
                string what = _reactionOfFragment.ContainsKey(fragment) ? "A reaction's file is named after its key"
                    : _partOfFragment.ContainsKey(fragment) ? "A definition's file is named after the variable it defines (and a part's, its entity set)"
                    : "A file is named after its declaration";
                Error(Codes.FileNameMismatch, $"{what}: '{fragment}.cs' should be '{expected}.cs'.", fragment);
            }
        }

        // ------------------------------------------------------------------ graph

        private ProgramGraph BuildGraph()
        {
            List<ListenerDecl> reactions = _listeners.Values.ToList();
            List<DefinitionDecl> definitions = _definitions.Values.ToList();
            Schedule.Result schedule = Schedule.Compute(Schedule.Items(reactions, definitions));
            ReportLoops(schedule.Loops);

            // Built-in variables appear when used.
            HashSet<string> used = reactions.SelectMany(f => f.Reads.Concat(f.Writes).Concat(f.Triggers.Select(t => t.Variable)))
                .Concat(definitions.SelectMany(d => d.Reads)).ToHashSet(StringComparer.Ordinal);
            foreach ((string? name, string _) in BuiltinNames.Variables)
            {
                if (!used.Contains(name)) continue;
                _symbols.Variables.TryAdd(name, BuiltinVariable(name, BuiltinNames.Inputs.ContainsKey(name) ? WorldRole.Input : WorldRole.Output));
            }

            HashSet<string> tags = TagComponents();
            foreach (ListenerDecl? r in reactions) r.Label = r.Key?.Label(tags.Contains) ?? r.Name;

            List<GraphNode> nodes = new List<GraphNode>();
            foreach (VariableDecl? v in _symbols.Variables.Values.OrderBy(v => v.Name, StringComparer.Ordinal))
            {
                string? world = v.World switch { WorldRole.Input => "input", WorldRole.Output => "output", _ => null };
                nodes.Add(new GraphNode(v.Name, NodeKinds.Variable, v.TypeName, v.Fragment ?? v.Definition?.Fragment,
                    PerEntity: v.PerEntity ? true : null, World: world, Defined: v.IsDefined ? true : null,
                    Conflict: _conflicts.Contains(v.Name) ? true : null, Watch: v.Watch ? true : null, View: v.View ? true : null));
            }

            List<GraphEdge> edges = new List<GraphEdge>();
            foreach (DefinitionDecl? d in definitions.OrderBy(d => d.Variable, StringComparer.Ordinal))
            {
                List<EdgeSite> sites = d.Parts.SelectMany(p => p.Sites).ToList();
                foreach (string? r in d.Reads.Where(_symbols.Variables.ContainsKey))
                    edges.Add(new(r, d.Variable, EdgeKinds.Defines, Locations: Locations(sites, r, EdgeKinds.Defines)));
            }
            foreach (ListenerDecl? f in reactions.OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                nodes.Add(new GraphNode(f.Name, NodeKinds.Reaction, Fragment: f.Fragment, PerEntity: f.Kind == ListenerKind.PerEntity ? true : null, Label: f.Label, Key: f.Key?.Id));
                foreach (TriggerDecl? t in f.Triggers.Where(t => _symbols.Variables.ContainsKey(t.Variable)))
                {
                    string kind = t.Next ? EdgeKinds.Next : EdgeKinds.Trigger;
                    edges.Add(new(t.Variable, f.Name, kind, t.Mode == TriggerMode.OnSet ? "write" : "change", Locations(f.Sites, t.Variable, kind)));
                }
                foreach (string? r in f.Reads.Where(r => _symbols.Variables.ContainsKey(r)))
                    edges.Add(new(r, f.Name, EdgeKinds.Read, Locations: Locations(f.Sites, r, EdgeKinds.Read)));
                foreach (string? w in f.Writes.Where(w => _symbols.Variables.ContainsKey(w)))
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
                Order = schedule.Order,
                Loops = schedule.Loops,
                Groups = Groups(tags),
                Diagnostics = [],
                Fragments = _fragmentKinds.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => new FragmentInfo(k.Key, k.Value)).ToList(),
            };
        }

        /// <summary>Loops are errors (REACTIONS_SPEC 6.3): through a reaction, break one link with Next; through definitions only, restructure.</summary>
        private void ReportLoops(IReadOnlyList<GraphLoop> loops)
        {
            foreach (GraphLoop loop in loops)
            {
                string description = Schedule.Describe(loop, id => _listeners.TryGetValue(id, out ListenerDecl? r) ? $"'{r.Key?.Label() ?? id}'" : id, _definitions.ContainsKey);
                List<string> items = loop.Path.Where((_, i) => i % 2 == 0).ToList();
                string? fragment = items.Select(id => _listeners.TryGetValue(id, out ListenerDecl? r) ? r.Fragment : _definitions.TryGetValue(id, out DefinitionDecl? d) ? d.Fragment : null).OfType<string>().Order(StringComparer.Ordinal).FirstOrDefault();
                if (loop.Links.Count == 0)
                    Error(Codes.DefinitionLoop, $"Definitions loop: {description}. A value cannot be defined from itself; a loop through time must go through state and a reaction.", fragment);
                else
                    Error(Codes.TriggerLoop,
                        $"Trigger loop: {description}. Choose which link waits a frame by writing Next<…> on its trigger: {string.Join(", or ", loop.Links.Select(l => $"'{_listeners[l.Reaction].Key?.Label() ?? l.Reaction}' on {l.Variable}"))}.",
                        fragment);
            }
        }

        /// <summary>
        /// Components used as a tag or kind (REACTIONS_SPEC 8.4): a <c>bool</c> component, or one of an enum type that is
        /// only ever given to entities when they are spawned.
        /// </summary>
        private HashSet<string> TagComponents()
        {
            HashSet<string> tags = new HashSet<string>(StringComparer.Ordinal);
            foreach (VariableDecl? v in _symbols.Variables.Values.Where(v => v.Kind == VariableKind.Component && !v.IsDefined))
            {
                bool spawnOnly = !_listeners.Values.Any(r => r.Writes.Contains(v.Name) && !r.SpawnInitWrites.Contains(v.Name));
                if (v.ValueType?.SpecialType == SpecialType.System_Boolean || (v.ValueType?.TypeKind == TypeKind.Enum && spawnOnly))
                    tags.Add(v.Name);
            }
            return tags;
        }

        private List<GraphGroup> Groups(HashSet<string> tags)
        {
            List<GraphGroup> groups = new List<GraphGroup>();
            foreach (string? tag in tags.Order(StringComparer.Ordinal))
            {
                // What derives from the tag: the tag, and definitions that read it (directly or through other definitions).
                HashSet<string> derived = new HashSet<string>([tag], StringComparer.Ordinal);
                for (bool grew = true; grew;)
                {
                    grew = false;
                    foreach (DefinitionDecl d in _definitions.Values)
                        if (d.Variable != BuiltinNames.Screen && !derived.Contains(d.Variable) && d.Reads.Overlaps(derived))
                            grew = derived.Add(d.Variable);
                }
                SortedSet<string> members = new SortedSet<string>(StringComparer.Ordinal);
                foreach (ListenerDecl r in _listeners.Values)
                    if (r.Params.Any(p => derived.Contains(p.Component)) || r.Triggers.Any(t => derived.Contains(t.Variable)) ||
                        r.SpawnInitWrites.Contains(tag) || r.Reads.Overlaps(derived))
                        members.Add(r.Name);
                foreach (string? d in derived.Where(v => v != tag)) members.Add(d);
                if (members.Count > 0) groups.Add(new GraphGroup(tag, members.ToList()));
            }
            return groups;
        }

        private static IReadOnlyList<SourceLocation> Locations(List<EdgeSite> sites, string target, string kind) =>
            sites.Where(s => s.Target == target && s.Kind == kind).Select(s => s.Location)
                .DistinctBy(l => (l.Fragment, l.Line, l.Column))
                .OrderBy(l => l.Fragment, StringComparer.Ordinal).ThenBy(l => l.Line).ThenBy(l => l.Column)
                .ToList();

        // ------------------------------------------------------------------ disallowed APIs (rule data in ApiRules)

        private void ScanApis(string fragment, MemberDeclarationSyntax member)
        {
            SemanticModel model = Model(fragment);
            HashSet<string> reported = new HashSet<string>(StringComparer.Ordinal);
            foreach (SyntaxNode node in member.DescendantNodesAndSelf())
            {
                if (node is SimpleNameSyntax simple && simple.Identifier.Text.StartsWith("__", StringComparison.Ordinal))
                {
                    Error(Codes.ReservedName, $"Names starting with '__' are reserved for generated code ('{simple.Identifier.Text}').", simple.GetLocation());
                    continue;
                }
                if (node is not (SimpleNameSyntax or PredefinedTypeSyntax)) continue;
                SymbolInfo info = model.GetSymbolInfo(node);
                ISymbol? symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
                if (symbol is null) continue;
                // Namespaces are judged by the names in them, as before, so a 'System.IO' prefix alone is not reported twice.
                string? banned = symbol is INamespaceSymbol ? null : ApiRules.BannedReason(symbol);
                if (banned is not null && reported.Add(banned))
                    Error(Codes.DisallowedApi, banned, node.GetLocation());
            }
        }

        // ------------------------------------------------------------------ hash-ordered iteration (RP024, rule data in HashOrder)

        /// <summary>RP047: Ripple code names its types; every <c>var</c> is an error that says which type to write.</summary>
        private void ScanImplicitTypes(string fragment, MemberDeclarationSyntax member)
        {
            if (_broken.Contains(fragment)) return;
            SyntaxTree tree = _trees[fragment];
            foreach (ExplicitTypes.Site site in ExplicitTypes.Find(member, Model(fragment)))
            {
                string message = site.Replacement is { } r
                    ? $"Write the type instead of 'var': '{r}'."
                    : "Write the type instead of 'var' (an anonymous type can't be named: declare a record for it).";
                Error(Codes.ImplicitType, message, Location.Create(tree, site.Keyword));
            }
        }

        private void ScanIterationOrder(string fragment, MemberDeclarationSyntax member)
        {
            SemanticModel model = Model(fragment);
            foreach (SyntaxNode node in member.DescendantNodes())
            {
                ExpressionSyntax? source = node switch
                {
                    CommonForEachStatementSyntax loop => loop.Expression,
                    InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } => access.Expression,
                    _ => null,
                };
                if (source is null || HashOrder.Iterated(HashOrder.Describe(model, source)) is not { } iteration) continue;
                // A call iterates only if it is an order-sensitive extension method (looked up last: most calls are not on these collections).
                if (node is InvocationExpressionSyntax call && (model.GetSymbolInfo(call).Symbol is not IMethodSymbol method || !HashOrder.IsOrderSensitive(method))) continue;
                if (HashOrder.WhyUnstable(iteration.Key) is not { } reason) continue;
                string key = iteration.Key.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
                _diags.Add(At(Severity.Warning, Codes.UnstableOrder,
                    $"'{source}' is a {iteration.Collection}<{key}{(iteration.Collection == "ImmutableDictionary" ? ", ..." : "")}>, which is visited in hash order, and {reason}, so the order (and anything that depends on it) can differ between runs. Use {iteration.Sorted} instead.",
                    source.GetLocation()));
            }
        }

        /// <summary>The fragment, line, column and trimmed source line of a location inside a fragment.</summary>
        private SourceLocation? Site(Location? location, bool spawnInit)
        {
            if (location?.SourceTree is not { } tree || !_fragmentOfTree.TryGetValue(tree, out string? fragment)) return null;
            LinePosition mapped = location.GetMappedLineSpan().StartLinePosition;
            int raw = location.GetLineSpan().StartLinePosition.Line;
            string text = _mangler.Unmangle(tree.GetText().Lines[raw].ToString().Trim());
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
            if (location?.SourceTree is { } tree && _fragmentOfTree.TryGetValue(tree, out string? fragment))
            {
                FileLinePositionSpan span = location.GetMappedLineSpan();
                return new RippleDiagnostic(severity, code, message, fragment, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1,
                    span.EndLinePosition.Line + 1, span.EndLinePosition.Character + 1);
            }
            return new RippleDiagnostic(severity, code, message);
        }
    }
}
