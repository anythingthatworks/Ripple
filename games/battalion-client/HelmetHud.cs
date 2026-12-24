using System.Collections.Generic;
using Godot;

namespace Battalion;

/// <summary>
/// The helmet's display, drawn over the view and through anything: every squad mate (a thin cyan chevron, name and kit), the squad leader
/// (an amber diamond with his distance, pinned to the edge of the view when he is behind you, so men regroup on him), downed mates (a red
/// cross and the seconds they have left; a medic sees them at the edge too), and the enemies the squad has spotted that you cannot see yourself (a
/// small red diamond: a hill, a building or trees are between you). Downed,
/// the edges of your own view pulse red.
/// </summary>
public partial class HelmetHud : Control
{
    private NetClient _net;
    private UnitsView _units;
    /// <summary>Set by the host every frame: whether the soldier's own eyes are what is shown (not the overview or the debug camera).</summary>
    public bool Active;
    /// <summary>Set by the host: in the pilot's or chin gunner's seat (1 pilot, 2 chin), the gunship's velocity, and the lased spot the pilot's guns are on (zero: none).</summary>
    public int Gunship;
    public Vector3 CraftVelocity, LockAt, NoseAt, NoseDir;
    /// <summary>Set by the host: the bodies a sight line from the eye passes through (your own, your vehicle's, the gunship's hull).</summary>
    public Godot.Collections.Array<Rid> SightExclude = new();
    private Terrain _terrain;
    // whether each spotted enemy was in sight from the eye at its last check (a few are checked each frame)
    private readonly Dictionary<int, bool> _inSight = new();
    private int _sightTurn;

    private static readonly Color Green = new(0.45f, 1f, 0.55f, 0.95f);

    private static readonly Color Cyan = new(0.45f, 0.86f, 1f, 0.9f), Amber = new(1f, 0.72f, 0.2f, 0.95f), Red = new(1f, 0.22f, 0.18f, 0.95f);

