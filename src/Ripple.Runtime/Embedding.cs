using System.Reflection;
using System.Runtime.Loader;

namespace Ripple.Runtime;

/// <summary>
/// For hosts that embed Ripple in a process they did not start as a .NET app (a game engine such as Godot): such a host
/// starts the runtime with the base framework only, so the editor's web server (ASP.NET Core) cannot be found. Call
/// <see cref="UseSharedFrameworks"/> once, before touching the editor, and assemblies of the other installed shared
/// frameworks of the same version (Microsoft.AspNetCore.App) resolve from their install folders.
/// </summary>
public static class Embedding
{
    private static bool _installed;

    public static void UseSharedFrameworks()
    {
        if (_installed) return;
        _installed = true;
        string? core = Path.GetDirectoryName(typeof(object).Assembly.Location);
        if (string.IsNullOrEmpty(core)) return;
        string version = Path.GetFileName(core);
        string? shared = Path.GetDirectoryName(Path.GetDirectoryName(core));
        if (shared is null) return;
        string[] dirs = Directory.GetDirectories(shared)
            .Select(d => Path.Combine(d, version))
            .Where(d => Directory.Exists(d) && !string.Equals(d, core, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        Assembly? Resolve(AssemblyLoadContext context, AssemblyName name)
        {
            foreach (string? dir in dirs)
            {
                string path = Path.Combine(dir, name.Name + ".dll");
                if (File.Exists(path)) return AssemblyLoadContext.Default.LoadFromAssemblyPath(path); // one copy, shared by every context
            }
            return null;
        }

        AssemblyLoadContext.Default.Resolving += Resolve;
        AssemblyLoadContext? mine = AssemblyLoadContext.GetLoadContext(typeof(Embedding).Assembly);
        if (mine is not null && mine != AssemblyLoadContext.Default) mine.Resolving += Resolve;
    }
}
