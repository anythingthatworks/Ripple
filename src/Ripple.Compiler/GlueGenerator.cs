using System.Text;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Compiler;

/// <summary>
/// Generates the part of <c>RippleProgram</c> that binds state, declares defined variables, evaluates definitions and runs
/// reactions (REACTIONS_SPEC 3, 4).
/// </summary>
internal static class GlueGenerator
{
    public static string GlobalCell(string name) => "__g_" + name;
    public static string Runner(ListenerDecl f) => "__run_" + f.MethodName;

    private const string B = "global::Ripple.Builtins.";

    public static string Generate(ProgramAnalysis analysis)
    {
        StringBuilder sb = new StringBuilder();
        List<VariableDecl> variables = analysis.Variables.Values
            .Where(v => v.Kind != VariableKind.Builtin)
            .OrderBy(v => v.Name, StringComparer.Ordinal)
            .ToList();

        sb.AppendLine("#nullable disable");
        sb.AppendLine("partial class RippleProgram");
        sb.AppendLine("{");
        sb.AppendLine($"    private {B}IProgramState __state;");
        foreach (VariableDecl? v in variables.Where(v => v.Kind == VariableKind.Global))
            sb.AppendLine($"    private {B}GlobalVar<{v.FullTypeName}> {GlobalCell(v.Name)};");
        // Defined variables: a global reads its cell; a per-entity one is a table like a component.
        foreach (VariableDecl? v in variables.Where(v => v.IsDefined))
            sb.AppendLine(v.Kind == VariableKind.Global
                ? $"    private {v.FullTypeName} {v.Name} => {GlobalCell(v.Name)}.Value;"
                : $"    private {B}Component<{v.FullTypeName}> {v.Name};");

        // ---- __Bind
        sb.AppendLine();
        sb.AppendLine($"    public override void __Bind({B}IProgramState state)");
        sb.AppendLine("    {");
        sb.AppendLine("        __state = state;");
        foreach (VariableDecl? v in variables)
        {
            string? t = v.FullTypeName;
            if (v.Kind == VariableKind.Global)
                sb.AppendLine($"        {GlobalCell(v.Name)} = state.Global<{t}>({Lit(v.Name)}, {Lit(t!)}, () => {(v.IsDefined ? "default" : v.Initializer?.ToString())});");
            else
                sb.AppendLine($"        {v.Name} = new {B}Component<{t}>(state.Table({Lit(v.Name)}, typeof({t}), {Lit(t!)}));");
        }
        sb.AppendLine("    }");

        // ---- reaction runners
        foreach (ListenerDecl? f in analysis.Listeners.Values.OrderBy(l => l.Name, StringComparer.Ordinal))
            GenerateRunner(sb, f);

        // ---- definition evaluators
        foreach (DefinitionDecl? d in analysis.Definitions.Values.OrderBy(d => d.Variable, StringComparer.Ordinal))
            GenerateDefinition(sb, d);

        // ---- lookups
        sb.AppendLine();
        sb.AppendLine($"    public override global::System.Action<{B}Invocation> __GetFunction(string name) => name switch");
        sb.AppendLine("    {");
        foreach (ListenerDecl? f in analysis.Listeners.Values.OrderBy(l => l.Name, StringComparer.Ordinal))
            sb.AppendLine($"        {Lit(f.Name)} => {Runner(f)},");
        sb.AppendLine("        _ => null,");
        sb.AppendLine("    };");

        sb.AppendLine($"    public override global::System.Func<object> __GetDefinition(string name) => name switch");
        sb.AppendLine("    {");
        foreach (DefinitionDecl? d in analysis.Definitions.Values.Where(d => !d.PerEntity).OrderBy(d => d.Variable, StringComparer.Ordinal))
            sb.AppendLine($"        {Lit(d.Variable)} => {Evaluator(d)},");
        sb.AppendLine("        _ => null,");
        sb.AppendLine("    };");
        sb.AppendLine($"    public override global::System.Func<{B}Entity, object> __GetPerEntityDefinition(string name) => name switch");
        sb.AppendLine("    {");
        foreach (DefinitionDecl? d in analysis.Definitions.Values.Where(d => d.PerEntity).OrderBy(d => d.Variable, StringComparer.Ordinal))
            sb.AppendLine($"        {Lit(d.Variable)} => {Evaluator(d)},");
        sb.AppendLine("        _ => null,");
        sb.AppendLine("    };");
        sb.AppendLine($"    public override global::System.Func<global::System.Collections.Generic.IReadOnlyList<{B}Entity>> __GetDefinitionDomain(string name) => name switch");
        sb.AppendLine("    {");
        foreach (DefinitionDecl? d in analysis.Definitions.Values.Where(d => d.PerEntity).OrderBy(d => d.Variable, StringComparer.Ordinal))
            sb.AppendLine($"        {Lit(d.Variable)} => {Domain(d)},");
        sb.AppendLine("        _ => null,");
        sb.AppendLine("    };");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string Evaluator(DefinitionDecl d) => "__def_" + Ident(d.Variable);
    private static string Domain(DefinitionDecl d) => "__dom_" + Ident(d.Variable);
    private static string Ident(string name) => name;

    /// <summary>
    /// A definition's evaluator: a global's value (the sum of its parts, in key order; a per-entity part contributes for each
    /// matching entity, by id), or a per-entity definition's value for one entity and the entities it applies to.
    /// </summary>
    private static void GenerateDefinition(StringBuilder sb, DefinitionDecl d)
    {
        string t = d.FullTypeName;
        sb.AppendLine();
        if (d.PerEntity)
        {
            DefinitionPart part = d.Parts[0];
            sb.AppendLine($"    private object {Evaluator(d)}({B}Entity __e) => {Call(part, "__e")};");
            sb.AppendLine($"    private global::System.Collections.Generic.IReadOnlyList<{B}Entity> {Domain(d)}() => __state.Query({string.Join(", ", part.Params.Select(p => p.Component + ".Table"))});");
            return;
        }
        if (!d.Additive)
        {
            sb.AppendLine($"    private object {Evaluator(d)}() => {d.Parts[0].MemberName};");
            return;
        }
        sb.AppendLine($"    private object {Evaluator(d)}()");
        sb.AppendLine("    {");
        sb.AppendLine($"        {t} __sum = default; var __any = false;");
        foreach (DefinitionPart part in d.Parts)
        {
            if (part.Params.Count == 0)
            {
                sb.AppendLine($"        {{ var __v = {part.MemberName}; __sum = __any ? ({t})(__sum + __v) : __v; __any = true; }}");
                continue;
            }
            sb.AppendLine($"        foreach (var __e in __state.Query({string.Join(", ", part.Params.Select(p => p.Component + ".Table"))}))");
            sb.AppendLine($"        {{ var __v = {Call(part, "__e")}; __sum = __any ? ({t})(__sum + __v) : __v; __any = true; }}");
        }
        sb.AppendLine("        return __sum;");
        sb.AppendLine("    }");
    }

    private static string Call(DefinitionPart part, string entity) =>
        $"{part.MemberName}({string.Join(", ", part.Params.Select(p => $"{p.Component}[{entity}]"))})";

    /// <summary>
    /// Runs a reaction for one invocation: the trigger parameter from the invocation, the triggering entity, and, for
    /// per-entity reactions, once per entity that has all of its per-entity variables (just the triggering entity for
    /// per-entity triggers). Values of ref parameters are written back through the table, as a set, or for an adding
    /// reaction as the difference it made.
    /// </summary>
    private static void GenerateRunner(StringBuilder sb, ListenerDecl f)
    {
        sb.AppendLine();
        sb.AppendLine($"    private void {Runner(f)}({B}Invocation __inv)");
        sb.AppendLine("    {");
        for (int i = 0; i < f.Triggers.Count; i++)
        {
            TriggerDecl t = f.Triggers[i];
            (string? type, string? value) = t.Form switch
            {
                TriggerForm.Written => ($"{B}Written<{t.FullTypeName}>", $"new {B}Written<{t.FullTypeName}>({B}Invocation.As<{t.FullTypeName}>(__inv.New[{i}]), {B}Invocation.As<{t.FullTypeName}>(__inv.Old[{i}]))"),
                TriggerForm.Changed => ($"{B}Changed<{t.FullTypeName}>", $"new {B}Changed<{t.FullTypeName}>({B}Invocation.As<{t.FullTypeName}>(__inv.Old[{i}]), {B}Invocation.As<{t.FullTypeName}>(__inv.New[{i}]))"),
                TriggerForm.Rising => ($"{B}Rising", $"new {B}Rising({B}Invocation.As<bool>(__inv.New[{i}]))"),
                _ => (t.FullTypeName, $"{B}Invocation.As<{t.FullTypeName}>(__inv.New[{i}])"),
            };
            if (t.Next) value = $"new {B}Next<{type}>({value})";
            sb.AppendLine($"        var __t{i} = {value};");
        }

        if (f.Params.Count == 0)
        {
            if (f.HasEntityParam) sb.AppendLine($"        var __e = new {B}Entity(__inv.Entity ?? 0);");
            sb.AppendLine($"        {f.MethodName}({string.Join(", ", Arguments(f))});");
            sb.AppendLine("    }");
            return;
        }

        List<string> components = f.Params.Select(p => p.Component).ToList();
        sb.AppendLine("        __EntitiesProcessed = 0;");
        sb.AppendLine(f.HasComponentTrigger
            ? $"        var __entities = __inv.Entity is int __id ? new[] {{ new {B}Entity(__id) }} : global::System.Array.Empty<{B}Entity>();"
            : $"        var __entities = __state.Query({string.Join(", ", components.Select(c => c + ".Table"))});");
        sb.AppendLine("        foreach (var __e in __entities)");
        sb.AppendLine("        {");
        sb.AppendLine($"            if ({string.Join(" || ", components.Select(c => $"!{c}.Has(__e)"))}) continue;");
        for (int i = 0; i < f.Params.Count; i++)
        {
            ListenerParam p = f.Params[i];
            sb.AppendLine($"            var __a{i} = {p.Component}[__e];");
            if (p.IsRef && f.KindOfWrite(p.Component) == WriteKind.Add) sb.AppendLine($"            var __b{i} = __a{i};");
        }
        sb.AppendLine("            __EntitiesProcessed++;");
        sb.AppendLine($"            {f.MethodName}({string.Join(", ", Arguments(f))});");
        for (int i = 0; i < f.Params.Count; i++)
        {
            ListenerParam p = f.Params[i];
            if (!p.IsRef || !f.Writes.Contains(p.Component)) continue;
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
