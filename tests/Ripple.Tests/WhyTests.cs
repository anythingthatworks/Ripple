using System.Diagnostics;
using System.Numerics;
using Ripple.Builtins;
using Ripple.Core;
using Ripple.Runtime;
using Xunit.Abstractions;

namespace Ripple.Tests;

/// <summary>The demo's hit frame (as in TraceTests): a bullet fired at a placed asteroid hits it.</summary>
internal static class HitFrame
{
    public static (RippleRuntime Runtime, long Frame, Entity Bullet) Play()
    {
        var rt = Demo.Start();
        rt.WithoutGravity();
        rt.Frame();
        rt.ClearAsteroids();
        rt.PlaceAsteroid(Demo.AheadOfShip);
        rt.Frame(Key.Space);
        rt.Frame();
        var bullet = Assert.Single(rt.EntitiesWith("Bullet"));
        for (var i = 0; i < 60; i++)
        {
            var report = rt.Frame();
            if (report.Trace!.Listeners.Any(r => r.Name == "ScoreOnHit" && r.Changed.ContainsKey("Score")))
            {
                rt.Frames(3);
                return (rt, report.Frame, bullet);
            }
        }
        throw new InvalidOperationException("The bullet never hit.");
    }
}

/// <summary>H5: sandbox replays with real values.</summary>
[Collection(TimingCollection.Name)]
public class SandboxTests(ITestOutputHelper output)
{
    [Fact]
    public void ASandboxReplayLeavesTheLiveRuntimeUntouched()
    {
        var (rt, frame, _) = HitFrame.Play();
        using (rt)
        {
            var dump = StateJson.Dump(rt);
            var hash = rt.Record(rt.Head)!.Hash!.Combined;
            var count = rt.Records().Count;
            Assert.NotNull(rt.ReplayFrame(frame));
            Assert.NotNull(rt.ReplayFrame(frame, deep: true));
            using (var sandbox = rt.CreateSandbox(frame)!)
            {
                sandbox.Frames(5);
                Assert.Equal(frame + 5, sandbox.FrameCount);
            }
            Assert.Equal(dump, StateJson.Dump(rt));
            Assert.Equal(hash, rt.Record(rt.Head)!.Hash!.Combined);
            Assert.Equal(count, rt.Records().Count);
            Assert.NotNull(rt.Program.Assembly);                  // the sandbox borrowed the program; disposing it did not unload it
            rt.Frame();
        }
    }

    [Fact]
    public void TheHitFrameReplayShowsScoreAndTheHitPayload()
    {
        var (rt, frame, bullet) = HitFrame.Play();
        using (rt)
        {
            var replay = rt.ReplayFrame(frame)!;
            var names = replay.Listeners.Select(l => l.Listener).ToList();
            Assert.Equal(rt.FindTrace(frame)!.Listeners.Select(r => r.Name), names); // the same runs, in the same order

            var score = replay.Listeners.Single(l => l.Listener == "ScoreOnHit").Writes.Single(w => w.Variable == "Score");
            Assert.Equal((0, 20), ((int)score.Before!, (int)score.After!));
            var hits = replay.Listeners.Single(l => l.Listener == "BulletHits").Writes.Single(w => w.Variable == "AsteroidHits");
            var hit = Assert.Single(hits.Emitted)!;
            Assert.Equal("AsteroidHit", hit.GetType().Name);
            Assert.Equal("Large", hit.GetType().GetProperty("Size")!.GetValue(hit)!.ToString());
            Assert.Single(replay.Payloads["AsteroidHits"]);
            Assert.Equal(1, replay.EventCounts["AsteroidHits"]);
            var spawned = replay.Listeners.Single(l => l.Listener == "SplitAsteroids").Writes.Single(w => w.Variable == "Entities");
            Assert.Equal(2, spawned.Spawned.Count);
            var destroyed = replay.Listeners.Single(l => l.Listener == "BulletHits").Writes.Single(w => w.Variable == "Entities");
            Assert.Contains(bullet.Id, destroyed.Destroyed);

            // The recorded trace keeps the payloads too.
            Assert.Single(rt.FindTrace(frame)!.EndOfFrame.Payloads!["AsteroidHits"]);
        }
    }

