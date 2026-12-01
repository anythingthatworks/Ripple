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
        rt.Frames(2);
        rt.ClearAsteroids();
        rt.PlaceAsteroid(Demo.AheadOfShip);
        rt.Frame(Key.Space);
        rt.Frame();
        var bullet = Assert.Single(rt.EntitiesWith("Bullet"));
        for (var i = 0; i < 60; i++)
        {
            var report = rt.Frame();
            if (report.Trace!.Listeners.Any(r => r.Name == "ScoreAndSplit"))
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
            "void On(bool KeySpace) { if (!KeySpace) return; foreach (var (e, _) in Hit) Hit[e] = 100; }",
            "void On(Entity e, Written<int> Hit) { Score += Hit.Value; }");
        rt.SpawnNow(new Dictionary<string, string> { ["Hit"] = "0" });
        rt.SpawnNow(new Dictionary<string, string> { ["Hit"] = "0" });
        rt.Frames(2);
        var frame = rt.Frame(Key.Space).Frame;
        Assert.Equal(200, rt.GetGlobal<int>("Score"));

        var step = new WhyChain(rt).Step(new WhyQuestion("Score", frame))!;
        Assert.Equal("functions", step.By.Kind);
        Assert.Equal(2, step.Contributions.Count);
        Assert.All(step.Contributions, c => { Assert.Equal("on Written Hit with Entity", c.Function); Assert.Equal("add", c.Kind); Assert.Equal(100, c.Value); });
        Assert.Contains("Hit[#1] write #1", step.Contributions[0].Trigger.Description);
        Assert.Contains("Hit[#2] write #2", step.Contributions[1].Trigger.Description);
        Assert.Contains($"+ 100 from {step.Contributions[0].Label} (", step.Summary);  // reactions are shown by their labels
        Assert.StartsWith("on every Hit write", step.Contributions[0].Label);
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
            Assert.Equal("ScoreAndSplit", c.Function);
            Assert.Contains("Collisions", c.Trigger.Description);
            var hit = new WhyChain(rt).Step(c.Trigger.Why!)!;
            Assert.Contains(hit.Contributions, x => x.Function == "Collisions");
        }
    }

    [Fact]
    public void ADefinedValueIsExplainedThroughItsDefinition()
    {
        using var rt = Run.Start("int Lives = 3;", "bool GameOver => Lives <= 0;", "void On(bool KeyX) { if (KeyX) Lives = 0; }");
        rt.Frame();
        var frame = rt.Frame(Key.X).Frame;
        rt.Frames(2);
        var step = new WhyChain(rt).Step(new WhyQuestion("GameOver", rt.Head))!;
        Assert.Equal("definition", step.By.Kind);
        Assert.Equal(frame, step.Frame);
        Assert.Equal((false, true), (step.Before, step.After));
        Assert.StartsWith("GameOver is true because Lives is 0", step.Summary);
        var lives = Assert.Single(step.Reads);
        Assert.Equal(new WhyQuestion("Lives", frame), lives.Why);       // the same frame: definitions read settled values
        Assert.Contains("when KeyX changes", new WhyChain(rt).Step(lives.Why!)!.Summary);
    }

    [Fact]
    public void ANextReactionIsExplainedByLastFramesChange()
    {
        using var rt = Run.Start("int Blink = 0;", "int Seen = 0;", "void On(bool KeyX) { if (KeyX) Blink = 1; }", "void On(Next<int> Blink) { Seen = Blink.Value; }");
        rt.Frame();
        var changed = rt.Frame(Key.X).Frame;
        rt.Frames(2);
        var step = new WhyChain(rt).Step(new WhyQuestion("Seen", rt.Head))!;
        Assert.Equal(changed + 1, step.Frame);
        var c = Assert.Single(step.Contributions);
        Assert.Equal("next frame, when Blink changes", c.Shown);
        Assert.Contains($"because Blink changed last frame, frame {changed} (Next)", c.Trigger.Description);
        Assert.Equal(new WhyQuestion("Blink", changed), c.Trigger.Why);
    }

    [Fact]
    public void KeysComeFromTheKeyboard()
    {
        using var rt = Run.Start("int N = 0;", "void On(bool KeySpace) { N += 1; }");
        rt.Frame();
        var pressed = rt.Frame(Key.Space).Frame;
        rt.Frames(2);
        var step = new WhyChain(rt).Step(new WhyQuestion("KeySpace", pressed))!;
        Assert.Equal("input", step.By.Kind);
    }

    [Fact]
    public void AHostEditIsItsOwnKindOfStep()
    {
        using var rt = Run.Start("int X = 0;", "int Y = 0;", "void On(int X) { Y = X; }");
        rt.Frame();
        rt.SetGlobal("X", 5);
        var frame = rt.Frame().Frame;
        Assert.Equal("hostEdit", new WhyChain(rt).Step(new WhyQuestion("X", frame))!.By.Kind);
    }
}
