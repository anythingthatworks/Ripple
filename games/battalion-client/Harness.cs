using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;

namespace Battalion;

/// <summary>
/// Playtest tooling (not gameplay): `--log file` writes a status line every 2 s and every new battle event,
/// `--shot-every s --shot-prefix path` saves screenshots, `--quit-after s` ends the run, and `--shot file.png --shot-after s
/// [--quit-after-shots]` takes three screenshots 4 s apart, `--watch-fight 1` points a camera along the closest
/// pair of enemies (where rounds fly), and `--hitboxes 1` draws the hit boxes. The bot itself (`--bot`) is part of the client's Ripple program.
/// </summary>
public partial class Main
{
    private string _logPath, _shotPrefix, _shotPath;
    private float _shotEvery, _quitAfter, _shotT, _logT, _shotAfter = 10;
    private int _shotN, _shots;
    private bool _quitAfterShots, _watchFight, _showHitboxesAtStart;
    private Camera3D _watchCam;
    private Vector3 _watchAt, _watchFrom;
    private float _watchT;
    private float _spectateAt = -1, _pickAt = -1;
    private float _vistaAt = -1, _gunAt = -1;
    private bool _watchRiders, _watchWreck, _watchFlak;
    private bool _strategyAtStart;
    private float _ovStartZoom = 1;
    private int _ovStartHex = -1;
    private string _lastEvent = "";

