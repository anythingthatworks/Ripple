using System.Collections.Generic;
using Godot;

namespace Battalion;

/// <summary>Players' pings (a click with the designator): a yellow diamond and who pinged, over the spot, for <see cref="PingLife"/> seconds, seen through anything.</summary>
public partial class LaserView
{
    private const float PingLife = 10;
    private readonly Dictionary<int, (int Seq, float Age, Label3D Label)> _pings = new();

    private void Pings()
    {
        float dt = (float)GetProcessDeltaTime();
        foreach (PlayerView p in _net.Players.Values)
        {
            if (p.PingSeq <= 0) continue;
            if (!_pings.TryGetValue(p.Id, out (int Seq, float Age, Label3D Label) ping))
            {
                Label3D l = new Label3D
                {
                    Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true, NoDepthTest = true, PixelSize = 0.0012f, FontSize = 30,
                    OutlineSize = 8, Modulate = new Color(1f, 0.9f, 0.3f), OutlineModulate = new Color(0, 0, 0, 0.8f), Visible = false,
                };
                AddChild(l);
                ping = (p.PingSeq, PingLife, l); // one from before we joined stays hidden
            }
            if (p.PingSeq != ping.Seq) ping = (p.PingSeq, 0, ping.Label);
            ping.Age += dt;
            ping.Label.Text = $"◆\n{(p.Client == _net.MyId ? "you" : p.Name)}";
            Vector3 at = p.PingPoint;
            if (at.Y < -1000) at.Y = _terrain.HeightAt(at.X, at.Z); // pinged on the hologram map: on the ground there
            ping.Label.GlobalPosition = at + Vector3.Up * 1.5f;
            ping.Label.Visible = ping.Age < PingLife;
            ping.Label.Modulate = new Color(1f, 0.9f, 0.3f, Mathf.Clamp((PingLife - ping.Age) / 2, 0, 1));
            _pings[p.Id] = ping;
        }
    }
}
