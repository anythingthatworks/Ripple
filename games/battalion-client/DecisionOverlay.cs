using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;

namespace Battalion;

/// <summary>
/// The debug camera's explanation of the selected unit's battalion (the server's NetDecisions): in the world, lines from the
/// lead squad to its other squads, a dashed line to the objective it chose, a bright line to where its plan takes it, and
/// every objective it could choose labelled with its score; on screen, a panel with its trigger, plan and why, what each
/// node of its response chain said, and the terms of every objective's score. Lines keep the same width on screen however
/// far away they are.
/// </summary>
public partial class DecisionOverlay : Node3D
{
    private static readonly Color[] SideCol = [new(0.36f, 0.55f, 0.94f), new(0.88f, 0.38f, 0.35f)];
    private MeshInstance3D _lines;
    private ImmediateMesh _mesh;
    private readonly List<Label3D> _labels = new();
    private int _used;
    private CanvasLayer _layer;
    private PanelContainer _panel;
    private RichTextLabel _text;

    public override void _Ready()
    {
        _mesh = new ImmediateMesh();
        _lines = new MeshInstance3D
        {
            Mesh = _mesh,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, NoDepthTest = true,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            },
        };
        AddChild(_lines);
        _layer = new CanvasLayer { Layer = 6, Visible = false };
        AddChild(_layer);
        _panel = new PanelContainer { AnchorLeft = 1, AnchorRight = 1, AnchorTop = 0, AnchorBottom = 0, OffsetLeft = -640, OffsetRight = -12, OffsetTop = 12 };
        _panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0.06f, 0.07f, 0.09f, 0.82f), ContentMarginLeft = 14, ContentMarginRight = 14, ContentMarginTop = 10, ContentMarginBottom = 10, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6, CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6 });
        _layer.AddChild(_panel);
        _text = new RichTextLabel { BbcodeEnabled = true, ScrollActive = false, FitContent = true, SelectionEnabled = false, CustomMinimumSize = new Vector2(600, 0) };
        _text.AddThemeFontSizeOverride("normal_font_size", 16);
        _text.AddThemeFontSizeOverride("bold_font_size", 17);
        _panel.AddChild(_text);
    }

    public void Hide3D()
    {
        _mesh.ClearSurfaces();
        foreach (Label3D l in _labels) l.Visible = false;
        _layer.Visible = false;
    }

    /// <summary>Draws d (or a "waiting" panel when the server has not explained the unit yet).</summary>
    public void Show(DecisionView d, int selected, Camera3D cam, Terrain terrain, NetClient net)
    {
        _layer.Visible = true;
        _mesh.ClearSurfaces();
        _used = 0;
        if (d == null)
        {
            _text.Text = selected < 0 ? "" : $"[b]Unit #{selected}[/b]\n\n[color=#9aa1ab]Asking the server about its battalion… (the AI decides twice a second; players and the IFV have no AI)[/color]{(net.Units.TryGetValue(selected, out UnitView own) ? $"\n\n[b]{own.Name}[/b]   {own.Ammo}" : "")}";
            _panel.Visible = selected >= 0;
            foreach (Label3D l in _labels) l.Visible = false;
            return;
        }
        _panel.Visible = true;
        Vector3 Ground(float x, float z, float up) => new(x, terrain.HeightAt(x, z) + up, z);
        Color side = SideCol[d.Side & 1];
        Color plan = PlanColor(d.Plan);
        Vector3 lead = Ground(d.X, d.Z, 3);
        _mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        for (int i = 0; i < 3; i++) { _mesh.SurfaceSetColor(Colors.Transparent); _mesh.SurfaceAddVertex(lead); } // never an empty surface
        // the battalion: lead to each squad, a ring on every squad
        foreach (int id in d.Squads)
        {
            if (!net.Units.TryGetValue(id, out UnitView u)) continue;
            Vector3 p = Ground(u.X, u.Z, 3);
            if (id != d.Lead) Line(cam, lead, p, side with { A = 0.9f }, 3);
            Ring(cam, p, id == d.Lead ? 14 : 9, id == d.Lead ? plan : side, id == d.Lead ? 4 : 3);
            Label(p + Vector3.Up * 6, id == d.Lead ? $"LEAD #{id}" : $"#{id}", id == d.Lead ? plan : side, id == d.Lead ? 34 : 26);
        }
        // the objective it chose (dashed) and where its plan goes (solid)
        if (d.HasGoal)
        {
            Vector3 g = Ground(d.GoalX, d.GoalZ, 3);
            float len = lead.DistanceTo(g);
            int n = Math.Max(1, (int)(len / 30));
            for (int k = 0; k < n; k += 2) Line(cam, lead.Lerp(g, k / (float)n), lead.Lerp(g, Math.Min(1, (k + 1) / (float)n)), side, 3);
        }
        if (d.HasDest)
        {
            Vector3 dst = Ground(d.DestX, d.DestZ, 4);
            Line(cam, lead, dst, plan, 6);
            Ring(cam, dst, 10, plan, 4);
            Label(dst + Vector3.Up * 8, $"{d.Plan} ({d.Node})", plan, 30);
        }
        // every objective it could choose, with its score
        foreach (GoalMarkView g in d.Goals)
        {
            Vector3 p = Ground(g.X, g.Z, 0);
            Color c = g.Chosen ? new Color(1f, 0.82f, 0.3f) : new Color(0.85f, 0.85f, 0.85f, 0.85f);
            Line(cam, p, p + Vector3.Up * 40, c, g.Chosen ? 4 : 2);
            Label(p + Vector3.Up * 46, $"{(g.Chosen ? "▶ " : "")}{g.Kind} {g.Mode.ToLowerInvariant()} {g.Score:0.00}", c, g.Chosen ? 34 : 26);
        }
        _mesh.SurfaceEnd();
        for (int i = _used; i < _labels.Count; i++) _labels[i].Visible = false;
        _text.Text = PanelText(d, selected, net);
    }

    private static string PanelText(DecisionView d, int selected, NetClient net)
    {
        string Hex(Color c) => c.ToHtml(false);
        string E(string s) => (s ?? "").Replace("[", "[lb]");
        string side = d.Side == 0 ? "Blue" : "Red";
        StringBuilder sb = new StringBuilder();
        sb.Append($"[font_size=20][b][color=#{Hex(SideCol[d.Side & 1])}]{side} {d.Kind} battalion[/color][/b][/font_size]\n");
        sb.Append($"[color=#9aa1ab]{d.Squads.Length} squads at {d.Strength:0}%   lead squad #{d.Lead}{(selected != d.Lead ? $"   (you picked #{selected})" : "")}[/color]\n\n");
        sb.Append("[b]Ammo[/b]\n");
        // its squads (3A, 3B...) and its truck (3)
        string number = net.Units.TryGetValue(d.Lead, out UnitView l) ? l.Call.TrimEnd('A', 'B', 'C', 'D') : "";
        foreach (UnitView u in net.Units.Values.Where(v => Array.IndexOf(d.Squads, v.Id) >= 0 || (v.CargoMax > 0 && v.Side == d.Side && v.Call == number && number != "")).OrderBy(v => v.CargoMax > 0).ThenBy(v => v.Call, StringComparer.Ordinal))
        {
            float left = u.CargoMax > 0 ? u.Cargo / u.CargoMax : u.MaxShots > 0 ? u.Shots / (float)u.MaxShots : 1;
            string mark = u.Id == selected ? "▶" : "  ", col = left < 0.1f ? "#ff6b5e" : left < 0.3f ? "#ffd166" : "#c8ccd4";
            sb.Append($"  [color={col}]{mark} {u.Name}   {u.Ammo}[/color]\n");
        }
        sb.Append('\n');
        sb.Append($"[b]Goal[/b]   {(d.HasGoal ? $"[color=#ffd166]{d.GoalMode} {d.GoalKind}[/color]" : "[color=#9aa1ab]none[/color]")}\n");
        sb.Append($"[b]Trigger[/b]   {E(d.Trigger)}\n");
        sb.Append($"[b]Plan[/b]   [color=#{Hex(PlanColor(d.Plan))}]{E(d.Plan)}[/color]  chosen by [b]{E(d.Node)}[/b]\n");
        sb.Append($"[b]Why[/b]   {E(d.Why)}\n\n");
        sb.Append("[b]Why this plan[/b] [color=#9aa1ab](triggers, most urgent first; each runs its nodes until one makes a plan)[/color]\n");
        foreach (string line in d.Chain)
        {
            if (line.EndsWith(":")) { sb.Append($"  [b]{E(line)}[/b]\n"); continue; }
            string col = line.Contains("TAKEN") ? "#6fdc7a" : line.Contains(": skip") || line.Contains("answered already") || line.Contains("committed to") ? "#5c626b"
                : line.Contains(": fail") || line.Contains("no plan") ? "#c4a4a0" : "#c8ccd4";
            sb.Append($"      [color={col}]{E(line)}[/color]\n");
        }
        if (d.Recent.Length > 0)
        {
            sb.Append("\n[b]Latest triggers[/b] [color=#9aa1ab](newest first)[/color]\n");
            foreach (string line in d.Recent)
                sb.Append($"  [color={(line.Contains("kept plan") || line.Contains("already") ? "#9aa1ab" : "#e6e9ee")}]{E(line)}[/color]\n");
        }
        sb.Append("\n[b]Objectives[/b] [color=#9aa1ab](score = value × type ÷ (1 + distance/scale + resistance/scale) × crowd × stick)[/color]\n");
        foreach (GoalMarkView g in d.Goals)
        {
            string col = g.Chosen ? "#ffd166" : "#c8ccd4";
            sb.Append($"  [color={col}]{(g.Chosen ? "▶" : "  ")} {g.Mode} {g.Kind}  [b]{g.Score:0.00}[/b][/color]  [color=#8a9099]{E(g.Terms)}[/color]\n");
        }
        return sb.ToString();
    }

    private static Color PlanColor(string kind) => kind switch
    {
        "assault" or "attack" or "skirmish" or "fire" or "hunt" => new Color(1f, 0.54f, 0.24f),
        "retreat" or "flee" or "withdraw" => new Color(0.71f, 0.51f, 1f),
        "relocate" => new Color(0.31f, 0.82f, 0.91f),
        "counterbattery" => new Color(1f, 0.85f, 0.29f),
        "goal" or "deploy" => new Color(0.44f, 0.86f, 0.48f),
        _ => new Color(0.7f, 0.72f, 0.75f),
    };

    /// <summary>A flat ribbon from a to b facing the camera, about px pixels wide wherever it is.</summary>
    private void Line(Camera3D cam, Vector3 a, Vector3 b, Color c, float px)
    {
        Vector3 eye = cam.GlobalPosition;
        float k = Mathf.Tan(Mathf.DegToRad(cam.Fov) / 2) * 2 / Math.Max(1, GetViewport().GetVisibleRect().Size.Y) * px / 2;
        Vector3 dir = b - a;
        if (dir.LengthSquared() < 1e-6f) return;
        Vector3 sa = dir.Cross(a - eye).Normalized() * (a.DistanceTo(eye) * k);
        Vector3 sb = dir.Cross(b - eye).Normalized() * (b.DistanceTo(eye) * k);
        _mesh.SurfaceSetColor(c); _mesh.SurfaceAddVertex(a - sa);
        _mesh.SurfaceSetColor(c); _mesh.SurfaceAddVertex(a + sa);
        _mesh.SurfaceSetColor(c); _mesh.SurfaceAddVertex(b + sb);
        _mesh.SurfaceSetColor(c); _mesh.SurfaceAddVertex(a - sa);
        _mesh.SurfaceSetColor(c); _mesh.SurfaceAddVertex(b + sb);
        _mesh.SurfaceSetColor(c); _mesh.SurfaceAddVertex(b - sb);
    }

    private void Ring(Camera3D cam, Vector3 at, float r, Color c, float px)
    {
        const int seg = 24;
        for (int i = 0; i < seg; i++)
        {
            float a0 = Mathf.Tau * i / seg, a1 = Mathf.Tau * (i + 1) / seg;
            Line(cam, at + new Vector3(Mathf.Cos(a0) * r, 0, Mathf.Sin(a0) * r), at + new Vector3(Mathf.Cos(a1) * r, 0, Mathf.Sin(a1) * r), c, px);
        }
    }

    private void Label(Vector3 at, string text, Color c, int size)
    {
        if (_used == _labels.Count)
        {
            Label3D l = new Label3D
            {
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, FixedSize = true, PixelSize = 0.0012f,
                OutlineSize = 10, OutlineModulate = Colors.Black, RenderPriority = 10, OutlineRenderPriority = 9,
            };
            AddChild(l);
            _labels.Add(l);
        }
        Label3D lab = _labels[_used++];
        lab.Visible = true;
        lab.GlobalPosition = at;
        lab.Text = text;
        lab.Modulate = c;
        lab.FontSize = size;
    }
}