    private void HarnessArgs(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--quit-after-shots") _quitAfterShots = true;
            if (i + 1 >= args.Length) continue;
            string v = args[i + 1];
            float F() => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture);
            if (args[i] == "--log") _logPath = v;
            if (args[i] == "--shot-every") _shotEvery = F();
            if (args[i] == "--shot-prefix") _shotPrefix = v;
            if (args[i] == "--quit-after") _quitAfter = F();
            if (args[i] == "--shot") _shotPath = v;
            if (args[i] == "--shot-after") _shotAfter = F();
            if (args[i] == "--watch-fight") _watchFight = v == "1";
            if (args[i] == "--watch-riders") _watchRiders = v == "1";
            if (args[i] == "--watch-wreck") _watchWreck = v == "1";
            if (args[i] == "--watch-trench") _watchTrench = v == "1";
            if (args[i] == "--watch-rocket") _watchRocket = v == "1";
            if (args[i] == "--hitboxes") _showHitboxesAtStart = v == "1";
            if (args[i] == "--spectate") _spectateAt = F();
            if (args[i] == "--pick") _pickAt = F();
            if (args[i] == "--vista") _vistaAt = F();
            if (args[i] == "--watch-gun") _gunAt = F();
            if (args[i] == "--watch-flak") _watchFlak = v == "1";
            if (args[i] == "--watch-gepard") _gepardAt = F();
            if (args[i] == "--watch-gun") { _gepardAt = F(); _watchKind = "Art"; } // a flak gun
            if (args[i] == "--watch-heron") _heronAt = F();
            if (args[i] == "--watch-mates") _matesAt = F();
            if (args[i] == "--watch-town") _townAt = F();
            if (args[i] == "--watch-sky") _skyAt = F();
            if (args[i] == "--watch-escort") _escortAt = F();
            if (args[i] == "--watch-inside") _insideAt = F();
            if (args[i] == "--strategy") _strategyAtStart = v == "1";
            if (args[i] == "--ov-zoom") _ovStartZoom = F();
            if (args[i] == "--ov-hex") _ovStartHex = int.Parse(v);
        }
        if (_logPath != null) File.WriteAllText(_logPath, $"client {_name} bot '{_bot}'\n");
    }

    private void Log(string s)
    {
        if (_logPath != null) File.AppendAllText(_logPath, $"[{_clock,6:0.0}s sim {_net.SimTime,6:0}] {s}\n");
    }

    private void HarnessFrame(float dt)
    {
        if (_watchFight) WatchFight(dt);
        if (_watchRiders) WatchRiders();
        if (_watchWreck) WatchWreck();
        if (_watchTrench || _watchRocket) WatchSoldiers(dt);
        if (_spectateAt >= 0 && _clock > _spectateAt && _terrain?.Map != null && _net.Bodies.Count > 0) { _spectateAt = -1; SpectateFight(); }
        if (_vistaAt >= 0 && _clock > _vistaAt && _terrain?.Map != null) { _vistaAt = -1; Vista(); }
        if (_gunAt >= 0 && _clock > _gunAt && _terrain?.Map != null && _net.Gun != null) { _gunAt = -1; WatchGun(); }
        if (_pickAt >= 0 && _clock > _pickAt && _spectator.Active) { _pickAt = -1; PickNearestRed(); }
        if (_watchFlak && _net.Flak.Count > 0 && _terrain?.Map != null) { _watchFlak = false; WatchFlak(); }
        if (_gepardAt >= 0 && _clock > _gepardAt && _terrain?.Map != null) WatchGepard();
        if (_escortAt >= 0 && _clock > _escortAt && _net.Escort is EscortInfo esc && esc.P != Vector3.Zero)
        {
            Vector3 back = new Vector3(-Mathf.Sin(esc.Yaw), 0, Mathf.Cos(esc.Yaw));
            Vector3 look = esc.Engaging ? esc.Aim : esc.P + new Vector3(Mathf.Sin(esc.Yaw), -0.4f, -Mathf.Cos(esc.Yaw)) * 40;
            _spectator.Enter(new Transform3D(Basis.Identity, esc.P + back * 30 + new Vector3(0, 10, 0)).LookingAt(look, Vector3.Up));
        }
        if (_skyAt >= 0 && _clock > _skyAt && _terrain?.Map != null && _player != null && _terrain.TownView(_player.GlobalPosition.X, _player.GlobalPosition.Z, false, true) is Transform3D skyView) { _skyAt = -1; _spectator.Enter(skyView); }
        foreach (bool inside in new[] { false, true })
        {
            ref float when = ref inside ? ref _insideAt : ref _townAt;
            if (when < 0 || _clock <= when || _terrain?.Map == null || _player == null) continue;
            when = -1;
            if (_terrain.TownView(_player.GlobalPosition.X, _player.GlobalPosition.Z, inside) is Transform3D view) { _spectator.Enter(view); Log(inside ? "inside a house" : "watching a town"); }
        }
        if (_matesAt >= 0 && _clock > _matesAt)
        {
            System.Collections.Generic.List<PlayerView> others = _net.Players.Values.Where(p => p.Client != _net.MyId && p.Seat == 0 && !p.Down).ToList();
            if (others.Any(p => p.Kit == "shield")) others = others.Where(p => p.Kit == "shield").Take(1).ToList(); // a dome, if there is one
            if (others.Count > 0)
            {
                _matesAt = -1;
                Vector3 mid = new Vector3(others.Average(p => p.X), others.Average(p => p.Y), others.Average(p => p.Z));
                float yaw = others[0].Yaw;
                Vector3 fwd = new Vector3(Mathf.Sin(yaw), 0, -Mathf.Cos(yaw));
                _spectator.Enter(new Transform3D(Basis.Identity, mid + fwd * 9 + new Vector3(0, 2.2f, 0)).LookingAt(mid + new Vector3(0, 1, 0), Vector3.Up));
                Log("watching the mates");
            }
        }
        if (_heronAt >= 0 && _clock > _heronAt && _units.Craft != null && _units.Craft.Visible)
        {
            _heronAt = -1;
            Vector3 p = _units.Craft.GlobalPosition;
            _spectator.Enter(new Transform3D(Basis.Identity, p + new Vector3(22, 9, 26)).LookingAt(p + new Vector3(0, 3, 0), Vector3.Up));
            Log("watching the gunship");
        }
        if (_net.Events.Length > 0 && _net.Events[0] != _lastEvent)
        {
            foreach (string e in _net.Events.TakeWhile(e => e != _lastEvent).Reverse()) Log("event: " + e);
            _lastEvent = _net.Events[0];
        }
        _logT -= dt;
        PlayerView me = _net.Me();
        if (_logT <= 0 && me != null && _player != null)
        {
            _logT = 2;
            Log("perf: " + Perf.Read(2));
            VehicleView veh = _net.Vehicles.Values.FirstOrDefault();
            Vector3 pos = me.Seat == 0 ? _player.GlobalPosition : me.Seat >= 3 ? _craft.GlobalPosition : _vehicle.GlobalPosition;
            (string Kind, float D) nearest = _net.Bodies.Values.Where(b => b.Alive && b.Side == 1)
                .Select(b => (b.Kind, D: new Vector2(b.X - pos.X, b.Z - pos.Z).Length())).OrderBy(x => x.D).FirstOrDefault();
            (int Kills, int Losses, int Caps)[] s = _net.Sides;
            string[] seats = ["foot", "driver", "gunner", "pilot", "gunL", "gunR", "aboard", "bench", "chin"];
            string craft = _craft.Visible ? $" craft ({_craft.GlobalPosition.X:0},{_craft.GlobalPosition.Y:0},{_craft.GlobalPosition.Z:0}) agl {_craft.Agl:0} v {_craft.Velocity.Length():0} inside ({(_inCraft ? _player.GlobalPosition - CraftController.ProxyOrigin : Vector3.Zero).X:0.0},{(_inCraft ? _player.GlobalPosition - CraftController.ProxyOrigin : Vector3.Zero).Z:0.0})" : "";
            Log($"seat {seats[Math.Clamp(me.Seat, 0, 8)]}{craft} pos ({pos.X:0},{pos.Y:0},{pos.Z:0}) hp {me.Health:0}{(me.Down ? " DOWN" : "")} " +
                $"ifv {(veh == null ? "-" : veh.Down ? "DOWN" : $"{veh.Health:0}")} speed {(me.Seat == 1 ? _vehicle.Velocity.Length() : _player.Velocity.Length()):0.0} " +
                $"nearest enemy {(nearest.Kind == null ? "-" : $"{nearest.Kind} {nearest.D:0} m")} rounds {_units.ShellsInFlight} tracers {_units.TracersDrawn} bolts {_units.BoltsDrawn} speed {_units.TimeScale:0.#} clock {_net.Clock.Mode} {_net.Clock.Cursor} shown {_units.ShownFrame:0.0} picked {_spectator.Selected} shots {R.GetGlobal("ShotsFired")} hits {R.GetGlobal("ShotsHit")} stance {R.GetGlobal("Stance")} pitch {R.GetGlobal("LookPitch")} check {R.GetGlobal("MagCheck")} mags {string.Join("/", ((System.Collections.IEnumerable)R.GetGlobal("Mags")).Cast<object>())} in {R.GetGlobal("MagIn")} sway {R.GetGlobal("Sway")} bloom {R.GetGlobal("Bloom")} " +
                (s.Length == 2 ? $"| blue k{s[0].Kills} l{s[0].Losses} c{s[0].Caps} red k{s[1].Kills} l{s[1].Losses} c{s[1].Caps}" : ""));
        }
        if (_shotEvery > 0)
        {
            _shotT -= dt;
            if (_shotT <= 0)
            {
                _shotT = _shotEvery;
                string path = $"{_shotPrefix ?? "shot"}_{_shotN++:000}.png";
                GetViewport().GetTexture().GetImage().SavePng(path);
                Log("screenshot " + path);
            }
        }
        if (_shotPath != null && _clock > _shotAfter + _shots * 4 && _shots < 3)
        {
            GetViewport().GetTexture().GetImage().SavePng(_shotPath.Replace(".png", $"_{_shots}.png"));
            _shots++;
            if (_shots == 3 && _quitAfterShots) GetTree().Quit();
        }
        if (_quitAfter > 0 && _clock > _quitAfter) { Log("quit"); GetTree().Quit(); }
    }

    /// <summary>--watch-wreck 1: a camera 25 m from the newest vehicle wreck.</summary>
    private void WatchWreck()
    {
        BodyView wreck = _net.Fallen.Values.Where(b => b.Kind != "Inf").MaxBy(b => b.FellT);
        if (_terrain?.Map == null || wreck == null) return;
        if (_watchCam == null)
        {
            _watchCam = new Camera3D { Fov = 60, Far = 6000 };
            AddChild(_watchCam);
        }
        _watchCam.GlobalPosition = new Vector3(wreck.X + 18, _terrain.HeightAt(wreck.X + 18, wreck.Z + 18) + 7, wreck.Z + 18);
        _watchCam.LookAt(new Vector3(wreck.X, _terrain.HeightAt(wreck.X, wreck.Z) + 3, wreck.Z), Vector3.Up);
        _watchCam.MakeCurrent();
    }

    /// <summary>--watch-riders 1: a camera beside a platoon's trucks with men on them; once they are off, it stays where it is, looking at them.</summary>
    private void WatchRiders()
    {
        if (_terrain?.Map == null) return;
        if (_watchCam == null)
        {
            _watchCam = new Camera3D { Fov = 60, Far = 6000 };
            AddChild(_watchCam);
        }
        BodyView man = _net.Bodies.TryGetValue(_rider, out BodyView same) ? same : _net.Bodies.Values.FirstOrDefault(b => b.Ride >= 0);
        if (man == null || _units.Locate(man.Id) is not { } p) return;
        _rider = man.Id;
        if (man.Ride >= 0)
        {
            Vector3 eye = p + new Vector3(Mathf.Sin(man.Yaw + 0.9f), 0, -Mathf.Cos(man.Yaw + 0.9f)) * 22;
            _watchCam.GlobalPosition = eye with { Y = _terrain.HeightAt(eye.X, eye.Z) + 7 };
        }
        _watchCam.LookAt(p + Vector3.Up, Vector3.Up);
        _watchCam.MakeCurrent();
    }
    private int _rider = -1;

    /// <summary>--watch-trench 1: a camera beside one trench with men in it after another, 6 s each. --watch-rocket 1: 12 m behind whoever has the launcher on his shoulder.</summary>
    private void WatchSoldiers(float dt)
    {
        if (_terrain?.Map == null) return;
        if (_watchCam == null)
        {
            _watchCam = new Camera3D { Fov = 60, Far = 6000 };
            AddChild(_watchCam);
        }
        _watchT -= dt;
        if (_watchT <= 0)
        {
            BodyView man = _watchRocket ? _net.Bodies.Values.FirstOrDefault(b => b.Arms == "Tube")
                : _net.Dugouts.Values.Where(d => d.Stage > 0).OrderBy(d => d.Tile).Select(d => _net.Bodies.Values.FirstOrDefault(b => b.Kind == "Inf" && b.Alive && new Vector2(b.X, b.Z).DistanceTo(d.Posts[d.Posts.Length / 2]) < 2)).Where(b => b != null).Skip(_watchN++ * 7).FirstOrDefault();
            if (man == null) { _watchT = _watchRocket ? 0 : 1; if (!_watchRocket) _watchN = 0; return; }
            _watchT = 6;
            Vector3 p = new Vector3(man.X, _terrain.HeightAt(man.X, man.Z), man.Z);
            float turn = man.Yaw + Mathf.Pi - 0.7f;
            Vector3 eye = p + new Vector3(Mathf.Sin(turn), 0, -Mathf.Cos(turn)) * 11;
            _watchCam.GlobalPosition = eye with { Y = Math.Max(p.Y, _terrain.HeightAt(eye.X, eye.Z)) + 4.5f };
            _watchCam.LookAt(p + new Vector3(Mathf.Sin(man.Yaw), 0.3f, -Mathf.Cos(man.Yaw)) * 2, Vector3.Up);
            Log($"watching #{man.Id} ({man.X:0},{man.Z:0}) {man.Arms} stance {man.Stance}");
        }
        _watchCam.MakeCurrent();
    }
    private bool _watchTrench, _watchRocket;
    private int _watchN;

    /// <summary>A camera 30 m behind the blue body closest to a red one, looking at the red one (picked again every 3 s).</summary>
    private void WatchFight(float dt)
    {
        if (_watchCam == null)
        {
            _watchCam = new Camera3D { Fov = 60, Far = 6000 };
            AddChild(_watchCam);
        }
        _watchT -= dt;
        if (_watchT <= 0 || (_watchT < 2 && _units.LastLaunch != null))
        {
            _watchT = 3;
            List<BodyView> blue = _net.Bodies.Values.Where(b => b.Alive && b.Side == 0).ToList();
            List<BodyView> red = _net.Bodies.Values.Where(b => b.Alive && b.Side == 1).ToList();
            float best = float.MaxValue;
            foreach (BodyView a in blue)
                foreach (BodyView b in red)
                {
                    float d = (a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z);
                    if (d < best) { best = d; _watchFrom = new Vector3(a.X, 0, a.Z); _watchAt = new Vector3(b.X, 0, b.Z); }
                }
            if (_units.LastLaunch is { } shot) { _watchFrom = shot.From; _watchAt = shot.Toward; _units.LastLaunch = null; }
        }
        if (_terrain?.Map == null) return;
        Vector3 at = new Vector3(_watchAt.X, _terrain.HeightAt(_watchAt.X, _watchAt.Z) + 2, _watchAt.Z);
        Vector3 back = (_watchFrom - _watchAt) with { Y = 0 };
        back = back.LengthSquared() < 1 ? Vector3.Back : back.Normalized();
        Vector3 from = _watchFrom + back * 30;
        _watchCam.GlobalPosition = new Vector3(from.X, _terrain.HeightAt(from.X, from.Z) + 14, from.Z);
        _watchCam.LookAt(at, Vector3.Up);
        _watchCam.MakeCurrent();
    }
}