    public void Init(NetClient net, UnitsView units, Terrain terrain)
    {
        _terrain = terrain;
        _net = net;
        _units = units;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    public override void _Process(double delta) => QueueRedraw();

    private Transform3D _inv;
    private Projection _proj;
    private Vector2 _vsize;

    /// <summary>Where p shows on a screen of this size through cam as drawn this frame (smoothed between physics steps); null behind it.</summary>
    public static Vector2? ScreenOf(Camera3D cam, Vector3 p, Vector2 size)
    {
        Vector3 l = cam.GetGlobalTransformInterpolated().AffineInverse() * p;
        if (l.Z > -0.05f) return null;
        Vector4 c = cam.GetCameraProjection() * new Vector4(l.X, l.Y, l.Z, 1);
        return new Vector2((c.X / c.W * 0.5f + 0.5f) * size.X, (0.5f - c.Y / c.W * 0.5f) * size.Y);
    }

    /// <summary>Whether p is behind the camera as drawn this frame.</summary>
    private bool Behind(Vector3 p) => (_inv * p).Z > -0.05f;

    /// <summary>Where p is on the screen, through the camera as drawn this frame.</summary>
    private Vector2 Screen(Vector3 p)
    {
        Vector3 l = _inv * p;
        Vector4 c = _proj * new Vector4(l.X, l.Y, l.Z, 1);
        return new Vector2((c.X / c.W * 0.5f + 0.5f) * _vsize.X, (0.5f - c.Y / c.W * 0.5f) * _vsize.Y);
    }

    public override void _Draw()
    {
        if (_net == null || !Active) return;
        Camera3D cam = GetViewport().GetCamera3D();
        if (cam == null) return;
        Font font = ThemeDB.FallbackFont;
        Vector2 size = GetViewportRect().Size;
        // marks go where things are drawn: through the camera as it is drawn this frame (smoothed between physics steps), not as it was last step
        _inv = cam.GetGlobalTransformInterpolated().AffineInverse();
        _proj = cam.GetCameraProjection();
        _vsize = size;
        PlayerView me = _net.Me();
        float t = Time.GetTicksMsec() / 1000f;
        if (me != null && me.Bleed >= 0 && !me.Down) Vignette(size, 0.25f + 0.15f * Mathf.Sin(t * 3));
        Vector3 eye = cam.GlobalPosition;
        if (Gunship > 0) GunshipMarks(cam, size, t);
        if (me != null && me.Kit == "sniper" && me.Seat == 0 && !me.Down && cam.Fov < 25) Scope(size);
        bool medic = me != null && me.Kit == "medic";

        // the enemies the squad spotted that you cannot see: a small diamond (those in sight you see for yourself)
        List<int> spots = new List<int>(_net.Spots);
        foreach (int gone in new List<int>(_inSight.Keys)) if (!spots.Contains(gone)) _inSight.Remove(gone);
        PhysicsDirectSpaceState3D space = cam.GetWorld3D().DirectSpaceState;
        for (int k = 0; k < System.Math.Min(6, spots.Count); k++)
        {
            int id = spots[(_sightTurn + k) % spots.Count];
            if (!_net.Bodies.TryGetValue(id, out BodyView sb) || _units.Locate(id) is not Vector3 sf) continue;
            Vector3 to = sf + Vector3.Up * (sb.Kind == "Inf" ? (sb.Stance == 2 ? 0.3f : sb.Stance == 1 ? 0.8f : 1.1f) : 1.6f);
            Vector3 from = eye + (to - eye).Normalized() * 0.5f;
            float far = from.DistanceTo(to) - 1.5f;
            PhysicsRayQueryParameters3D ray = PhysicsRayQueryParameters3D.Create(from, from + (to - from).Normalized() * far);
            ray.Exclude = SightExclude;
            bool clear = far <= 0 || space.IntersectRay(ray).Count == 0;
            if (clear && _terrain != null && _terrain.SegObstacle(from, from + (to - from).Normalized() * far) >= 0) clear = false;
            _inSight[id] = clear;
        }
        _sightTurn = spots.Count == 0 ? 0 : (_sightTurn + 6) % spots.Count;
        foreach (int id in spots)
        {
            if (!_inSight.TryGetValue(id, out bool inSight) || inSight) continue;
            if (!_net.Bodies.TryGetValue(id, out BodyView b) || !b.Alive || b.Side != 1) continue;
            if (_units.Locate(id) is not Vector3 feet) continue;
            Vector3 p = feet + Vector3.Up * (b.Kind == "Inf" ? (b.Stance == 2 ? 0.3f : b.Stance == 1 ? 0.8f : 1.1f) : 1.6f);
            if (Behind(p)) continue;
            Vector2 s = Screen(p);
            float d = eye.DistanceTo(p);
            float r = Mathf.Clamp(300f / Mathf.Max(d, 1), 4, 7) * (b.Kind == "Inf" ? 1 : 1.4f);
            if (!float.IsFinite(s.X) || !float.IsFinite(s.Y)) continue;
            // a square turned 45 degrees, with a dark edge
            float h = r * 0.7071f;
            DrawSetTransform(s, Mathf.Pi / 4);
            DrawRect(new Rect2(-h, -h, 2 * h, 2 * h), new Color(Red.R, Red.G, Red.B, 0.85f));
            DrawRect(new Rect2(-h, -h, 2 * h, 2 * h), new Color(0, 0, 0, 0.6f), false, 1);
            DrawSetTransform(Vector2.Zero, 0);
        }

        // squad mates
        foreach (PlayerView p in _net.Players.Values)
        {
            if (p.Client == _net.MyId || p.Down) continue;
            Vector3 at = p.Seat >= 3 && _units.Craft != null ? _units.Craft.GlobalPosition + Vector3.Up * 2 : (_units.Locate(p.Id) ?? new Vector3(p.X, p.Y, p.Z));
            bool downed = p.Bleed >= 0;
            Vector3 head = at + Vector3.Up * (downed ? 0.6f : 2.1f);
            float d = eye.DistanceTo(head);
            bool behind = Behind(head);
            Vector2 s = Screen(head);
            bool off = behind || s.X < 0 || s.Y < 0 || s.X > size.X || s.Y > size.Y;
            if (off)
            {
                // behind you or off the view: only the leader, and downed mates for a medic, show at the edge
                if (!(p.Leader || (downed && medic))) continue;
                EdgeArrow(cam, head, size, downed ? Red : Amber, downed ? $"{p.Name} {p.Bleed:0}s" : $"LEAD {d:0} m", font);
                continue;
            }
            if (p.Seat >= 3 && !p.Leader) continue; // aboard: the gunship is there for all to see
            if (downed)
            {
                float pulse = 0.6f + 0.4f * Mathf.Sin(t * 6);
                Color c = new(Red.R, Red.G, Red.B, pulse);
                float k = 7;
                DrawLine(s + new Vector2(-k, 0), s + new Vector2(k, 0), c, 3);
                DrawLine(s + new Vector2(0, -k), s + new Vector2(0, k), c, 3);
                Text(font, s + new Vector2(0, -12), $"{p.Name}  {p.Bleed:0}s{(p.Dragger >= 0 ? "  dragged" : "")}", c, 13);
                if (medic || d < 30) Text(font, s + new Vector2(0, 22), $"DOWN  {d:0} m", c, 11);
                continue;
            }
            if (p.Leader)
            {
                float k = 9;
                Vector2[] dia = { s + new Vector2(0, -k), s + new Vector2(k, 0), s + new Vector2(0, k), s + new Vector2(-k, 0), s + new Vector2(0, -k) };
                DrawPolyline(dia, Amber, 2);
                Text(font, s + new Vector2(0, -16), $"{p.Name}  LEAD", Amber, 14);
                Text(font, s + new Vector2(0, 26), $"{d:0} m", Amber, 12);
                continue;
            }
            // a chevron over his head, his name and kit (smaller the further he is)
            float w = d > 150 ? 4 : 6;
            DrawLine(s + new Vector2(-w, -w), s, Cyan, 2);
            DrawLine(s, s + new Vector2(w, -w), Cyan, 2);
            if (d < 250) Text(font, s + new Vector2(0, -12), $"{p.Name}{KitTag(p.Kit)}", Cyan, d < 60 ? 13 : 11);
        }
    }

    private static string KitTag(string kit) => kit switch { "mg" => "  MG", "at" => "  AT", "medic" => "  +MED", "sniper" => "  SNIPER", "shield" => "  SHIELD", _ => "" };

    /// <summary>The sniper's eye at his scope: a round view, black about it, fine posts in from its edge (the crosshair drifts inside it: Sway).</summary>
    private void Scope(Vector2 size)
    {
        Vector2 mid = size / 2;
        float r = size.Y * 0.47f, w = size.X;
        Color black = new Color(0, 0, 0, 1), fine = new Color(0, 0, 0, 0.75f);
        DrawArc(mid, r + w / 2, 0, Mathf.Tau, 128, black, w);
        DrawArc(mid, r, 0, Mathf.Tau, 128, new Color(0, 0, 0, 0.5f), 10, true);
        foreach (Vector2 d in new[] { Vector2.Left, Vector2.Right, Vector2.Down })
            DrawLine(mid + d * r, mid + d * r * 0.55f, fine, 4);
        foreach (Vector2 d in new[] { Vector2.Left, Vector2.Right, Vector2.Down, Vector2.Up })
            DrawLine(mid + d * r * 0.55f, mid + d * r * 0.16f, fine, 1.2f);
    }

    private void Text(Font font, Vector2 at, string text, Color c, int size)
    {
        DrawString(font, at + new Vector2(-150, 0), text, HorizontalAlignment.Center, 300, size, new Color(0, 0, 0, c.A * 0.6f));
        DrawString(font, at + new Vector2(-151, -1), text, HorizontalAlignment.Center, 300, size, c);
    }

    /// <summary>The gunship's marks: where it is going (a ring with wings, the velocity pipper: rounds and rockets carry that drift), every spot a mate is
    /// lasing (a diamond), and the one the pilot's guns are on (a box closing on it, a line from the crosshair, the crosshair's ring red).</summary>
    private void GunshipMarks(Camera3D cam, Vector2 size, float t)
    {
        Vector2 mid = size / 2;
        if (Gunship == 1 && CraftVelocity.Length() > 3)
        {
            Vector3 ahead = cam.GlobalPosition + CraftVelocity.Normalized() * 400;
            if (!Behind(ahead))
            {
                Vector2 v = Screen(ahead);
                DrawArc(v, 9, 0, Mathf.Tau, 24, Green, 2, true);
                DrawLine(v + new Vector2(-9, 0), v + new Vector2(-20, 0), Green, 2);
                DrawLine(v + new Vector2(9, 0), v + new Vector2(20, 0), Green, 2);
                DrawLine(v + new Vector2(0, -9), v + new Vector2(0, -16), Green, 2);
            }
        }
        if (Gunship == 1)
        {
            // the guns' crosshair: off the nose, or on the lased spot they snap to; the small dot in the middle is where he is steering
            Vector3 aim = LockAt != Vector3.Zero ? LockAt : NoseAt + NoseDir * 800;
            if (!Behind(aim))
            {
                Vector2 g = Screen(aim);
                Color gc = LockAt != Vector3.Zero ? Red : Colors.White;
                DrawLine(g + new Vector2(-18, 0), g + new Vector2(-6, 0), gc, 2.5f); DrawLine(g + new Vector2(6, 0), g + new Vector2(18, 0), gc, 2.5f);
                DrawLine(g + new Vector2(0, -18), g + new Vector2(0, -6), gc, 2.5f); DrawLine(g + new Vector2(0, 6), g + new Vector2(0, 18), gc, 2.5f);
                if (LockAt != Vector3.Zero) DrawArc(g, 22, 0, Mathf.Tau, 32, Red, 2.5f, true);
                else
                {
                    // how near a lased spot has to be for the guns to snap to it (8 degrees off the nose)
                    float r = Mathf.Tan(Mathf.DegToRad(8)) / Mathf.Tan(Mathf.DegToRad(cam.Fov) / 2) * size.Y / 2;
                    for (int i = 0; i < 16; i++) DrawArc(g, r, i * Mathf.Tau / 16, i * Mathf.Tau / 16 + Mathf.Tau / 32, 4, new Color(1, 1, 1, 0.35f), 1.5f, true);
                }
            }
            DrawCircle(mid, 2.5f, new Color(1, 1, 1, 0.85f));
        }
        float now = Time.GetTicksMsec();
        foreach (PlayerView p in _net.Lasers)
        {
            if (p.LaserSeq <= 0 || now - p.LaserAt > 700 || Behind(p.LaserTo)) continue;
            if (LockAt != Vector3.Zero && p.LaserTo.DistanceTo(LockAt) < 3) continue;
            Vector2 s = Screen(p.LaserTo);
            Vector2[] d = [s + new Vector2(0, -8), s + new Vector2(8, 0), s + new Vector2(0, 8), s + new Vector2(-8, 0), s + new Vector2(0, -8)];
            DrawPolyline(d, Red, 2, true);
        }
        if (Gunship == 1 && LockAt != Vector3.Zero && !Behind(LockAt))
        {
            Vector2 s = Screen(LockAt);
            float r = 16 + 5 * Mathf.Sin(t * 8); // the box breathes: locked
            DrawRect(new Rect2(s - new Vector2(r, r), new Vector2(r, r) * 2), Red, false, 2.5f);
            DrawCircle(s, 3, Red);
        }
    }

    private void Brackets(Vector2 s, float r, Color c)
    {
        float k = r * 0.45f;
        foreach ((float sx, float sy) in new[] { (-1f, -1f), (1f, -1f), (-1f, 1f), (1f, 1f) })
        {
            Vector2 corner = s + new Vector2(sx * r, sy * r);
            DrawLine(corner, corner + new Vector2(-sx * k, 0), c, 2);
            DrawLine(corner, corner + new Vector2(0, -sy * k), c, 2);
        }
    }

    /// <summary>An arrow at the edge of the view, pointing the way to something off it, with a label.</summary>
    private void EdgeArrow(Camera3D cam, Vector3 target, Vector2 size, Color c, string label, Font font)
    {
        Vector3 local = cam.GlobalTransform.AffineInverse() * target;
        Vector2 dir = new Vector2(local.X, -local.Y);
        if (dir.LengthSquared() < 1e-4f) dir = new Vector2(0, 1);
        dir = dir.Normalized();
        Vector2 center = size / 2;
        float m = 60;
        float sx = dir.X == 0 ? float.MaxValue : (center.X - m) / Mathf.Abs(dir.X);
        float sy = dir.Y == 0 ? float.MaxValue : (center.Y - m) / Mathf.Abs(dir.Y);
        Vector2 at = center + dir * Mathf.Min(sx, sy);
        Vector2 n = new Vector2(-dir.Y, dir.X);
        DrawColoredPolygon(new[] { at + dir * 14, at - dir * 6 + n * 9, at - dir * 6 - n * 9 }, c);
        Text(font, at - dir * 26 + new Vector2(0, 5), label, c, 12);
    }

    /// <summary>Red at the edges of the view, fading inwards.</summary>
    private void Vignette(Vector2 size, float a)
    {
        Color edge = new(0.7f, 0, 0, a), clear = new(0.7f, 0, 0, 0);
        float b = Mathf.Min(size.X, size.Y) * 0.22f;
        Vector2 tl = Vector2.Zero, tr = new(size.X, 0), br = size, bl = new(0, size.Y);
        Vector2 itl = new(b, b), itr = new(size.X - b, b), ibr = new(size.X - b, size.Y - b), ibl = new(b, size.Y - b);
        DrawPolygon(new[] { tl, tr, itr, itl }, new[] { edge, edge, clear, clear });
        DrawPolygon(new[] { tr, br, ibr, itr }, new[] { edge, edge, clear, clear });
        DrawPolygon(new[] { br, bl, ibl, ibr }, new[] { edge, edge, clear, clear });
        DrawPolygon(new[] { bl, tl, itl, ibl }, new[] { edge, edge, clear, clear });
    }
}
