using System;
using System.Collections.Generic;
using Godot;

namespace Battalion;

/// <summary>Smoke, dust and thrown-up earth: soft round puffs, always facing the camera, that rise, slow down, swell and fade.</summary>
public partial class Smoke : Node3D
{
    private struct Ball { public Vector3 P, V; public float T0, Life, From, To; public Color C; }
    private readonly List<Ball> _balls = new();
    private readonly Random _rng = new(11);
    private MultiMesh _mesh;
    private float _clock;

    public override void _Ready()
    {
        GradientTexture2D soft = new GradientTexture2D
        {
            Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1, 0.5f), Width = 64, Height = 64,
            Gradient = new Gradient { Offsets = [0, 0.45f, 1], Colors = [Colors.White, new Color(1, 1, 1, 0.75f), new Color(1, 1, 1, 0)] },
        };
        _mesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = new QuadMesh { Size = new Vector2(2, 2) }, InstanceCount = 2048, VisibleInstanceCount = 0 };
        AddChild(new MultiMeshInstance3D
        {
            Multimesh = _mesh,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Roughness = 1, BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled, BillboardKeepScale = true, AlbedoTexture = soft, ProximityFadeEnabled = true, ProximityFadeDistance = 1.5f },
        });
    }

    /// <summary>One ball at p moving at v, swelling from one radius to another over its life (seconds).</summary>
    public void Puff(Vector3 p, Vector3 v, float from, float to, float life, Color c)
    {
        if (_balls.Count < _mesh.InstanceCount) _balls.Add(new Ball { P = p, V = v, T0 = _clock, Life = life, From = from, To = to, C = c });
    }

    /// <summary>What a burst throws up: a 155 mm shell (radius over 8) a column of earth some 15 m high, then dust that hangs about; a tank shell or rocket a small cloud.</summary>
    public void Burst(Vector3 p, float radius)
    {
        bool big = radius > 8;
        float R() => (float)_rng.NextDouble() * 2 - 1;
        for (int i = 0; i < (big ? 12 : 5); i++)
        {
            float up = big ? 8 + 16 * (float)_rng.NextDouble() : 3 + 4 * (float)_rng.NextDouble();
            Puff(p + new Vector3(R(), 0.3f, R()), new Vector3(R() * up * 0.35f, up, R() * up * 0.35f), big ? 0.7f : 0.3f, big ? 3.2f : 1.4f, 1.6f + (float)_rng.NextDouble(), new Color(0.27f, 0.22f, 0.17f, 0.9f));
        }
        for (int i = 0; i < (big ? 8 : 3); i++)
            Puff(p + new Vector3(R() * 2, 0.6f, R() * 2), new Vector3(R() * (big ? 6 : 2) + 0.8f, 1.5f, R() * (big ? 6 : 2)), big ? 1.5f : 0.6f, big ? 7 : 2.6f, (big ? 7 : 3.5f) + 2 * (float)_rng.NextDouble(), new Color(0.52f, 0.47f, 0.4f, 0.45f));
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _clock += dt;
        int n = 0;
        for (int i = _balls.Count - 1; i >= 0; i--)
        {
            Ball b = _balls[i];
            float age = (_clock - b.T0) / b.Life;
            if (age >= 1) { _balls[i] = _balls[^1]; _balls.RemoveAt(_balls.Count - 1); continue; }
            b.P += b.V * dt;
            b.V = b.V.Lerp(new Vector3(0.8f, 0.5f, 0.3f), Math.Min(1, 1.8f * dt)); // it loses its push and drifts with the wind
            _balls[i] = b;
            float r = b.From + (b.To - b.From) * Mathf.Sqrt(age);
            _mesh.SetInstanceTransform(n, new Transform3D(Basis.Identity.Scaled(new Vector3(r, r, r)), b.P));
            _mesh.SetInstanceColor(n++, b.C with { A = b.C.A * (1 - age) });
        }
        _mesh.VisibleInstanceCount = n;
    }
}
