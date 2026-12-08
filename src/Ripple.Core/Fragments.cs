namespace Ripple.Core;

/// <summary>One source file of a Ripple program: a single top-level declaration.</summary>
public sealed record Fragment(string Name, string Text, string Path);

/// <summary>The raw contents of a Ripple program: its fragments plus any storage-level diagnostics.</summary>
public sealed class ProgramSource
{
    public string? Directory { get; }
    public IReadOnlyList<Fragment> Fragments { get; }
    public IReadOnlyList<RippleDiagnostic> Diagnostics { get; }

    private ProgramSource(string? directory, IReadOnlyList<Fragment> fragments, IReadOnlyList<RippleDiagnostic> diagnostics)
    {
        Directory = directory;
        Fragments = fragments;
        Diagnostics = diagnostics;
    }

    /// <summary>Loads every <c>*.cs</c> file in a flat program directory. Subdirectories are an error.</summary>
    public static ProgramSource FromDirectory(string directory)
    {
        string full = System.IO.Path.GetFullPath(directory);
        List<RippleDiagnostic> diagnostics = new List<RippleDiagnostic>();
        if (!System.IO.Directory.Exists(full))
        {
            diagnostics.Add(new(Severity.Error, Codes.SubdirectoryNotAllowed, $"Program directory '{full}' does not exist."));
            return new ProgramSource(full, [], diagnostics);
        }

        foreach (string sub in System.IO.Directory.GetDirectories(full))
        {
            string name = System.IO.Path.GetFileName(sub);
            if (name.StartsWith('.')) continue; // hidden tool directories such as .git
            diagnostics.Add(new(Severity.Error, Codes.SubdirectoryNotAllowed,
                $"Subdirectory '{name}' is not allowed: a Ripple program is a flat directory of fragments. Move its files up into '{System.IO.Path.GetFileName(full)}'."));
        }

        List<Fragment> fragments = System.IO.Directory.GetFiles(full, "*.cs")
            .OrderBy(p => p, StringComparer.Ordinal)
            .Select(p => new Fragment(System.IO.Path.GetFileNameWithoutExtension(p), ReadShared(p), p))
            .ToList();
        return new ProgramSource(full, fragments, diagnostics);
    }

    /// <summary>Builds a program from in-memory fragments (name → source). Used by tests and the editor.</summary>
    public static ProgramSource FromFragments(IEnumerable<KeyValuePair<string, string>> fragments) =>
        new(null, fragments.OrderBy(f => f.Key, StringComparer.Ordinal)
            .Select(f => new Fragment(f.Key, f.Value, f.Key + ".cs")).ToList(), []);

    public static ProgramSource FromFragments(params (string Name, string Text)[] fragments) =>
        FromFragments(fragments.Select(f => KeyValuePair.Create(f.Name, f.Text)));

    /// <summary>Reads a file that an editor may still be writing.</summary>
    private static string ReadShared(string path)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using StreamReader reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(20);
            }
        }
    }
}
