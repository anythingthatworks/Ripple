using Ripple.Compiler;
using Ripple.Core;

namespace Ripple.Runtime;

public sealed record ReloadResult(bool Success, IReadOnlyList<RippleDiagnostic> Diagnostics, int Version);

public sealed class ProgramLoadException(IReadOnlyList<RippleDiagnostic> diagnostics)
    : Exception("The program has errors:\n" + string.Join("\n", diagnostics.Where(d => d.IsError)))
{
    public IReadOnlyList<RippleDiagnostic> Diagnostics { get; } = diagnostics;
}

/// <summary>
/// Owns a running program loaded from a directory: compiles it, runs it, and hot-reloads it when its
/// fragments change (section 5.7). On a failed reload the old code keeps running and the diagnostics
/// are kept for the console and the editor.
/// </summary>
public sealed class ProgramHost : IDisposable
{
    private readonly object _reloadLock = new();
    private string _signature = "";
    private FileSystemWatcher? _watcher;
    private Timer? _debounce;

    public string Directory { get; }
    public RippleRuntime Runtime { get; }

    /// <summary>Analysis of the most recent load attempt (may have errors; its graph is still useful).</summary>
    public ProgramAnalysis LatestAnalysis { get; private set; }

    /// <summary>Diagnostics of the most recent load attempt.</summary>
    public IReadOnlyList<RippleDiagnostic> CompileDiagnostics { get; private set; }

    /// <summary>Incremented on every reload attempt.</summary>
    public int Version { get; private set; }

    /// <summary>Raised after every reload attempt (from the watcher thread when watching).</summary>
    public event Action<ReloadResult>? Reloaded;

    private ProgramHost(string directory, RippleRuntime runtime, ProgramAnalysis analysis)
    {
        Directory = directory;
        Runtime = runtime;
        LatestAnalysis = analysis;
        CompileDiagnostics = analysis.Diagnostics;
    }

    public static ProgramHost Load(string directory, RuntimeOptions? options = null)
    {
        string full = Path.GetFullPath(directory);
        CompileResult result = ProgramCompiler.Compile(ProgramSource.FromDirectory(full));
        if (!result.Success) throw new ProgramLoadException(result.Diagnostics);
        ProgramHost host = new ProgramHost(full, new RippleRuntime(result.Program!, options), result.Analysis);
        host._signature = Signature(result.Analysis.Source);
        return host;
    }

    /// <summary>All current diagnostics: compile diagnostics plus runtime errors and reload warnings.</summary>
    public IReadOnlyList<RippleDiagnostic> AllDiagnostics => [.. CompileDiagnostics, .. Runtime.RuntimeDiagnostics];

    /// <summary>
    /// Re-analyzes and recompiles the program. On success the new code is swapped in at the next frame
    /// boundary; on failure the old code keeps running.
    /// </summary>
    public ReloadResult Reload() => Reload(onlyIfChanged: false)!;

    /// <summary>Reloads, moving running state from old variable names to new ones first (old → new), so renames keep values.</summary>
    public ReloadResult Reload(IReadOnlyDictionary<string, string> renames) => Reload(onlyIfChanged: false, renames)!;

    /// <summary>Reloads only if a fragment changed since the last load (used by the file watcher).</summary>
    public ReloadResult? ReloadIfChanged() => Reload(onlyIfChanged: true);

    /// <summary>
    /// Changes files and reloads exactly once (a rename or a quick fix from the editor). <paramref name="writeFiles"/> runs
    /// under the reload lock, so the file watcher cannot reload a half-written program in between; <paramref name="renames"/>
    /// (old variable name → new) moves running state to the new names, so a rename keeps values.
    /// </summary>
    public ReloadResult Reload(Action writeFiles, IReadOnlyDictionary<string, string>? renames = null)
    {
        lock (_reloadLock)
        {
            writeFiles();
            return Reload(onlyIfChanged: false, renames)!;
        }
    }

    private ReloadResult? Reload(bool onlyIfChanged, IReadOnlyDictionary<string, string>? renames = null)
    {
        lock (_reloadLock)
        {
            CompileResult result;
            try
            {
                ProgramSource source = ProgramSource.FromDirectory(Directory);
                string signature = Signature(source);
                if (onlyIfChanged && signature == _signature) return null;
                _signature = signature;
                result = ProgramCompiler.Compile(source);
            }
            catch (Exception ex)
            {
                RippleDiagnostic diag = new RippleDiagnostic(Severity.Error, Codes.ReloadFailed, $"Reload failed: {ex.Message}");
                CompileDiagnostics = [diag];
                ReloadResult failed = new ReloadResult(false, CompileDiagnostics, ++Version);
                Reloaded?.Invoke(failed);
                return failed;
            }

            LatestAnalysis = result.Analysis;
            CompileDiagnostics = result.Diagnostics;
            int version = Version + 1;
            if (result.Success)
            {
                Runtime.ClearRuntimeDiagnostics();
                Runtime.RequestSwap(result.Program!, renames, version); // the frames it computes are labeled with this version
            }
            Version = version;
            ReloadResult reload = new ReloadResult(result.Success, result.Diagnostics, version);
            Reloaded?.Invoke(reload);
            return reload;
        }
    }

    /// <summary>Watches the program directory and reloads (debounced) on any change.</summary>
    public void StartWatching(int debounceMs = 150)
    {
        if (_watcher is not null) return;
        _debounce = new Timer(_ => ReloadIfChanged(), null, Timeout.Infinite, Timeout.Infinite);
        _watcher = new FileSystemWatcher(Directory)
        {
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        void Changed(object? s, FileSystemEventArgs e)
        {
            if (e.Name is null || e.Name.StartsWith('.') && !e.Name.EndsWith(".cs")) return; // dotfiles such as a leftover .lenses.json
            _debounce!.Change(debounceMs, Timeout.Infinite);
        }
        _watcher.Changed += Changed;
        _watcher.Created += Changed;
        _watcher.Deleted += Changed;
        _watcher.Renamed += (s, e) => Changed(s, e);
        _watcher.EnableRaisingEvents = true;
    }

    /// <summary>Identifies the program text, so unchanged directories are not recompiled.</summary>
    private static string Signature(ProgramSource source) =>
        string.Join("0001", source.Fragments.Select(f => f.Name + "0002" + f.Text)) + "0003" + string.Join(";", source.Diagnostics);

    public void Dispose()
    {
        _watcher?.Dispose();
        _debounce?.Dispose();
        Runtime.Dispose();
    }
}
