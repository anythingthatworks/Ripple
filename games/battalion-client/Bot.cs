using System;
using System.IO;
using System.Linq;
using Godot;

namespace Battalion;

/// <summary>
/// A scripted player for testing: `--bot driver|gunner|rifle` plays the client through the same controls a person uses
/// (it walks, mounts, steers the IFV, aims and pulls the trigger), and `--log file`, `--shot-every s` and `--quit-after s`
/// record what happened. The driver drives the IFV toward the nearest enemy and holds at gun range; the gunner shoots the
/// nearest visible enemy body; the rifleman walks to the front and shoots. A bot that loses the vehicle fights on foot.
/// </summary>
public partial class Main
{
    private string _bot, _botLogPath, _shotPrefix;
    private float _botT, _botLogT, _shotEvery, _quitAfter, _shotT, _stuckT, _reverseT, _waitT;
    private bool _botFire, _botZoom;
    private int _botShotN, _botHits, _botShots;
    private string _lastEvent = "";
    private readonly Random _rng = new(7);

    private void BotArgs(string[] args)
    {
        for (var i = 0; i + 1 < args.Length; i++)
        {
            var v = args[i + 1];
            float F() => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture);
            if (args[i] == "--bot") _bot = v;
            if (args[i] == "--log") _botLogPath = v;
            if (args[i] == "--shot-every") _shotEvery = F();
            if (args[i] == "--shot-prefix") _shotPrefix = v;
            if (args[i] == "--quit-after") _quitAfter = F();
        }
        if (_botLogPath != null) File.WriteAllText(_botLogPath, $"bot {_bot} {_name}\n");
    }

    private void Log(string s)
    {
        if (_botLogPath != null) File.AppendAllText(_botLogPath, $"[{_clock,6:0.0}s sim {_net.SimTime,6:0}] {s}\n");
    }

    private void BotTick(float dt)
    {
        _botFire = false;
        _botZoom = false;
        if (_player == null || _terrain.Map == null) return;
        _botT += dt;
        var me = _net.Me();
        var veh = _net.Vehicles.Values.FirstOrDefault();
        if (_bot != null && me != null && !me.Down) Play(dt, me, veh);
        else { _player.BotMove = Vector2.Zero; if (_vehicle != null) _vehicle.BotDrive = false; }

        // the record
        if (_net.Events.Length > 0 && _net.Events[0] != _lastEvent)
        {
            var fresh = _net.Events.TakeWhile(e => e != _lastEvent).Reverse();
            foreach (var e in fresh) Log("event: " + e);
            _lastEvent = _net.Events[0];
        }
        _botLogT -= dt;
        if (_botLogT <= 0 && me != null)
        {
            _botLogT = 2;
            var pos = _seat == 0 ? _player.GlobalPosition : _vehicle.GlobalPosition;
            var (enemy, ed) = NearestEnemyBody(pos, 99999, false);
            var s = _net.Sides;
            Log($"seat {(_seat == 0 ? "foot" : _seat == 1 ? "driver" : "gunner")} pos ({pos.X:0},{pos.Y:0},{pos.Z:0}) hp {me.Health:0}{(me.Down ? " DOWN" : "")} " +
                $"ifv {(veh == null ? "-" : veh.Down ? "DOWN" : $"{veh.Health:0}")} speed {(_seat == 1 ? _vehicle.Speed : _player.Velocity.Length()):0.0} " +
                $"nearest enemy {(enemy == null ? "-" : $"{enemy.Kind} {ed:0} m")} shots {_botShots} hits {_botHits} " +
                (s.Length == 2 ? $"| blue k{s[0].Kills} l{s[0].Losses} c{s[0].Caps} red k{s[1].Kills} l{s[1].Losses} c{s[1].Caps}" : ""));
        }
        if (_shotEvery > 0)
        {
            _shotT -= dt;
            if (_shotT <= 0)
            {
                _shotT = _shotEvery;
                var path = $"{_shotPrefix ?? "shot"}_{_botShotN++:000}.png";
                GetViewport().GetTexture().GetImage().SavePng(path);
                Log("screenshot " + path);
            }
        }
        if (_quitAfter > 0 && _clock > _quitAfter) { Log("quit"); GetTree().Quit(); }
    }

    private void Play(float dt, PlayerView me, VehicleView veh)
    {
        var vehOk = veh != null && !veh.Down;
        if (_seat == 0)
        {
            _vehicle.BotDrive = false;
            var toVeh = _player.GlobalPosition.DistanceTo(_vehicle.GlobalPosition);
            var wantVeh = vehOk && toVeh < 150 && (_bot == "driver" ? veh.Driver < 0 : _bot == "gunner" && veh.Driver >= 0 && veh.Gunner < 0);
            if (wantVeh)
            {
                if (toVeh < 6) { _player.BotMove = Vector2.Zero; _waitT -= dt; if (_waitT <= 0) { _waitT = 1.5f; ToggleMount(); Log("pressed E to mount"); } }
                else WalkTo(_vehicle.GlobalPosition, true);
                return;
            }
            if (_bot == "gunner" && vehOk && toVeh < 150) { _player.BotMove = Vector2.Zero; return; } // wait for a driver
            Rifleman();
            return;
        }
        _player.BotMove = Vector2.Zero;
        if (_seat == 1) Drive(dt, veh);
        else Gun();
    }

    private void Rifleman()
    {
        var pos = _player.GlobalPosition;
        var (target, d) = NearestEnemyBody(pos, 350, true, softOnly: true);
        if (target != null)
        {
            _player.BotMove = Vector2.Zero;
            AimPlayer(BodyPoint(target));
            _botZoom = true;
            _botFire = true;
            return;
        }
        var (any, _) = NearestEnemyBody(pos, 99999, false);
        if (any != null) WalkTo(new Vector3(any.X, 0, any.Z), true);
        else _player.BotMove = Vector2.Zero;
    }

    private void Drive(float dt, VehicleView veh)
    {
        _vehicle.BotDrive = true;
        var pos = _vehicle.GlobalPosition;
        if (veh.Gunner < 0 && _botT < 40) { _vehicle.BotThrottle = 0; _vehicle.BotSteer = 0; return; } // wait for the gunner
        var (enemy, d) = NearestEnemyBody(pos, 99999, false);
        var goal = enemy != null ? new Vector3(enemy.X, 0, enemy.Z) : new Vector3(_terrain.Width / 2, 0, _terrain.Depth / 2);
        var hold = enemy != null && d < 450 && HasLos(pos + Vector3.Up * 3, BodyPoint(enemy));
        if (_reverseT > 0)
        {
            _reverseT -= dt;
            _vehicle.BotThrottle = -1;
            _vehicle.BotSteer = 1;
            return;
        }
        if (hold) { _vehicle.BotThrottle = 0; _vehicle.BotSteer = 0; _stuckT = 0; return; }
        var want = Mathf.Atan2(-(goal.X - pos.X), -(goal.Z - pos.Z));
        var diff = Mathf.Wrap(want - _vehicle.Rotation.Y, -Mathf.Pi, Mathf.Pi);
        _vehicle.BotSteer = Mathf.Clamp(diff * 2, -1, 1);
        _vehicle.BotThrottle = Math.Abs(diff) < 1.2f ? 1 : 0.3f;
        _stuckT = Math.Abs(_vehicle.Speed) < 1 ? _stuckT + dt : 0;
        if (_stuckT > 3) { _stuckT = 0; _reverseT = 2.5f; Log($"stuck at ({pos.X:0},{pos.Z:0}), backing up"); }
    }

    private void Gun()
    {
        var (from, _) = _vehicle.Muzzle();
        var (target, _) = NearestEnemyBody(from, 1500, true);
        if (target == null) return;
        var p = BodyPoint(target) + new Vector3((float)_rng.NextDouble() - 0.5f, (float)_rng.NextDouble() - 0.5f, 0) * 0.8f;
        // in the hull's frame: on a slope the hull tilts, and the turret turns and the gun lifts relative to it
        var d = _vehicle.Hull.GlobalBasis.Inverse() * (p - _vehicle.Turret.GlobalPosition);
        _vehicle.TurretYaw = Mathf.Atan2(-d.X, -d.Z);
        _botZoom = true;
        _vehicle.TurretPitch = Mathf.Clamp(Mathf.Atan2(d.Y, new Vector2(d.X, d.Z).Length()), -0.15f, 0.9f);
        _botFire = true;
    }

    private void WalkTo(Vector3 goal, bool sprint)
    {
        var pos = _player.GlobalPosition;
        var want = Mathf.Atan2(-(goal.X - pos.X), -(goal.Z - pos.Z));
        _player.Face(want, 0);
        _player.BotMove = new Vector2(0, 1);
        _player.BotSprint = sprint;
    }

    private void AimPlayer(Vector3 p)
    {
        var d = p - _player.Camera.GlobalPosition;
        var jitter = ((float)_rng.NextDouble() - 0.5f) * 0.01f;
        _player.Face(Mathf.Atan2(-d.X, -d.Z) + jitter, Mathf.Atan2(d.Y, new Vector2(d.X, d.Z).Length()) + jitter);
    }

    private Vector3 BodyPoint(BodyView b) => new(b.X, _terrain.HeightAt(b.X, b.Z) + (b.Kind == "Inf" ? 1.1f : 1.6f), b.Z);

    private (BodyView Body, float Dist) NearestEnemyBody(Vector3 from, float range, bool needLos, bool softOnly = false)
    {
        BodyView best = null;
        var bd = range;
        foreach (var b in _net.Bodies.Values)
        {
            if (!b.Alive || b.Side != 1 || (softOnly && b.Kind != "Inf")) continue;
            var d = new Vector2(b.X - from.X, b.Z - from.Z).Length();
            if (d >= bd) continue;
            if (needLos && !HasLos(from, BodyPoint(b))) continue;
            best = b;
            bd = d;
        }
        return (best, bd);
    }

    private bool HasLos(Vector3 a, Vector3 b)
    {
        var q = PhysicsRayQueryParameters3D.Create(a, b);
        q.Exclude = new Godot.Collections.Array<Rid> { _player.GetRid(), _vehicle.GetRid() };
        return GetWorld3D().DirectSpaceState.IntersectRay(q).Count == 0;
    }
}