public partial class Main
{
    /// <summary>--spectate s, and F4 in the debug camera: the debug camera, 60 m behind and 30 m above the blue body nearest a red one, facing it.</summary>
    private void SpectateFight()
    {
        List<BodyView> blue = _net.Bodies.Values.Where(b => b.Alive && b.Side == 0).ToList();
        List<BodyView> red = _net.Bodies.Values.Where(b => b.Alive && b.Side == 1).ToList();
        if (blue.Count == 0 || red.Count == 0) return;
        (BodyView a, BodyView r) = blue.SelectMany(x => red.Select(y => (x, y))).MinBy(p => (p.x.X - p.y.X) * (p.x.X - p.y.X) + (p.x.Z - p.y.Z) * (p.x.Z - p.y.Z));
        Vector3 at = new Vector3(r.X, _terrain.HeightAt(r.X, r.Z), r.Z);
        Vector3 from = new Vector3(a.X, 0, a.Z);
        Vector3 back = (from - at) with { Y = 0 };
        back = back.LengthSquared() < 1 ? Vector3.Back : back.Normalized();
        Vector3 eye = from + back * 60;
        eye.Y = _terrain.HeightAt(eye.X, eye.Z) + 30;
        _spectator.Enter(new Transform3D(Basis.Identity, eye).LookingAt(at, Vector3.Up));
        Log($"spectating from ({eye.X:0},{eye.Y:0},{eye.Z:0}) toward #{r.Id}");
    }

