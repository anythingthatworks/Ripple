using System.Diagnostics;
using Ripple.Core;
using Ripple.Editor;
using Ripple.Runtime;

namespace Ripple.Cli;

public static class RunCommand
{
    public static async Task<int> ExecuteAsync(string dir, CliOptions options, TextWriter stdout, TextWriter stderr)
    {
        if (options.Has("seed"))
        {
            stderr.WriteLine("--seed was removed: randomness is now Chaos(keys), and --run-seed N sets the built-in RunSeed.");
            return 2;
        }
        // RunSeed is the program's only real entropy: random for each windowed run, 0 headless, --run-seed overrides both.
        long runSeed = options.GetLong("run-seed") ??
                      (options.Has("headless") ? 0 : BitConverter.ToInt64(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)));
        RuntimeOptions runtimeOptions = new RuntimeOptions { RunSeed = runSeed, DeltaTime = 1f / options.GetInt("tick-rate", 60) };
        ProgramHost host;
        try
        {
            host = ProgramHost.Load(dir, runtimeOptions);
        }
        catch (ProgramLoadException ex)
        {
            foreach (RippleDiagnostic d in ex.Diagnostics) (d.IsError ? stderr : stdout).WriteLine(d);
            stderr.WriteLine("The program has errors; not running.");
            return 1;
        }

        using (host)
        {
            foreach (RippleDiagnostic d in host.CompileDiagnostics) stdout.WriteLine(d);
            if (!options.Has("headless")) stdout.WriteLine($"Run seed: {runSeed} (--run-seed {runSeed} repeats this run)");
            host.Reloaded += r =>
            {
                int warnings = r.Diagnostics.Count(d => d.Severity == Severity.Warning);
                stdout.WriteLine((r.Success ? $"[reload {r.Version}] ok" : $"[reload {r.Version}] failed; keeping the previous program") +
                                 (warnings > 0 ? $" ({warnings} warning(s))" : ""));
                foreach (RippleDiagnostic? d in r.Diagnostics.Where(d => d.IsError)) stdout.WriteLine("  " + d);
            };
            host.Runtime.Swapped += diags => { foreach (RippleDiagnostic d in diags) stdout.WriteLine("  " + d); };
            host.StartWatching();

            InputScript? input = options.Get("input") is { } inputPath ? InputScript.Load(inputPath) : null;
            int frames;
            Func<Task>? stopEditor = null;
            if (options.Has("editor"))
            {
                // --port wins; otherwise PORT (set by tools that assign ports); otherwise 5050.
                int port = options.GetInt("port", int.TryParse(Environment.GetEnvironmentVariable("PORT"), out int envPort) ? envPort : 5050);
                EditorServer server = await Editor.EditorServer.StartAsync(host, port);
                stdout.WriteLine($"Editor: {server.Url}");
                stopEditor = server.StopAsync;
            }

            try
            {
                if (options.Has("serve"))
                {
                    // A game server: headless, real time, clients over UDP (Ripple.Net).
                    using CancellationTokenSource stop = new CancellationTokenSource();
                    ConsoleCancelEventHandler onCancel = (_, e) => { e.Cancel = true; stop.Cancel(); };
                    Console.CancelKeyPress += onCancel;
                    frames = Ripple.Net.NetHost.Run(host.Runtime, new Ripple.Net.NetHostOptions
                    {
                        Port = options.GetInt("serve", 7777),
                        Frames = options.Has("frames") ? options.GetInt("frames", 0) : null,
                        SendEvery = options.GetInt("send-every", 3),
                        Log = stdout,
                    }, stop.Token);
                    Console.CancelKeyPress -= onCancel;
                }
                else if (options.Has("headless"))
                {
                    // With the editor attached, run in real time until Ctrl+C (or --frames); otherwise as fast as possible.
                    bool paced = stopEditor is not null;
                    int count = options.GetInt("frames", paced ? int.MaxValue : 600);
                    input ??= InputScript.Empty;
                    using CancellationTokenSource stop = new CancellationTokenSource();
                    ConsoleCancelEventHandler onCancel = (_, e) => { e.Cancel = true; stop.Cancel(); };
                    Console.CancelKeyPress += onCancel;
                    Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
                    frames = 0;
                    int ticks = 0;
                    while (frames < count && !stop.IsCancellationRequested)
                    {
                        // Advance does nothing while the editor has paused the program (unless a step is pending).
                        if (host.Runtime.Advance(() => input.StateFor(host.Runtime.FrameCount), scaled: false) is not null) frames++; // headless ignores the time scale
                        ticks++;
                        if (paced)
                        {
                            TimeSpan due = TimeSpan.FromSeconds(ticks * host.Runtime.Options.DeltaTime) - clock.Elapsed;
                            if (due > TimeSpan.Zero) Thread.Sleep(due);
                        }
                    }
                    Console.CancelKeyPress -= onCancel;
                }
                else
                {
                    frames = RaylibHost.Run(host.Runtime, new WindowOptions
                    {
                        Title = $"Ripple - {Path.GetFileName(host.Directory)}",
                        Frames = options.Has("frames") ? options.GetInt("frames", 0) : null,
                        Input = input,
                        ScreenshotEvery = options.GetInt("screenshot-every", 0),
                        ScreenshotDirectory = options.Get("screenshot-dir"),
                    });
                }
            }
            finally
            {
                if (stopEditor is not null) await stopEditor();
            }

            stdout.WriteLine($"Ran {frames} frame(s).");
            foreach (RippleDiagnostic d in host.Runtime.RuntimeDiagnostics) stderr.WriteLine(d);

            if (options.Get("dump-state") is { } dumpPath)
            {
                File.WriteAllText(dumpPath, StateJson.Dump(host.Runtime));
                stdout.WriteLine($"State written to {dumpPath}.");
            }
            return host.Runtime.RuntimeDiagnostics.Any(d => d.IsError) ? 3 : 0;
        }
    }
}
