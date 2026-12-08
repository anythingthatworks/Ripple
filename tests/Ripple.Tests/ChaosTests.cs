using System.Numerics;
using Ripple.Builtins;
using Ripple.Cli;
using Ripple.Core;
using Ripple.Runtime;

namespace Ripple.Tests;

/// <summary>H1: chaos instead of randomness, and the run seed.</summary>
public class ChaosTests
{
    /// <summary>The chaos hash is fixed: these values must never change between versions or processes.</summary>
    [Theory]
    [InlineData("int 1", 0x2F76B54EA865A914UL)]
    [InlineData("long 1", 0x2F76B54EA865A914UL)]   // an integer is the same key whatever its width
    [InlineData("int -7", 0xC83054CBA6306227UL)]
    [InlineData("float 1.5", 0xBCBDCEBFF0C65F53UL)]
    [InlineData("float -0", 0xA4707680437AA4F8UL)]  // -0 is 0
    [InlineData("float 0", 0xA4707680437AA4F8UL)]
    [InlineData("float NaN", 0xA7EEDDA46CA59278UL)]
    [InlineData("float other NaN", 0xA7EEDDA46CA59278UL)] // every NaN is the canonical one
    [InlineData("double 2.25", 0x5A65379A390F9704UL)]
    [InlineData("double NaN", 0x5547D02D3B921DBBUL)]
    [InlineData("bool true", 0x34A1DF20172C96EAUL)]
    [InlineData("bool false", 0x5CA233E849BD3D1AUL)]
    [InlineData("enum Key.Up", 0x32F211F903F1DEC2UL)]
    [InlineData("vector (3,-4)", 0xC9B79B797E560935UL)]
    [InlineData("entity 37", 0x0FE68F3261E69ED1UL)]
    [InlineData("string wave", 0x83DD7DCE6EF9E491UL)]
    [InlineData("1, 2.5f, x, true", 0xEAA1E147ADFBDA2EUL)]
    public void TheHashHasFixedOutputs(string label, ulong expected)
    {
        ChaosKey[] keys = label switch
        {
            "int 1" => [1],
            "long 1" => [1L],
            "int -7" => [-7],
            "float 1.5" => [1.5f],
            "float -0" => [-0.0f],
            "float 0" => [0f],
            "float NaN" => [float.NaN],
            "float other NaN" => [BitConverter.Int32BitsToSingle(unchecked((int)0xFFC00123))],
            "double 2.25" => [2.25],
            "double NaN" => [double.NaN],
            "bool true" => [true],
            "bool false" => [false],
            "enum Key.Up" => [Key.Up],
            "vector (3,-4)" => [new Vector2(3, -4)],
            "entity 37" => [new Entity(37)],
            "string wave" => ["wave"],
            _ => [1, 2.5f, "x", true],
        };
        ChaosKey[] all = keys.Concat(Enumerable.Repeat(default(ChaosKey), 4 - keys.Length)).ToArray();
        Assert.Equal(expected, ChaosHash.Hash(all[0], all[1], all[2], all[3]));
        Assert.Equal((expected >> 40) / (float)(1 << 24), ChaosHash.Unit(all[0], all[1], all[2], all[3]));
    }

    [Fact]
    public void DefaultKeysAreAbsentAndOrderAndTypeMatter()
    {
        Assert.Equal(ChaosHash.Hash(1, default, default, default), ChaosHash.Hash(default, 1, default, default));
        Assert.NotEqual(ChaosHash.Hash(1, 2, default, default), ChaosHash.Hash(2, 1, default, default));
        Assert.NotEqual(ChaosHash.Hash(1, default, default, default), ChaosHash.Hash(1f, default, default, default));
        Assert.NotEqual(ChaosHash.Hash(Key.Up, default, default, default), ChaosHash.Hash((int)Key.Up, default, default, default));
    }

    [Fact]
    public void ChaosBuiltinsRunInListenersAndHelpers()
    {
        using RippleRuntime rt = Run.Start("float A = 0;", "float B = 0;", "Vector2 D = Vector2.Zero;",
            "float Spread(int i) => ChaosRange(-1, 1, i, 7);",
            "void On(Written<float> DeltaTime) { A = Chaos(1, default); B = Spread(3); D = ChaosDirection(\"dir\", 2); }");
        rt.Frame();
        Assert.Equal(ChaosHash.Unit(1, default, default, default), rt.GetGlobal<float>("A"));
        Assert.Equal(-1 + 2 * ChaosHash.Unit(3, 7, default, default), rt.GetGlobal<float>("B"), 6);
        Assert.InRange(rt.GetGlobal<float>("B"), -1, 1);
        Assert.Equal(1, rt.GetGlobal<Vector2>("D").Length(), 4);
    }

    [Theory]
    [InlineData("void On(Written<float> DeltaTime) { X = RandomFloat(); }")]
    [InlineData("void On(Written<float> DeltaTime) { X = RandomRange(0, 1); }")]
    [InlineData("void On(Written<float> DeltaTime) { foreach ((Entity e, Vector2 p) in Position) X = RandomRange(0, 1); }")]
    public void RandomBuiltinsAreRP023(string listener)
    {
        ProgramAnalysis a = Fixture.Analyze("float X = 0;", "Component<Vector2> Position;", listener);
        RippleDiagnostic d = a.AssertDiagnostic(Codes.Randomness, "on Written DeltaTime");
        Assert.True(d.IsError);
        Assert.Contains("Chaos", d.Message);
        Assert.DoesNotContain(a.Diagnostics, x => x.Code == Codes.CompileError); // declared, so no unexplained CS0103
    }

