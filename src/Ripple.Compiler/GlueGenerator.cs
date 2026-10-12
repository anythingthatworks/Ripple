using System.Text;
using Ripple.Core;

namespace Ripple.Compiler;

/// <summary>Generates the part of <c>RippleProgram</c> that binds state and dispatches listeners.</summary>
internal static class GlueGenerator
{
    public static string GlobalBox(string name) => "__g_" + name;
    public static string PreviousName(string name) => "__prev_" + name;
    public static string Dispatcher(string name) => "__run_" + name;

    private const string B = "global::Ripple.Builtins.";

    public static string Generate(ProgramAnalysis analysis)
    {
        var sb = new StringBuilder();
        var previous = analysis.PreviousReadVariables;
        var variables = analysis.Variables.Values
            .Where(v => v.Kind != VariableKind.Builtin)
            .OrderBy(v => v.Name, StringComparer.Ordinal)
            .ToList();

        sb.AppendLine("#nullable disable");
        sb.AppendLine("partial class RippleProgram");
        sb.AppendLine("{");
        sb.AppendLine($"    private {B}IProgramState __state;");

        foreach (var v in variables)
        {
            var t = v.FullTypeName;
            switch (v.Kind)
            {
                case VariableKind.Global:
                    sb.AppendLine($"    private global::System.Runtime.CompilerServices.StrongBox<{t}> {GlobalBox(v.Name)};");
                    if (previous.Contains(v.Name))
                        sb.AppendLine($"    private {t} {PreviousName(v.Name)} => ({t})__state.PreviousGlobal({Lit(v.Name)});");
                    break;
                case VariableKind.Component when previous.Contains(v.Name):
                    sb.AppendLine($"    private {B}Component<{t}> {PreviousName(v.Name)};");
                    break;
                case VariableKind.Event when previous.Contains(v.Name):
                    sb.AppendLine($"    private {B}Event<{t}> {PreviousName(v.Name)};");
                    break;
            }
        }

        // ---- __Bind
        sb.AppendLine();
        sb.AppendLine($"    public override void __Bind({B}IProgramState state)");
        sb.AppendLine("    {");
        sb.AppendLine("        __state = state;");
        foreach (var v in variables)
        {
            var t = v.FullTypeName;
            switch (v.Kind)
            {
                case VariableKind.Global:
                    sb.AppendLine($"        {GlobalBox(v.Name)} = state.Global<{t}>({Lit(v.Name)}, {Lit(t!)}, () => {v.Initializer});");
                    break;
                case VariableKind.Component:
                    sb.AppendLine($"        {v.Name} = new {B}Component<{t}>(state.Table({Lit(v.Name)}, typeof({t}), {Lit(t!)}));");
                    if (previous.Contains(v.Name))
                        sb.AppendLine($"        {PreviousName(v.Name)} = new {B}Component<{t}>(state.PreviousTable({Lit(v.Name)}));");
                    break;
                case VariableKind.Event:
                    sb.AppendLine($"        {v.Name} = new {B}Event<{t}>(state.Events({Lit(v.Name)}, typeof({t}), {Lit(t!)}));");
                    if (previous.Contains(v.Name))
                        sb.AppendLine($"        {PreviousName(v.Name)} = new {B}Event<{t}>(state.PreviousEvents({Lit(v.Name)}));");
                    break;
            }
        }
        sb.AppendLine("    }");

        // ---- per-entity dispatchers
        foreach (var l in analysis.Listeners.Values.Where(l => l.Kind == ListenerKind.PerEntity).OrderBy(l => l.Name, StringComparer.Ordinal))
            GenerateDispatcher(sb, l);

        // ---- listener lookup
        sb.AppendLine();
        sb.AppendLine("    public override global::System.Action __GetListener(string name) => name switch");
        sb.AppendLine("    {");
        foreach (var l in analysis.Listeners.Values.OrderBy(l => l.Name, StringComparer.Ordinal))
            sb.AppendLine($"        {Lit(l.Name)} => {(l.Kind == ListenerKind.PerEntity ? Dispatcher(l.Name) : l.Name)},");
        sb.AppendLine("        _ => null,");
        sb.AppendLine("    };");
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>
    /// Runs a per-entity listener once for each live entity that has all of its components. Values are
    /// copied into locals, passed by ref/in, and ref values are written back through the table so
    /// change detection sees them.
    /// </summary>
    private static void GenerateDispatcher(StringBuilder sb, ListenerDecl l)
    {
        var components = l.Params.Select(p => p.Component).ToList();
        sb.AppendLine();
        sb.AppendLine($"    private void {Dispatcher(l.Name)}()");
        sb.AppendLine("    {");
        sb.AppendLine("        __EntitiesProcessed = 0;");
        sb.AppendLine($"        foreach (var __e in __state.Query({string.Join(", ", components.Select(c => c + ".Table"))}))");
        sb.AppendLine("        {");
        sb.AppendLine($"            if ({string.Join(" || ", components.Select(c => $"!{c}.Has(__e)"))}) continue;");
        var args = new List<string>();
        if (l.HasEntityParam) args.Add("__e");
        for (var i = 0; i < l.Params.Count; i++)
        {
            var p = l.Params[i];
            var local = $"__a{i}";
            if (p.IsPrevious)
                sb.AppendLine($"            var {local} = {PreviousName(p.Component)}.TryGet(__e, out var __p{i}) ? __p{i} : {p.Component}[__e];");
            else
                sb.AppendLine($"            var {local} = {p.Component}[__e];");
            args.Add((p.IsRef ? "ref " : "in ") + local);
        }
        sb.AppendLine("            __EntitiesProcessed++;");
        sb.AppendLine($"            {l.Name}({string.Join(", ", args)});");
        for (var i = 0; i < l.Params.Count; i++)
        {
            var p = l.Params[i];
            if (p.IsRef) sb.AppendLine($"            if ({p.Component}.Has(__e)) {p.Component}[__e] = __a{i};");
        }
        sb.AppendLine("        }");
        sb.AppendLine("    }");
    }

    private static string Lit(string s) => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(s, quote: true);
}
