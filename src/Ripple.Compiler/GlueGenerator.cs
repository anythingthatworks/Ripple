using System.Text;
using Ripple.Core;

namespace Ripple.Compiler;

/// <summary>Generates the part of <c>RippleProgram</c> that binds state and runs functions (TRIGGERS_SPEC 5.2).</summary>
internal static class GlueGenerator
{
    public static string GlobalCell(string name) => "__g_" + name;
    public static string Runner(string name) => "__run_" + name;

    private const string B = "global::Ripple.Builtins.";

    public static string Generate(ProgramAnalysis analysis)
    {
        var sb = new StringBuilder();
        var variables = analysis.Variables.Values
            .Where(v => v.Kind != VariableKind.Builtin)
            .OrderBy(v => v.Name, StringComparer.Ordinal)
            .ToList();

        sb.AppendLine("#nullable disable");
        sb.AppendLine("partial class RippleProgram");
        sb.AppendLine("{");
        sb.AppendLine($"    private {B}IProgramState __state;");
        foreach (var v in variables.Where(v => v.Kind == VariableKind.Global))
            sb.AppendLine($"    private {B}GlobalVar<{v.FullTypeName}> {GlobalCell(v.Name)};");

        // ---- __Bind
        sb.AppendLine();
        sb.AppendLine($"    public override void __Bind({B}IProgramState state)");
        sb.AppendLine("    {");
        sb.AppendLine("        __state = state;");
        foreach (var v in variables)
        {
            var t = v.FullTypeName;
            if (v.Kind == VariableKind.Global)
                sb.AppendLine($"        {GlobalCell(v.Name)} = state.Global<{t}>({Lit(v.Name)}, {Lit(t!)}, () => {v.Initializer});");
            else
                sb.AppendLine($"        {v.Name} = new {B}Component<{t}>(state.Table({Lit(v.Name)}, typeof({t}), {Lit(t!)}));");
        }
        sb.AppendLine("    }");

        // ---- runners
        foreach (var f in analysis.Listeners.Values.OrderBy(l => l.Name, StringComparer.Ordinal))
            GenerateRunner(sb, f);

        // ---- runner lookup
        sb.AppendLine();
        sb.AppendLine($"    public override global::System.Action<{B}Invocation> __GetFunction(string name) => name switch");
        sb.AppendLine("    {");
        foreach (var f in analysis.Listeners.Values.OrderBy(l => l.Name, StringComparer.Ordinal))
            sb.AppendLine($"        {Lit(f.Name)} => {Runner(f.Name)},");
        sb.AppendLine("        _ => null,");
        sb.AppendLine("    };");
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>
    /// Runs a function for one invocation: trigger parameters from the invocation, the triggering entity, and, for per-entity
    /// functions, once per entity that has all of its components (just the triggering entity for component triggers). Values
    /// of ref parameters are written back through the table, as a set, or for an adding function as the difference it made.
    /// </summary>
    private static void GenerateRunner(StringBuilder sb, ListenerDecl f)
    {
        sb.AppendLine();
        sb.AppendLine($"    private void {Runner(f.Name)}({B}Invocation __inv)");
        sb.AppendLine("    {");
        for (var i = 0; i < f.Triggers.Count; i++)
        {
            var t = f.Triggers[i];
            var value = t.Form switch
            {
                TriggerForm.Written => $"new {B}Written<{t.FullTypeName}>({B}Invocation.As<{t.FullTypeName}>(__inv.New[{i}]), {B}Invocation.As<{t.FullTypeName}>(__inv.Old[{i}]))",
                TriggerForm.Changed => $"new {B}Changed<{t.FullTypeName}>({B}Invocation.As<{t.FullTypeName}>(__inv.Old[{i}]), {B}Invocation.As<{t.FullTypeName}>(__inv.New[{i}]))",
                _ => $"{B}Invocation.As<{t.FullTypeName}>(__inv.New[{i}])",
            };
            sb.AppendLine($"        var __t{i} = {value};");
        }

        if (f.Params.Count == 0)
        {
            if (f.HasEntityParam) sb.AppendLine($"        var __e = new {B}Entity(__inv.Entity ?? 0);");
            sb.AppendLine($"        {f.Name}({string.Join(", ", Arguments(f))});");
            sb.AppendLine("    }");
            return;
        }

        var components = f.Params.Select(p => p.Component).ToList();
        sb.AppendLine("        __EntitiesProcessed = 0;");
        sb.AppendLine(f.HasComponentTrigger
            ? $"        var __entities = __inv.Entity is int __id ? new[] {{ new {B}Entity(__id) }} : global::System.Array.Empty<{B}Entity>();"
            : $"        var __entities = __state.Query({string.Join(", ", components.Select(c => c + ".Table"))});");
        sb.AppendLine("        foreach (var __e in __entities)");
        sb.AppendLine("        {");
        sb.AppendLine($"            if ({string.Join(" || ", components.Select(c => $"!{c}.Has(__e)"))}) continue;");
        for (var i = 0; i < f.Params.Count; i++)
        {
            var p = f.Params[i];
            sb.AppendLine($"            var __a{i} = {p.Component}[__e];");
            if (p.IsRef && f.KindOfWrite(p.Component) == WriteKind.Add) sb.AppendLine($"            var __b{i} = __a{i};");
        }
        sb.AppendLine("            __EntitiesProcessed++;");
        sb.AppendLine($"            {f.Name}({string.Join(", ", Arguments(f))});");
        for (var i = 0; i < f.Params.Count; i++)
        {
            var p = f.Params[i];
            if (!p.IsRef) continue;
            sb.AppendLine(f.KindOfWrite(p.Component) == WriteKind.Add
                ? $"            {p.Component}.Add(__e, ({p.FullTypeName})(__a{i} - __b{i}), (__v, __d) => ({p.FullTypeName})(__v + __d));"
                : $"            {p.Component}[__e] = __a{i};");
        }
        sb.AppendLine("        }");
        sb.AppendLine("    }");
    }

    private static IEnumerable<string> Arguments(ListenerDecl f) => f.Slots.Select(s => s.Role switch
    {
        ParameterRole.Entity => "__e",
        ParameterRole.Trigger => $"__t{s.Index}",
        _ => (f.Params[s.Index].IsRef ? "ref " : "in ") + $"__a{s.Index}",
    });

    private static string Lit(string s) => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(s, quote: true);
}