    /// <summary>--vista s: the debug camera high over a corner of the map, looking across it (to judge the relief).</summary>
    private void Vista()
    {
        Vector3 centre = new Vector3(_terrain.Width / 2, 0, _terrain.Depth / 2);
        centre.Y = _terrain.HeightAt(centre.X, centre.Z);
        Vector3 eye = new Vector3(_terrain.Width * 0.08f, 0, _terrain.Depth * 0.95f);
        eye.Y = _terrain.HeightAt(eye.X, eye.Z) + 120;
        _spectator.Enter(new Transform3D(Basis.Identity, eye).LookingAt(centre, Vector3.Up));
        Log($"vista from ({eye.X:0},{eye.Y:0},{eye.Z:0})");
    }

    /// <summary>--watch-gun s: the debug camera 900 m in front of the great gun, on the players' side, 60 m up, looking at it.</summary>
    private void WatchGun()
    {
        GunInfo g = _net.Gun;
        Vector3 gun = new Vector3(g.X, _terrain.HeightAt(g.X, g.Z) + 30, g.Z);
        Vector3 eye = gun + new Vector3(MathF.Sin(g.Yaw) * 900, 0, -MathF.Cos(g.Yaw) * 900) + new Vector3(250, 0, 0);
        eye.Y = _terrain.HeightAt(eye.X, eye.Z) + 60;
        _spectator.Enter(new Transform3D(Basis.Identity, eye).LookingAt(gun, Vector3.Up));
        Log($"watching the gun from ({eye.X:0},{eye.Y:0},{eye.Z:0})");
    }

