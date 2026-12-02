using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Compiler;

public sealed record CompileResult(CompiledProgram? Program, ProgramAnalysis Analysis, IReadOnlyList<RippleDiagnostic> Diagnostics)
{
    public bool Success => Program is not null;
}

/// <summary>
/// Turns an analyzed program into a loaded assembly: rewrites variables to go through the host's
/// state store, generates the glue code (binding and per-entity dispatchers), compiles in memory,
/// and loads the result into a collectible <see cref="AssemblyLoadContext"/> (section 5.6).
/// </summary>
public static class ProgramCompiler
{
    private static int _counter;

    public static CompileResult Compile(ProgramSource source) => Compile(Analyzer.Analyze(source));

    public static CompileResult Compile(ProgramAnalysis analysis)
    {
        if (analysis.HasErrors) return new CompileResult(null, analysis, analysis.Diagnostics);

        var trees = new List<SyntaxTree> { analysis.PreludeTree };
        var fragmentOfTree = new Dictionary<SyntaxTree, string>();
        foreach (var (name, tree) in analysis.Trees)
        {
            var model = analysis.Compilation.GetSemanticModel(tree);
            var root = new VariableRewriter(model, analysis).Visit(tree.GetRoot());
            var helpers = analysis.Helpers.Values.Where(h => h.Fragment == name).Select(h => h.Symbol.Name).ToHashSet(StringComparer.Ordinal);
            if (helpers.Count > 0) root = new CallTraceRewriter(helpers).Visit(root);
            var rewritten = tree.WithRootAndOptions(root, tree.Options);
            trees.Add(rewritten);
            fragmentOfTree[rewritten] = name;
        }

        var glue = GlueGenerator.Generate(analysis);
        var glueTree = CSharpSyntaxTree.ParseText(glue, RoslynSetup.ParseOptions, path: "<generated>", encoding: Encoding.UTF8);
        trees.Add(glueTree);

        var id = Interlocked.Increment(ref _counter);
        var compilation = CSharpCompilation.Create($"RippleProgram{id}", trees, RoslynSetup.References, RoslynSetup.CompilationOptions);

        using var pe = new MemoryStream();
        using var pdb = new MemoryStream();
        var emit = compilation.Emit(pe, pdb);
        if (!emit.Success)
        {
            var diags = analysis.Diagnostics.ToList();
            foreach (var d in emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error))
            {
                var fragment = d.Location.SourceTree is { } t && fragmentOfTree.TryGetValue(t, out var f) ? f : null;
                var line = d.Location.GetMappedLineSpan().StartLinePosition;
                var where = fragment is null ? $" (in generated code: {GeneratedLine(glue, line.Line)})" : "";
                diags.Add(new RippleDiagnostic(Severity.Error, Codes.CompileError, $"{d.Id}: {d.GetMessage()}{where}", fragment,
                    fragment is null ? 0 : line.Line + 1, fragment is null ? 0 : line.Character + 1));
            }
            return new CompileResult(null, analysis, diags);
        }

        pe.Position = 0;
        pdb.Position = 0;
        var context = new ProgramLoadContext($"ripple-{id}");
        var assembly = context.LoadFromStream(pe, pdb);
        var type = assembly.GetType("RippleProgram") ?? throw new InvalidOperationException("Compiled assembly has no RippleProgram type.");
        return new CompileResult(new CompiledProgram(id, analysis, context, assembly, type, glue), analysis, analysis.Diagnostics);
    }

    private static string GeneratedLine(string source, int line)
    {
        var lines = source.Split('\n');
        return line >= 0 && line < lines.Length ? lines[line].Trim() : "?";
    }
}

/// <summary>A compiled, loaded program. Dispose to unload its assembly.</summary>
public sealed class CompiledProgram : IDisposable
{
    private ProgramLoadContext? _context;

    /// <summary>Unique among the programs compiled in this process: history snapshots name the program their values belong to.</summary>
    public int Id { get; }

    public ProgramAnalysis Analysis { get; }
    public Assembly Assembly { get; }
    public Type ProgramType { get; }

    /// <summary>The generated glue source, for debugging.</summary>
    public string GeneratedSource { get; }

    internal CompiledProgram(int id, ProgramAnalysis analysis, ProgramLoadContext context, Assembly assembly, Type programType, string generatedSource)
    {
        Id = id;
        Analysis = analysis;
        _context = context;
        Assembly = assembly;
        ProgramType = programType;
        GeneratedSource = generatedSource;
    }

    public ProgramBase CreateInstance() => (ProgramBase)Activator.CreateInstance(ProgramType)!;

    /// <summary>Resolves a type declared by the program (records, enums) by its simple name.</summary>
    public Type? FindType(string name) => ProgramType.GetNestedType(name, BindingFlags.Public | BindingFlags.NonPublic);

    public void Dispose()
    {
        _context?.Unload();
        _context = null;
    }
}

/// <summary>
/// Collectible context. Ripple.Builtins resolves to the very assembly the host loaded (so ProgramBase is one type), and its
/// neighbours resolve through the host's own context; the framework resolves from the default context. This is what lets
/// a host that loads Ripple into a plugin context of its own (Godot does) run programs.
/// </summary>
internal sealed class ProgramLoadContext(string name) : AssemblyLoadContext(name, isCollectible: true)
{
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        var builtins = typeof(ProgramBase).Assembly;
        if (AssemblyName.ReferenceMatchesDefinition(assemblyName, builtins.GetName())) return builtins;
        var host = GetLoadContext(builtins);
        if (host is null || host == Default) return null;
        try { return host.LoadFromAssemblyName(assemblyName); }
        catch (Exception e) when (e is FileNotFoundException or FileLoadException or BadImageFormatException) { return null; }
    }
}
