using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ripple.Builtins;

namespace Ripple.Core;

/// <summary>Metadata references and parse options shared by analysis and compilation.</summary>
public static class RoslynSetup
{
    private static readonly Lazy<IReadOnlyList<MetadataReference>> LazyReferences = new(BuildReferences);

    public static IReadOnlyList<MetadataReference> References => LazyReferences.Value;

    public static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);

    public static readonly CSharpCompilationOptions CompilationOptions =
        new(OutputKind.DynamicallyLinkedLibrary,
            nullableContextOptions: NullableContextOptions.Disable,
            allowUnsafe: false,
            optimizationLevel: OptimizationLevel.Release);

    /// <summary>The usings every fragment gets (section 3 of the spec).</summary>
    public const string Prelude = """
        global using System;
        global using System.Numerics;
        global using System.Linq;
        global using System.Collections.Immutable;
        global using Ripple.Builtins;

        public sealed partial class RippleProgram : Ripple.Builtins.ProgramBase
        {
        }
        """;

    private static IReadOnlyList<MetadataReference> BuildReferences()
    {
        // The shared framework directory (System.*.dll) plus the Ripple.Builtins assembly.
        string frameworkDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        SortedSet<string> paths = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        string[] tpa = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        foreach (string p in tpa)
            if (string.Equals(Path.GetDirectoryName(p), frameworkDir, StringComparison.OrdinalIgnoreCase))
                paths.Add(p);
        if (paths.Count == 0)
            foreach (string p in Directory.GetFiles(frameworkDir, "*.dll")) paths.Add(p);
        Assembly builtins = typeof(ProgramBase).Assembly;
        if (builtins.Location.Length > 0) paths.Add(builtins.Location);

        List<MetadataReference> refs = new List<MetadataReference>();
        foreach (string p in paths)
        {
            try
            {
                System.Reflection.AssemblyName.GetAssemblyName(p); // throws for native dlls
                // Documentation (the built-ins' /// comments) for the editor's hovers, completion and signature help.
                string xml = Path.ChangeExtension(p, ".xml");
                refs.Add(File.Exists(xml)
                    ? MetadataReference.CreateFromFile(p, documentation: new XmlDocs(xml))
                    : MetadataReference.CreateFromFile(p));
            }
            catch (Exception) { /* native or unreadable file; skip */ }
        }
        if (builtins.Location.Length == 0) refs.Add(InMemoryReference(builtins));
        return refs;
    }

    /// <summary>
    /// A reference to an assembly that has no file (a host such as Godot loads its plugin assemblies from memory): Roslyn
    /// reads the metadata the runtime already holds.
    /// </summary>
    private static unsafe MetadataReference InMemoryReference(System.Reflection.Assembly assembly)
    {
        if (!System.Reflection.Metadata.AssemblyExtensions.TryGetRawMetadata(assembly, out byte* blob, out int length))
            throw new InvalidOperationException($"Cannot read the metadata of {assembly.GetName().Name}.");
        return AssemblyMetadata.Create(ModuleMetadata.CreateFromMetadata((IntPtr)blob, length)).GetReference();
    }
}

/// <summary>
/// Documentation comments from a compiler-generated XML file (<c>GenerateDocumentationFile</c>), keyed by documentation
/// id. Roslyn's own XmlDocumentationProvider lives in the Workspaces package, which the analyzer does not need.
/// </summary>
internal sealed class XmlDocs : DocumentationProvider
{
    private readonly string _path;
    private readonly Lazy<IReadOnlyDictionary<string, string>> _members;

    public XmlDocs(string path)
    {
        _path = path;
        _members = new Lazy<IReadOnlyDictionary<string, string>>(() =>
        {
            try
            {
                return System.Xml.Linq.XDocument.Load(path).Descendants("member")
                    .Where(m => m.Attribute("name") is not null)
                    .GroupBy(m => m.Attribute("name")!.Value)
                    .ToDictionary(g => g.Key, g => g.First().ToString(), StringComparer.Ordinal);
            }
            catch (Exception e) when (e is IOException or System.Xml.XmlException)
            {
                return new Dictionary<string, string>();
            }
        });
    }

    protected override string? GetDocumentationForSymbol(string documentationMemberID, System.Globalization.CultureInfo preferredCulture, CancellationToken cancellationToken = default) =>
        _members.Value.GetValueOrDefault(documentationMemberID);

    public override bool Equals(object? obj) => obj is XmlDocs other && other._path == _path;

    public override int GetHashCode() => _path.GetHashCode(StringComparison.Ordinal);
}