    [Fact]
    public void ChaosNamesAndRunSeedAreReserved()
    {
        foreach (string? name in new[] { "Chaos", "ChaosRange", "ChaosDirection", "ChaosKey", "RunSeed", "RandomFloat", "RandomRange" })
            Assert.True(BuiltinNames.IsReserved(name), name);
    }

    [Theory]
    [InlineData("void On(Written<float> DeltaTime) { foreach (string n in Names) Count += n.Length; }", true)]
    [InlineData("void On(Written<float> DeltaTime) { Count = Names.First().Length; }", true)]
    [InlineData("void On(Written<float> DeltaTime) { Count = Names.Count; }", false)]                    // order does not matter
    [InlineData("void On(Written<float> DeltaTime) { foreach (string k in Lookup.Keys) Count += k.Length; }", true)]
    [InlineData("void On(Written<float> DeltaTime) { foreach (int n in Ids) Count += n; }", false)]      // ints hash the same in every process
    [InlineData("void On(Written<float> DeltaTime) { foreach (Tag n in Tagged) Count += n.Id; }", true)] // a record containing a string
    [InlineData("void On(Written<float> DeltaTime) { foreach (string n in Sorted) Count += n.Length; }", false)]
    public void HashOrderedIterationOfUnstableKeysIsRP024(string listener, bool expected)
    {
        ProgramAnalysis a = Fixture.Analyze("int Count = 0;", "ImmutableHashSet<string> Names = ImmutableHashSet<string>.Empty;",
            "ImmutableDictionary<string, int> Lookup = ImmutableDictionary<string, int>.Empty;",
            "ImmutableHashSet<int> Ids = ImmutableHashSet<int>.Empty;", "record Tag(int Id, string Label);",
            "ImmutableHashSet<Tag> Tagged = ImmutableHashSet<Tag>.Empty;",
            "ImmutableSortedSet<string> Sorted = ImmutableSortedSet<string>.Empty;", listener);
        a.AssertNoErrors();
        RippleDiagnostic? warning = a.Diagnostics.FirstOrDefault(d => d.Code == Codes.UnstableOrder);
        Assert.Equal(expected, warning is not null);
        if (warning is not null)
        {
            Assert.Equal(Severity.Warning, warning.Severity);
            Assert.Equal("on Written DeltaTime", warning.Fragment);
        }
    }

    [Fact]
    public void RunSeedIsConstantAcrossFramesAndReloads()
    {
        using DemoCopy demo = new DemoCopy();
        demo.Write("Seen", "long Seen = 0;");
        demo.Write("on RunSeed", "void On(long RunSeed) { Seen = RunSeed; }");
        using ProgramHost host = ProgramHost.Load(demo.Directory, new RuntimeOptions { RunSeed = 1234, ThrowOnListenerError = true });
        RippleRuntime rt = host.Runtime;
        rt.Frames(3);
        Assert.Equal(1234L, rt.GetGlobal<long>("Seen"));
        Assert.Equal(1234L, rt.RunSeed);
        Assert.DoesNotContain("on RunSeed", rt.Frame().Ran); // it never changes, so it runs only in the first instant

        demo.Edit(Demo.ShipControl, "const float Thrust = 250f;", "const float Thrust = 300f;");
        Assert.True(host.Reload().Success);
        rt.Frames(2);
        Assert.Equal(1234L, rt.RunSeed);
        Assert.Equal(1234L, rt.GetGlobal<long>("Seen"));
        Assert.Contains("RunSeed", host.LatestAnalysis.Graph.Nodes.Select(n => n.Id)); // a built-in in the graph
    }

    [Fact]
    public async Task RunSeedComesFromTheCommandLine()
    {
        string dump = Path.Combine(Path.GetTempPath(), $"ripple-seed-{System.Diagnostics.Process.GetCurrentProcess().Id}-{Environment.TickCount64}.json");
        try
        {
            StringWriter output = new StringWriter();
            int code = await CliApp.RunAsync(["run", Demo.Directory, "--headless", "--frames", "3", "--run-seed", "-42", "--dump-state", dump], output, output);
            Assert.True(code == 0, output.ToString());
            Assert.Contains("\"runSeed\": -42", File.ReadAllText(dump));

            code = await CliApp.RunAsync(["run", Demo.Directory, "--headless", "--frames", "3", "--dump-state", dump], output, output);
            Assert.Equal(0, code);
            Assert.Contains("\"runSeed\": 0", File.ReadAllText(dump)); // headless runs default to 0

            StringWriter removed = new StringWriter();
            Assert.Equal(2, await CliApp.RunAsync(["run", Demo.Directory, "--headless", "--seed", "3"], removed, removed));
            Assert.Contains("--run-seed", removed.ToString());
        }
        finally
        {
            File.Delete(dump);
        }
    }

    [Fact]
    public void TheDemoUsesChaosAndEachRunSeedGivesItsOwnWaves()
    {
        ProgramAnalysis a = Demo.Analyze();
        a.AssertNoErrors();
        Assert.True(a.HasEdge("RunSeed", "StartWave", EdgeKinds.Read));
        Assert.True(a.HasEdge("RoundStart", "StartWave", EdgeKinds.Read));
        Assert.True(a.HasEdge("Restart", "RoundStart", EdgeKinds.Write));

        static List<Vector2> FirstWave(long seed)
        {
            using RippleRuntime rt = Demo.Start(seed);
            rt.Frames(2);
            return rt.EntitiesWith("AsteroidSize").Select(rt.PositionOf).ToList();
        }
        Assert.Equal(FirstWave(5), FirstWave(5));
        Assert.NotEqual(FirstWave(5), FirstWave(6));
    }
}