    [Fact]
    public void DeepModeAttributesAPositionWriteToIntegrateWithItsEntityAndLine()
    {
        using var rt = Demo.Start();
        rt.Frames(10);
        var ship = rt.TheShip();
        var replay = rt.ReplayFrame(8, deep: true)!;
        var integrate = replay.Listeners.Single(l => l.Listener == "Integrate");
        Assert.Contains(ship.Id, integrate.Entities!);
        var write = integrate.ComponentWrites.Single(w => w.Component == "Position" && w.Entity == ship.Id);
        Assert.Equal("Integrate", write.Location!.Fragment);
        Assert.Equal("Position += Velocity * DeltaTime;", write.Location.Text);
        Assert.Equal(3, write.Location.Line);
        Assert.NotEqual(write.Before, write.After);

        // A global listener's write is located from the stack: StartWave sets positions of the rocks it spawns.
        var first = rt.ReplayFrame(0, deep: true)!.Listeners.Single(l => l.Listener == "StartWave");
        Assert.All(first.ComponentWrites.Where(w => w.Component == "Position"), w =>
        {
            Assert.Equal("StartWave", w.Location!.Fragment);
            Assert.Equal("Position[rock] = start;", w.Location.Text);
        });
    }

    [Fact]
    public void ASandboxReplayStaysWithinItsBudget()
    {
        var (rt, frame, _) = HitFrame.Play();
        using (rt)
        {
            rt.ReplayFrame(frame);
            rt.ReplayFrame(frame, deep: true);
            double Best(bool deep) => Enumerable.Range(0, 5).Min(_ =>
            {
                var clock = Stopwatch.StartNew();
                rt.ReplayFrame(frame, deep);
                return clock.Elapsed.TotalMilliseconds;
            });
            var plain = Best(false);
            var deep = Best(true);
            output.WriteLine($"Sandbox replay of the hit frame: {plain:F2} ms, deep {deep:F2} ms.");
            Assert.True(plain < 20, $"{plain:F2} ms");
            Assert.True(deep < 20, $"deep {deep:F2} ms");
        }
    }
}

/// <summary>H6: the why chain.</summary>
public class WhyTests
{
    [Fact]
    public void ScoreLeadsToScoreOnHitThenTheHitEventThenBulletHits()
    {
        var (rt, frame, bullet) = HitFrame.Play();
        using (rt)
        {
            var why = new WhyChain(rt);
            var score = why.Step(new WhyQuestion("Score", rt.Head))!;
            Assert.Equal(new WhyBy("listener", "ScoreOnHit"), score.By);
            Assert.Equal(frame, score.Frame);
            Assert.Equal((0, 20), ((int)score.Before!, (int)score.After!));
            Assert.Contains(score.Lines, l => l.Fragment == "ScoreOnHit" && l.Text == "Score += Points(hit.Size);");
            var order = rt.Analysis.Graph.Order.ToList();
            Assert.Equal(order.IndexOf("ScoreOnHit"), score.Order);

            var hitsRead = Assert.Single(score.Reads, r => r.Variable == "AsteroidHits");
            Assert.Equal(new WhyQuestion("AsteroidHits", frame, null, score.Order), hitsRead.Why);
            var hits = why.Step(hitsRead.Why!)!;
            Assert.Equal(new WhyBy("listener", "BulletHits"), hits.By);
            Assert.Equal(frame, hits.Frame);
            Assert.Contains(hits.Lines, l => l.Fragment == "BulletHits" && l.Text.StartsWith("AsteroidHits.Emit(new AsteroidHit("));

            // BulletHits read the bullet's position one entity at a time; that read explains itself in turn.
            var position = Assert.Single(hits.Reads, r => r.Variable == "Position" && r.Entity == bullet.Id);
            Assert.Equal(frame, position.Why!.Frame);
            var moved = why.Step(position.Why)!;
            Assert.Equal(new WhyBy("listener", "Integrate"), moved.By);
            Assert.Equal(bullet.Id, moved.Entity);
            Assert.Equal(position.Value, moved.After);
        }
    }

