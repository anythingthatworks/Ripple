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
            if (report.Trace!.Listeners.Any(r => r.Name == "ScoreOnHit"))
            {
                rt.Frames(3);
                return (rt, report.Frame, bullet);
            }
        }
        throw new InvalidOperationException("The bullet never hit.");
    }
}

/// <summary>F5: Why explains a settled value from its contributions and the happenings that invoked them.</summary>
public class WhyTests
{
    [Fact]
    public void ScoreAfterTwoHitsInOneInstantListsBothContributions()
    {
        using var rt = Run.Start("int Score = 0;", "Component<int> Hit;",
            "void Shoot(bool KeySpace) { if (!KeySpace) return; foreach (var (e, _) in Hit) Hit[e] = 100; }",
            "void ScoreOnHit(Entity e, Written<int> Hit) { Score += Hit.Value; }");
        rt.SpawnNow(new Dictionary<string, string> { ["Hit"] = "0" });
        rt.SpawnNow(new Dictionary<string, string> { ["Hit"] = "0" });
        rt.Frames(2);
        var frame = rt.Frame(Key.Space).Frame;
        Assert.Equal(200, rt.GetGlobal<int>("Score"));

        var step = new WhyChain(rt).Step(new WhyQuestion("Score", frame))!;
        Assert.Equal("functions", step.By.Kind);
        Assert.Equal(2, step.Contributions.Count);
        Assert.All(step.Contributions, c => { Assert.Equal("ScoreOnHit", c.Function); Assert.Equal("add", c.Kind); Assert.Equal(100, c.Value); });
        Assert.Contains("Hit[#1] write #1", step.Contributions[0].Trigger.Description);
        Assert.Contains("Hit[#2] write #2", step.Contributions[1].Trigger.Description);
        Assert.Contains("+ 100 from ScoreOnHit", step.Summary);
        Assert.Equal("Hit", step.Contributions[0].Trigger.Why!.Variable);
    }

    [Fact]
    public void DemoScoreLeadsToScoreOnHitAndTheHitWrite()
    {
        var (rt, frame, _) = HitFrame.Play();
        using (rt)
        {
            var step = new WhyChain(rt).Step(new WhyQuestion("Score", rt.Head))!;
            Assert.Equal(frame, step.Frame);
            var c = Assert.Single(step.Contributions);
            Assert.Equal("ScoreOnHit", c.Function);
            Assert.Contains("BulletHits", c.Trigger.Description);
            var hit = new WhyChain(rt).Step(c.Trigger.Why!)!;
            Assert.Contains(hit.Contributions, x => x.Function == "BulletHits");
        }
    }

    [Fact]
    public void KeysComeFromTheKeyboard()
    {
        using var rt = Run.Start("int N = 0;", "void Count(bool KeySpace) { N += 1; }");
        rt.Frame();
        var pressed = rt.Frame(Key.Space).Frame;
        rt.Frames(2);
        var step = new WhyChain(rt).Step(new WhyQuestion("KeySpace", pressed))!;
        Assert.Equal("input", step.By.Kind);
    }

    [Fact]
    public void AHostEditIsItsOwnKindOfStep()
    {
        using var rt = Run.Start("int X = 0;", "int Y = 0;", "void Copy(int X) { Y = X; }");
        rt.Frame();
        rt.SetGlobal("X", 5);
        var frame = rt.Frame().Frame;
        Assert.Equal("hostEdit", new WhyChain(rt).Step(new WhyQuestion("X", frame))!.By.Kind);
    }
}
