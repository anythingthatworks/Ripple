using Godot;

namespace Battalion;

/// The shield bearer's force field: a dome of light round him (the server's ShieldHit: R metres about his feet) that rounds from outside do not get
/// through, big enough for his mates to shelter under. See-through, brighter at its rim and where it meets the ground, a honeycomb running over it.
public static class ForceField
{
    /// <summary>The dome's radius (the server's ShieldR).</summary>
    public const float R = 3.5f;

    private const string Code = @"
shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never, shadows_disabled;
uniform vec4 tint : source_color = vec4(0.25, 0.75, 1.0, 1.0);
uniform float strength = 1.0;
varying vec3 at;
void vertex() { at = VERTEX; }
float hex(vec2 p) {
    const vec2 s = vec2(1.0, 1.7320508);
    vec4 c = floor(vec4(p, p - vec2(0.5, 1.0)) / s.xyxy) + 0.5;
    vec4 h = vec4(p - c.xy * s, p - (c.zw + 0.5) * s);
    vec2 q = abs(dot(h.xy, h.xy) < dot(h.zw, h.zw) ? h.xy : h.zw);
    return max(dot(q, s * 0.5), q.x);
}
void fragment() {
    float rim = pow(1.0 - abs(dot(NORMAL, VIEW)), 2.5);
    float up = at.y / 3.5;
    float cell = smoothstep(0.44, 0.5, hex(vec2(atan(at.x, at.z) * 6.0, up * 9.0)));
    float foot = 1.0 - smoothstep(0.0, 0.12, abs(up - 0.02));
    float wave = pow(0.5 + 0.5 * sin(up * 9.0 - TIME * 2.5), 6.0);
    float a = 0.035 + rim * 0.4 + cell * (0.05 + 0.1 * wave) * (1.0 - smoothstep(0.75, 0.95, up)) + foot * 0.3;
    ALBEDO = tint.rgb * a * strength * (0.9 + 0.1 * sin(TIME * 6.0));
}";

    /// <summary>The dome, about the bearer's feet (a little of it under the ground, for slopes).</summary>
    public static MeshInstance3D Make(float strength = 1)
    {
        MeshInstance3D m = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = R, Height = 2 * R, RadialSegments = 48, Rings = 24 },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        ShaderMaterial mat = new ShaderMaterial { Shader = new Shader { Code = Code } };
        mat.SetShaderParameter("strength", strength);
        m.MaterialOverride = mat;
        return m;
    }
}