    [Fact]
    public void APreviousReadPointsToTheFrameBefore()
    {
        using var rt = Run.Start("int X = 0;", "int Y = 0;", "void Inc() { X = (int)FrameCount + 1; }", "void Lag() { Y = Previous(X) + 100; }");
        rt.Frames(20);
        var step = new WhyChain(rt).Step(new WhyQuestion("Y", 15))!;
        Assert.Equal(new WhyBy("listener", "Lag"), step.By);
        Assert.Equal(15, step.Frame);
        var read = Assert.Single(step.Reads, r => r.Variable == "X");
        Assert.True(read.Previous);
        Assert.Equal(new WhyQuestion("X", 14), read.Why);
        Assert.Equal(15, read.Value);                                    // X at the end of frame 14
        var x = new WhyChain(rt).Step(read.Why!)!;
        Assert.Equal((14, "Inc"), (x.Frame, x.By.Name));
    }

    [Fact]
    public void APerEntityChainFollowsOneEntity()
    {
        using var rt = Demo.Start();
        rt.Frames(30);
        var rock = rt.EntitiesWith("AsteroidSize").First();
        var why = new WhyChain(rt);
        var position = why.Step(new WhyQuestion("Position", 25, rock.Id))!;
        Assert.Equal(new WhyBy("listener", "Integrate"), position.By);
        Assert.Equal(25, position.Frame);
        Assert.Equal(rock.Id, position.Entity);
        var velocity = Assert.Single(position.Reads, r => r.Variable == "Velocity");
        Assert.Equal(rock.Id, velocity.Entity);
        Assert.Equal(new WhyQuestion("Velocity", 25, rock.Id, position.Order), velocity.Why);

        var writer = why.Step(velocity.Why!)!;
        Assert.Equal("listener", writer.By.Kind);
        Assert.Equal(rock.Id, writer.Entity);
        Assert.True(writer.Frame < 25 || writer.Order < position.Order);   // before Integrate read it
        Assert.Equal(velocity.Value, writer.After);
    }

    [Fact]
    public void AValueUnchangedSinceBeforeTheHistoryIsBeforeHistory()
    {
        using var rt = Run.Start("int Fixed = 0;", "int N = 0;", "void Tick() { N = (int)FrameCount; if (FrameCount == 3) Fixed = 9; }");
        rt.Frames(20);
        var early = new WhyChain(rt).Step(new WhyQuestion("Fixed", 19))!;
        Assert.Equal((3L, "Tick"), (early.Frame, early.By.Name));

        rt.Frames(700);
        var step = new WhyChain(rt).Step(new WhyQuestion("Fixed", rt.Head))!;
        Assert.Equal("beforeHistory", step.By.Kind);
        Assert.Equal(rt.Oldest, step.Frame);
        Assert.Equal(9, step.After);
        Assert.Contains("oldest in history", step.Summary);

        using var fresh = Run.Start("int Never = 4;", "void Tick() { if (FrameCount < 0) Never = 0; }");
        fresh.Frames(10);
        Assert.Equal("initial", new WhyChain(fresh).Step(new WhyQuestion("Never", 9))!.By.Kind);
    }

    [Fact]
    public void AnInputDrivenChangeEndsAtInputWithTheKeys()
    {
        using var rt = Demo.Start();
        rt.WithoutGravity();
        rt.Frames(3);
        var ship = rt.TheShip();
        for (var i = 0; i < 5; i++) rt.Frame(Key.Left);
        var why = new WhyChain(rt);
        var rotation = why.Step(new WhyQuestion("Rotation", rt.Head, ship.Id))!;
        Assert.Equal(new WhyBy("listener", "ShipControl"), rotation.By);
        var keys = Assert.Single(rotation.Reads, r => r.Variable == "Keys");
        var input = why.Step(keys.Why!)!;
        Assert.Equal(new WhyBy("input", "keyboard"), input.By);
        Assert.Equal(4, input.Frame);                                     // Left went down in frame 3 and is held from frame 4
        Assert.True(((InputState)input.After!).Down(Key.Left));
    }

    [Fact]
    public void AHostEditIsItsOwnKindOfStep()
    {
        using var rt = Run.Start("int Score = 0;", "int N = 0;", "void Tick() { N = (int)FrameCount; }");
        rt.Frames(5);
        rt.SetGlobal("Score", 50);
        rt.Frames(5);
        var step = new WhyChain(rt).Step(new WhyQuestion("Score", 9))!;
        Assert.Equal("hostEdit", step.By.Kind);
        Assert.Equal(5, step.Frame);
        Assert.Equal((0, 50), ((int)step.Before!, (int)step.After!));
    }
}
