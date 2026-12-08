using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ripple.Compiler;
using Ripple.Core;

namespace Ripple.Tests;

/// <summary>Builds small in-memory Ripple programs for tests. Fragment names are inferred from the declarations.</summary>
public static class Fixture
{
    /// <summary>
    /// A program from fragment texts, each named as the analyzer expects (REACTIONS_SPEC 10): a reaction after its key, a
    /// definition part after its variable and entity set, anything else after its declaration.
    /// </summary>
    public static ProgramSource Source(params string[] fragments)
    {
        List<string> names = new List<string>();
        foreach (string f in fragments)
        {
            string name = NameOf(f);
            while (names.Contains(name)) name += "_";
            names.Add(name);
        }
        ProgramAnalysis first = Analyzer.Analyze(ProgramSource.FromFragments(names.Zip(fragments, KeyValuePair.Create)));
        List<string> renamed = new List<string>();
        foreach (string name in names)
        {
            string expected = first.ExpectedFragmentNames.GetValueOrDefault(name, name);
            renamed.Add(renamed.Contains(expected) || names.Contains(expected) && expected != name ? name : expected);
        }
        return ProgramSource.FromFragments(renamed.Zip(fragments, KeyValuePair.Create));
    }

    public static ProgramAnalysis Analyze(params string[] fragments) => Analyzer.Analyze(Source(fragments));

    public static string NameOf(string fragment)
    {
        Microsoft.CodeAnalysis.SyntaxTree tree = CSharpSyntaxTree.ParseText(Analyzer.WrapperPrefix + fragment + Analyzer.WrapperSuffix);
        ClassDeclarationSyntax wrapper = tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().First();
        return wrapper.Members.FirstOrDefault() switch
        {
            FieldDeclarationSyntax f => f.Declaration.Variables[0].Identifier.Text,
            MethodDeclarationSyntax m => m.Identifier.Text,
            BaseTypeDeclarationSyntax t => t.Identifier.Text,
            PropertyDeclarationSyntax p => p.Identifier.Text,
            _ => "Fragment" + Math.Abs(fragment.GetHashCode()),
        };
    }

    public static IEnumerable<string> Codes(this ProgramAnalysis a, Severity? severity = null) =>
        a.Diagnostics.Where(d => severity is null || d.Severity == severity).Select(d => d.Code);

    public static void AssertClean(this ProgramAnalysis a) =>
        Assert.True(a.Diagnostics.Count == 0, "Unexpected diagnostics:\n" + string.Join("\n", a.Diagnostics));

    public static void AssertNoErrors(this ProgramAnalysis a) =>
        Assert.False(a.HasErrors, "Unexpected errors:\n" + string.Join("\n", a.Diagnostics.Where(d => d.IsError)));

    public static RippleDiagnostic AssertDiagnostic(this ProgramAnalysis a, string code, string? fragment = null)
    {
        RippleDiagnostic? match = a.Diagnostics.FirstOrDefault(d => d.Code == code && (fragment is null || d.Fragment == fragment));
        Assert.True(match is not null, $"Expected {code}{(fragment is null ? "" : " in " + fragment)} but got:\n" + string.Join("\n", a.Diagnostics));
        return match!;
    }

    public static bool HasEdge(this ProgramAnalysis a, string from, string to, string kind) =>
        a.Graph.Edges.Any(e => e.From == from && e.To == to && e.Kind == kind);

    public static void AssertEdges(this ProgramAnalysis a, string listener, string[]? reads = null, string[]? writes = null)
    {
        ListenerDecl l = a.Listeners[listener];
        if (reads is not null) Assert.Equal(reads.OrderBy(x => x, StringComparer.Ordinal), l.Reads);
        if (writes is not null) Assert.Equal(writes.OrderBy(x => x, StringComparer.Ordinal), l.Writes);
    }
}

/// <summary>Compiles and runs in-memory programs headlessly.</summary>
public static class Run
{
    public static Ripple.Compiler.CompiledProgram Compile(params string[] fragments)
    {
        CompileResult result = Ripple.Compiler.ProgramCompiler.Compile(Fixture.Source(fragments));
        Assert.True(result.Success, "Compilation failed:\n" + string.Join("\n", result.Diagnostics));
        return result.Program!;
    }

    public static Ripple.Runtime.RippleRuntime Start(params string[] fragments) => Start(new Ripple.Runtime.RuntimeOptions { ThrowOnListenerError = true }, fragments);

    public static Ripple.Runtime.RippleRuntime Start(Ripple.Runtime.RuntimeOptions options, params string[] fragments) =>
        new(Compile(fragments), options);

    public static Ripple.Runtime.FrameReport Frame(this Ripple.Runtime.RippleRuntime rt, params Ripple.Builtins.Key[] down) =>
        rt.RunFrame(Ripple.Builtins.InputState.Next(rt.Keys, down));

    public static void Frames(this Ripple.Runtime.RippleRuntime rt, int count)
    {
        for (int i = 0; i < count; i++) rt.Frame();
    }
}
