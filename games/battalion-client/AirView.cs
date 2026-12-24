using System;
using System.Collections.Generic;
using Godot;

namespace Battalion;

/// <summary>
/// The air war as the server reports it (NetAir): missiles from the off-map site (a hot glow with a smoke trail and a rising whistle), flares (white-hot
/// falling balls), and the Gepards' bursts: each burst the server reports becomes a stream of tracer rounds from the two barrels that fly out at
/// FlakSpeed (two seconds to cross the Gepard's range, sagging a little), so the sky fills with long strings of them, popping into black puffs where they end. A flak gun's
/// shells are single bright slugs that follow the gunship and burst about it in a flash and a black cloud. The pilot hears the missile site's lock as a
/// beeping tone: slow while its radar has him, fast while a missile is coming.
/// </summary>
public partial class AirView : Node3D
{
    private NetClient _net;
    private UnitsView _units;
    private Sounds _sounds;
    private Smoke _smoke;
    private readonly List<MeshInstance3D> _missiles = new(), _flares = new();
    private float _lastFlak = -1, _beep;
    // flak shells in flight as last heard of: one that is gone from the server's list has burst where it was going
    private readonly Dictionary<long, (Vector3 To, float F)> _shells = new();
    private readonly List<long> _done = new();
    private StandardMaterial3D _hot, _white;
    // Gepard rounds in flight: where from, which way (aimed above the target by the sag), how far it goes, when it left (local clock)
    private readonly List<(Vector3 From, Vector3 Dir, float Dist, float T0)> _rounds = new();
    private MultiMeshInstance3D _tracers;
    private const float FlakSpeed = 1000, FlakG = 9.8f, RoundsPerSecond = 30, StreamSeconds = 0.5f;

