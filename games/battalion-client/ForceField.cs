using Godot;

namespace Battalion;

/// The shield bearer's force field: a curved sheet of light before him (the server's ShieldHit: 1.2 m wide, 1.9 m tall, 0.75 m out), see-through,
/// brighter at its rim and edges, with lines running up it.
public static class ForceField
{
    private static ShaderMaterial _mat;

    private const string Code = @"
shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never, shadows_disabled;
uniform vec4 tint : source_color = vec4(0.25, 0.75, 1.0, 1.0);
uniform float strength = 1.0;
void fragment() {
    float rim = pow(1.0 - abs(dot(NORMAL, VIEW)), 2.0);
    float ex = smoothstep(0.86, 1.0, abs(UV.x * 2.0 - 1.0));
    float ey = smoothstep(0.9, 1.0, abs(UV.y * 2.0 - 1.0));
    float lines = step(0.88, fract(UV.y * 26.0 - TIME * 1.2));
    float cells = step(0.93, fract(UV.x * 14.0)) * 0.5;
    float a = 0.05 + rim * 0.25 + (ex + ey) * 0.55 + lines * 0.07 + cells * 0.05;
    ALBEDO = tint.rgb * a * strength * (0.85 + 0.15 * sin(TIME * 6.0));
}";

    /// <summary>The field, centred on the bearer's feet (local -Z his front): from height y0 to y1, radius r, spanning half-angle half (radians).</summary>
    public static MeshInstance3D Make(float y0 = 0.05f, float y1 = 1.95f, float r = 0.78f, float half = 0.9f, float strength = 1)
    {
        _mat ??= new ShaderMaterial { Shader = new Shader { Code = Code } };
        SurfaceTool st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        const int n = 18;
        for (int i = 0; i < n; i++)
        {
            float a0 = -half + 2 * half * i / n, a1 = -half + 2 * half * (i + 1) / n;
            Vector3 p0 = new Vector3(r * Mathf.Sin(a0), 0, -r * Mathf.Cos(a0)), p1 = new Vector3(r * Mathf.Sin(a1), 0, -r * Mathf.Cos(a1));
            Vector3 n0 = p0.Normalized(), n1 = p1.Normalized();
            float u0 = (float)i / n, u1 = (float)(i + 1) / n;
            void V(Vector3 p, Vector3 nn, float u, float v, float y) { st.SetNormal(nn); st.SetUV(new Vector2(u, v)); st.AddVertex(p + new Vector3(0, y, 0)); }
            V(p0, n0, u0, 1, y0); V(p1, n1, u1, 1, y0); V(p1, n1, u1, 0, y1);
            V(p0, n0, u0, 1, y0); V(p1, n1, u1, 0, y1); V(p0, n0, u0, 0, y1);
        }
        MeshInstance3D m = new MeshInstance3D { Mesh = st.Commit(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        ShaderMaterial mat = (ShaderMaterial)_mat.Duplicate();
        mat.SetShaderParameter("strength", strength);
        m.MaterialOverride = mat;
        return m;
    }
}
