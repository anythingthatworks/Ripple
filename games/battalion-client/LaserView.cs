using System.Collections.Generic;
using Godot;

namespace Battalion;

/// <summary>
/// Draws every player's newest laser rangefinder mark, as the server sends it: a red beam from where they stood to what it hit,
/// a glowing dot there and a label with who marked it and how far it was. A mark shows for <see cref="Life"/> seconds after it
/// arrives and fades over the last two. The beam and the dot keep a few pixels wide however far away they are.
/// </summary>
public partial class LaserView : Node3D
{
    private const float Life = 1.2f, Fade = 0.6f; // a lase shows while it is held, and a moment after
    private const int Pieces = 24;

    private sealed class Mark
    {
        public int Seq;
        public float Age = Life;
        public Vector3 From, To;
        public MeshInstance3D Dot;
        public Label3D Label;
    }

    private NetClient _net;
    private readonly Dictionary<int, Mark> _marks = new();
    private ImmediateMesh _beams;
    private StandardMaterial3D _beamMat, _dotMat;

    private Terrain _terrain;

    public void Init(NetClient net, Terrain terrain) { _net = net; _terrain = terrain; }

    public override void _Ready()
    {
        _beams = new ImmediateMesh();
        _beamMat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            VertexColorUseAsAlbedo = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,

            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            NoDepthTest = false,
        };
        AddChild(new MeshInstance3D { Mesh = _beams, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, MaterialOverride = _beamMat });
        _dotMat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new Color(1f, 0.15f, 0.1f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            NoDepthTest = true,
            EmissionEnabled = true,
            Emission = new Color(3f, 0.3f, 0.2f),
        };
    }

    public override void _Process(double delta)
    {
        if (_net == null) return;
        float dt = (float)delta;
        HashSet<int> seen = new HashSet<int>();
        foreach (PlayerView p in _net.Players.Values)
        {
            if (p.LaserSeq <= 0) continue;
            seen.Add(p.Id);
            if (!_marks.TryGetValue(p.Id, out Mark m))
            {
                m = new Mark { Seq = p.LaserSeq }; // an old mark from before we joined stays hidden (Age = Life)
                m.Dot = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.5f, Height = 1f, RadialSegments = 12, Rings = 6 }, MaterialOverride = _dotMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                m.Label = new Label3D
                {
                    Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                    FixedSize = true,
                    NoDepthTest = true,
                    PixelSize = 0.0009f,
                    FontSize = 30,
                    OutlineSize = 8,
                    Modulate = new Color(1f, 0.55f, 0.45f),
                    OutlineModulate = new Color(0, 0, 0, 0.8f),
                };
                AddChild(m.Dot);
                AddChild(m.Label);
                _marks[p.Id] = m;
            }
            if (p.LaserSeq != m.Seq)
            {
                m.Seq = p.LaserSeq;
                m.Age = 0;
            }
            m.From = p.LaserFrom;
            m.To = p.LaserTo;
            string who = p.Client == _net.MyId ? "you" : p.Name;
            m.Label.Text = $"{who}  {p.LaserDistance:0} m";
        }
        Pings();
        foreach (int id in new List<int>(_marks.Keys))
        {
            if (seen.Contains(id)) continue;
            _marks[id].Dot.QueueFree();
            _marks[id].Label.QueueFree();
            _marks.Remove(id);
        }

        Camera3D cam = GetViewport().GetCamera3D();
        _beams.ClearSurfaces();
        if (cam == null) return;
        Vector3 eye = cam.GlobalPosition;
        // metres per pixel at one metre away
        float perPixel = 2 * Mathf.Tan(Mathf.DegToRad(cam.Fov) / 2) / Mathf.Max(1, GetViewport().GetVisibleRect().Size.Y);
        bool begun = false;
        foreach (Mark m in _marks.Values)
        {
            m.Age += dt;
            float alpha = m.Age >= Life ? 0 : Mathf.Clamp((Life - m.Age) / Fade, 0, 1);
            m.Dot.Visible = alpha > 0;
            m.Label.Visible = alpha > 0;
            if (alpha <= 0) continue;
            float far = eye.DistanceTo(m.To);
            m.Dot.GlobalPosition = m.To;
            m.Dot.Scale = Vector3.One * Mathf.Max(0.25f, far * perPixel * 7) * (0.4f + 0.6f * alpha);
            m.Label.GlobalPosition = m.To + Vector3.Up * Mathf.Max(1.2f, far * perPixel * 22);
            m.Label.Modulate = new Color(1f, 0.55f, 0.45f, alpha);
            if (!begun)
            {
                _beams.SurfaceBegin(Mesh.PrimitiveType.Triangles);
                begun = true;
            }
            Beam(m.From, m.To, eye, perPixel, alpha);
        }
        if (begun) _beams.SurfaceEnd();
    }

    /// <summary>A camera-facing ribbon from a to b, about two pixels wide all along, brighter toward the far end.</summary>
    private void Beam(Vector3 a, Vector3 b, Vector3 eye, float perPixel, float alpha)
    {
        Vector3 along = b - a;
        if (along.LengthSquared() < 0.01f) return;
        Vector3 dir = along.Normalized();
        for (int i = 0; i < Pieces; i++)
        {
            float t0 = (float)i / Pieces, t1 = (float)(i + 1) / Pieces;
            // the first few metres from the eye would fill the screen: start the beam a little way out
            Vector3 p0 = a + along * t0 + dir * 1.5f * (1 - t0), p1 = a + along * t1 + dir * 1.5f * (1 - t1);
            Vector3 s0 = Side(p0, dir, eye, perPixel), s1 = Side(p1, dir, eye, perPixel);
            Color c0 = new Color(1.5f, 0.06f, 0.03f, alpha * (0.45f + 0.45f * t0)), c1 = new Color(1.5f, 0.06f, 0.03f, alpha * (0.45f + 0.45f * t1));
            Vertex(p0 - s0, c0); Vertex(p0 + s0, c0); Vertex(p1 + s1, c1);
            Vertex(p0 - s0, c0); Vertex(p1 + s1, c1); Vertex(p1 - s1, c1);
        }
    }

    private static Vector3 Side(Vector3 p, Vector3 dir, Vector3 eye, float perPixel)
    {
        Vector3 toEye = eye - p;
        Vector3 side = dir.Cross(toEye);
        if (side.LengthSquared() < 1e-6f) side = dir.Cross(Vector3.Up);
        return side.Normalized() * Mathf.Max(0.01f, toEye.Length() * perPixel * 1.2f);
    }

    private void Vertex(Vector3 p, Color c)
    {
        _beams.SurfaceSetColor(c);
        _beams.SurfaceAddVertex(p);
    }
}
