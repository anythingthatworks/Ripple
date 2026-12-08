using Ripple.Core;

namespace Ripple.Cli;

public static class CliApp
{
    public const string Usage = """
        Usage:
          ripple graph <dir> [--json]
          ripple check <dir>
          ripple explicit-types <dir>   (rewrites every 'var' as the type it stands for, RP047)
          ripple run <dir> [--run-seed N] [--editor] [--port 5050]
          ripple run <dir> --serve [7777] [--tick-rate 20] [--send-every 3] [--editor]   (game server: clients over UDP)
          ripple run <dir> --headless --frames N [--input script.json] [--dump-state out.json] [--run-seed N]
              [--screenshot-every N --screenshot-dir path]   (windowed only)
        """;

    public static async Task<int> RunAsync(string[] args, TextWriter? stdout = null, TextWriter? stderr = null)
    {
        stdout ??= Console.Out;
        stderr ??= Console.Error;
        if (args.Length < 2)
        {
            stderr.WriteLine(Usage);
            return 2;
        }

        var options = CliOptions.Parse(args.Skip(2));
        var dir = args[1];
        switch (args[0])
        {
            case "graph":
            {
                var analysis = Analyzer.Analyze(ProgramSource.FromDirectory(dir));
                stdout.Write(options.Has("json") ? analysis.Graph.ToJson() + Environment.NewLine : analysis.Graph.ToText());
                return analysis.HasErrors ? 1 : 0;
            }
            case "check":
            {
                var analysis = Analyzer.Analyze(ProgramSource.FromDirectory(dir));
                foreach (var d in analysis.Diagnostics) (d.IsError ? stderr : stdout).WriteLine(d);
                var errors = analysis.Diagnostics.Count(d => d.IsError);
                var warnings = analysis.Diagnostics.Count(d => d.Severity == Severity.Warning);
                stdout.WriteLine($"{errors} error(s), {warnings} warning(s).");
                return errors > 0 ? 1 : 0;
            }
            case "explicit-types":
            {
                var source = ProgramSource.FromDirectory(dir);
                var analysis = Analyzer.Analyze(source);
                var changed = 0;
                var left = 0;
                foreach (var fragment in source.Fragments)
                {
                    if (!analysis.Trees.TryGetValue(fragment.Name, out var tree)) continue;
                    var sites = ExplicitTypes.Find(tree.GetRoot(), analysis.Compilation.GetSemanticModel(tree)).ToList();
                    left += sites.Count(s => s.Replacement is null);
                    if (sites.All(s => s.Replacement is null)) continue;
                    File.WriteAllText(fragment.Path, ExplicitTypes.Apply(fragment.Text, sites, Analyzer.WrapperPrefix.Length));
                    changed++;
                }
                stdout.WriteLine($"{changed} fragment(s) rewritten; {left} 'var' left that can't be named.");
                return 0;
            }
            case "run":
                return await RunCommand.ExecuteAsync(dir, options, stdout, stderr);
            default:
                stderr.WriteLine($"Unknown command '{args[0]}'.");
                stderr.WriteLine(Usage);
                return 2;
        }
    }
}

/// <summary>Minimal <c>--flag value</c> parser.</summary>
public sealed class CliOptions
{
    private readonly Dictionary<string, string?> _values = new(StringComparer.Ordinal);

    public static CliOptions Parse(IEnumerable<string> args)
    {
        var o = new CliOptions();
        var list = args.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            if (!list[i].StartsWith("--")) continue;
            var key = list[i][2..];
            string? value = null;
            if (i + 1 < list.Count && !list[i + 1].StartsWith("--")) value = list[++i];
            o._values[key] = value;
        }
        return o;
    }

    public bool Has(string key) => _values.ContainsKey(key);

    public string? Get(string key) => _values.GetValueOrDefault(key);

    public int GetInt(string key, int fallback) => int.TryParse(Get(key), out var v) ? v : fallback;

    public long? GetLong(string key) => long.TryParse(Get(key), out var v) ? v : null;
}