    /// <summary>--watch-flak 1: at the Gepards' first burst, the debug camera beside and behind that Gepard, looking up its line of fire.</summary>
    private void WatchFlak()
    {
        (Vector3 from, Vector3 to, float _) = _net.Flak[0];
        Vector3 fwd = (to - from) with { Y = 0 };
        fwd = fwd.Normalized();
        Vector3 eye = from + fwd * (to - from).Length() * 0.25f + fwd.Cross(Vector3.Up) * 220;
        eye.Y = _terrain.HeightAt(eye.X, eye.Z) + 25;
        _spectator.Enter(new Transform3D(Basis.Identity, eye).LookingAt(from.Lerp(to, 0.55f), Vector3.Up));
        Log($"watching the flak from ({eye.X:0},{eye.Y:0},{eye.Z:0})");
    }

    /// <summary>--watch-gepard s: after s seconds, the debug camera 14 m off the first Gepard (a Red tank), a little above, looking at it.</summary>
    private float _escortAt = -1; // --watch-escort s: the debug camera follows the escort dropship from then on, from behind and above
    private float _townAt = -1, _insideAt = -1, _skyAt = -1; // --watch-sky s: over the nearest town, looking down // --watch-town s / --watch-inside s: the debug camera on the nearest town house, from the street or inside
    private float _matesAt = -1; // --watch-mates s: the debug camera in front of the other players, to see their kits
    private string _watchKind = "Tank";
    private float _gepardAt = -1, _heronAt = -1; // --watch-heron s: the debug camera off the gunship's quarter
    private void WatchGepard()
    {
        BodyView g = _net.Bodies.Values.Where(b => b.Alive && b.Side == 1 && b.Kind == _watchKind && _units.Locate(b.Id) != null).OrderBy(b => b.Id).FirstOrDefault();
        if (g == null) return;
        _gepardAt = -1;
        Vector3 p = _units.Locate(g.Id).Value;
        Vector3 eye = p + new Vector3(10, 0, 10);
        eye.Y = Mathf.Max(_terrain.HeightAt(eye.X, eye.Z), p.Y) + 5;
        _spectator.Enter(new Transform3D(Basis.Identity, eye).LookingAt(p + new Vector3(0, 2, 0), Vector3.Up));
        Log($"watching a {_watchKind} at ({p.X:0},{p.Y:0},{p.Z:0})");
    }

    /// <summary>--pick s: a left click on the red body nearest the debug camera that is in view.</summary>
    private void PickNearestRed()
    {
        Camera3D cam = _spectator.Camera;
        BodyView target = _net.Bodies.Values.Where(b => b.Alive && b.Side == 1 && _units.Locate(b.Id) is { } p && !cam.IsPositionBehind(p))
            .OrderBy(b => cam.GlobalPosition.DistanceTo(_units.Locate(b.Id).Value)).FirstOrDefault();
        if (target == null) { Log("pick: no red body in view"); return; }
        Vector2 screen = cam.UnprojectPosition(_units.Locate(target.Id).Value + Vector3.Up);
        _spectator.PickAt(screen);
        Log($"pick: clicked at ({screen.X:0},{screen.Y:0}) on #{target.Id}, selected #{_spectator.Selected}");
    }
}