    public void Init(NetClient net, UnitsView units)
    {
        (_net, _units, _sounds, _smoke) = (net, units, units.SoundsNode, units.SmokeNode);
        _hot = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1, 0.6f, 0.25f), EmissionEnabled = true, Emission = new Color(1, 0.5f, 0.2f), EmissionEnergyMultiplier = 8 };
        StandardMaterial3D glow = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1, 0.5f, 0.15f), EmissionEnabled = true, Emission = new Color(1, 0.35f, 0.05f), EmissionEnergyMultiplier = 2.5f };
        _tracers = new MultiMeshInstance3D { CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, MaterialOverride = glow, ExtraCullMargin = 4000,
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, InstanceCount = 600, VisibleInstanceCount = 0,
                Mesh = new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 1, RadialSegments = 4, Rings = 1 } } };
        AddChild(_tracers);
        _white = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1, 1, 0.9f), EmissionEnabled = true, Emission = new Color(1, 1, 0.85f), EmissionEnergyMultiplier = 10 };
    }

    private MeshInstance3D Ball(List<MeshInstance3D> pool, int i, StandardMaterial3D m, float r)
    {
        while (pool.Count <= i)
        {
            MeshInstance3D b = new MeshInstance3D { Mesh = new SphereMesh { Radius = r, Height = 2 * r, RadialSegments = 8, Rings = 4 }, MaterialOverride = m, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(b);
            pool.Add(b);
        }
        return pool[i];
    }

    /// <summary>A basis that lays the unit cylinder (standing on Y) along dir: width w, length l.</summary>
    private static Basis Along(Vector3 dir, float w, float l)
    {
        Vector3 side = dir.Cross(Math.Abs(dir.Y) > 0.99f ? Vector3.Right : Vector3.Up).Normalized();
        Vector3 up = side.Cross(dir);
        return new Basis(side * w, dir * l, up * w);
    }

    public override void _Process(double delta)
    {
        if (_net == null) return;
        float dt = (float)delta;
        Vector3 eye = GetViewport().GetCamera3D()?.GlobalPosition ?? Vector3.Zero;
        float Big(Vector3 p) => Math.Max(1, eye.DistanceTo(p) / 150);
        int i = 0;
        foreach ((Vector3 p, Vector3 v, bool _) in _net.Missiles)
        {
            MeshInstance3D b = Ball(_missiles, i++, _hot, 1.2f);
            // where it is now: it flies on between messages
            float age = Math.Min(0.3f, (Godot.Time.GetTicksMsec() - _net.AirAt) / 1000f);
            b.GlobalPosition = p + v * age;
            b.Scale = Vector3.One * Big(b.GlobalPosition);
            b.Visible = true;
            _smoke.Puff(b.GlobalPosition - v.Normalized() * 3, Vector3.Up * 0.5f, 1.2f, 4, 5, new Color(0.85f, 0.85f, 0.85f, 0.6f));
        }
        for (; i < _missiles.Count; i++) _missiles[i].Visible = false;
        i = 0;
        foreach (Vector3 p in _net.FlaresBurning)
        {
            MeshInstance3D b = Ball(_flares, i++, _white, 0.8f);
            b.GlobalPosition = p;
            b.Scale = Vector3.One * Big(p);
            b.Visible = true;
            if ((Engine.GetProcessFrames() + (ulong)i) % 3 == 0) _smoke.Puff(p, Vector3.Up, 0.8f, 3, 4, new Color(0.9f, 0.9f, 0.9f, 0.5f));
        }
        for (; i < _flares.Count; i++) _flares[i].Visible = false;
        // the server started anew: its clock with it
        foreach ((Vector3 _, Vector3 _, float t) in _net.Flak) if (t < _lastFlak - 5) _lastFlak = -1;
        // Gepard bursts: each once, as a stream of rounds from two barrels a metre and a half apart
        float clock = Godot.Time.GetTicksMsec() / 1000f;
        foreach ((Vector3 from, Vector3 to, float t) in _net.Flak)
        {
            if (t <= _lastFlak) continue;
            Vector3 line = to - from;
            float dist = line.Length();
            if (dist < 1) continue;
            Vector3 fwd = line / dist;
            Vector3 side = fwd.Cross(Vector3.Up).Normalized() * 0.75f;
            float flight = dist / FlakSpeed;
            int n = (int)(RoundsPerSecond * StreamSeconds);
            for (int k = 0; k < n; k++)
            {
                // walking the stream about the target, and aiming above it by the sag so it arrives there
                Vector3 walk = new Vector3(MathF.Sin(t * 13 + k * 0.7f), MathF.Sin(t * 17 + k * 0.5f), MathF.Sin(t * 11 + k * 0.9f)) * (4 + dist * 0.004f);
                Vector3 muzzle = from + (k % 2 == 0 ? side : -side);
                Vector3 aim = to + walk + new Vector3(0, 0.5f * FlakG * flight * flight, 0) - muzzle;
                _rounds.Add((muzzle, aim.Normalized(), dist + 60, clock + k / RoundsPerSecond));
            }
            _sounds.Play("cannon", from);
        }
        // fly the rounds: drawn as stretched glowing slugs, fatter far away so a stream reads across the map; a round that is done pops
        MultiMesh mm = _tracers.Multimesh;
        int shown = 0;
        for (int r = _rounds.Count - 1; r >= 0; r--)
        {
            (Vector3 from, Vector3 dir, float dist, float t0) = _rounds[r];
            float age = clock - t0;
            if (age < 0) continue;
            float s = FlakSpeed * age;
            Vector3 p = from + dir * s + new Vector3(0, -0.5f * FlakG * age * age, 0);
            if (s >= dist)
            {
                if (r % 3 == 0) _smoke.Puff(p, Vector3.Zero, 1.5f, 4, 2.5f, new Color(0.1f, 0.1f, 0.1f, 0.7f));
                _rounds.RemoveAt(r);
                continue;
            }
            if (shown >= mm.InstanceCount) continue;
            Vector3 v = (dir * FlakSpeed + new Vector3(0, -FlakG * age, 0)).Normalized();
            float w = Math.Max(0.15f, eye.DistanceTo(p) / 350);
            float len = Math.Min(s, 11); // a third of the gap between rounds: dashes, not a beam
            mm.SetInstanceTransform(shown++, new Transform3D(Along(v, w, len), p - v * len * 0.5f));
        }
        // the flak guns' shells
        float since = Math.Min(0.3f, (Godot.Time.GetTicksMsec() - _net.AirAt) / 1000f);
        _done.Clear();
        _done.AddRange(_shells.Keys);
        foreach ((long id, Vector3 from, Vector3 to, float f0, float flight) in _net.FlakShells)
        {
            _done.Remove(id);
            if (!_shells.ContainsKey(id))
            {
                _sounds.Play("cannon", from);
                _smoke.Puff(from.Lerp(to, 6 / Math.Max(12, from.DistanceTo(to))), Vector3.Up * 2, 1, 5, 2.5f, new Color(0.75f, 0.73f, 0.7f, 0.6f));
            }
            _shells[id] = (to, f0);
            if (shown >= mm.InstanceCount) continue;
            Vector3 line = to - from;
            Vector3 p = from + line * Math.Min(1, f0 + since / flight), v = line.Normalized();
            float w = Math.Max(0.35f, eye.DistanceTo(p) / 220);
            mm.SetInstanceTransform(shown++, new Transform3D(Along(v, w, 14), p - v * 7));
        }
        foreach (long id in _done)
        {
            (Vector3 at, float f) = _shells[id];
            _shells.Remove(id);
            if (f < 0.5f) continue; // the battle was started over
            // it bursts by the gunship: within a few metres, never right in the crew's eyes
            Vector3 o = new Vector3(MathF.Sin(id * 1.7f), 0.5f + 0.5f * MathF.Sin(id * 2.9f), MathF.Cos(id * 1.7f)).Normalized() * 11;
            _units.SpawnBlast(at + o, 0, 6);
            for (int k = 0; k < 6; k++)
                _smoke.Puff(at + o + new Vector3(MathF.Sin(k * 2.1f), MathF.Cos(k * 1.3f), MathF.Sin(k * 3.7f)) * 1.5f, new Vector3(MathF.Sin(k * 2.1f), 0.3f, MathF.Cos(k * 2.1f)), 2, 7, 7, new Color(0.06f, 0.06f, 0.06f, 0.85f));
        }
        mm.VisibleInstanceCount = shown;
        foreach ((Vector3 _, Vector3 _, float t) in _net.Flak) _lastFlak = Math.Max(_lastFlak, t);
        // the pilot's lock tone
        CraftView craft = null;
        foreach (CraftView k in _net.Crafts.Values) craft = k;
        PlayerView me = _net.Me();
        bool pilot = me != null && me.Seat == 3 && craft != null;
        _beep -= dt;
        if (pilot && craft.Lock is 1 or 2 && _beep <= 0)
        {
            _beep = craft.Lock == 2 ? 0.15f : 0.6f;
            _sounds.PlayHere("beep");
        }
    }
}
