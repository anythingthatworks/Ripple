using System;
using System.IO;
using System.Linq;
using Godot;

namespace Battalion;

/// <summary>
/// Playtest tooling (not gameplay): `--log file` writes a status line every 2 s and every new battle event,
/// `--shot-every s --shot-prefix path` saves screenshots, `--quit-after s` ends the run, and `--shot file.png --shot-after s
/// [--quit-after-shots]` takes three screenshots 4 s apart. The bot itself (`--bot`) is part of the client's Ripple program.
/// </summary>
public partial class Main
{
    private string _logPath, _shotPrefix, _shotPath;
    private float _shotEvery, _quitAfter, _shotT, _logT, _shotAfter = 10;
    private int _shotN, _shots;
    private bool _quitAfterShots;
    private string _lastEvent = "";

    private void HarnessArgs(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--quit-after-shots") _quitAfterShots = true;
            if (i + 1 >= args.Length) continue;
            var v = args[i + 1];
            float F() => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture);
            if (args[i] == "--log") _logPath = v;
            if (args[i] == "--shot-every") _shotEvery = F();
            if (args[i] == "--shot-prefix") _shotPrefix = v;
            if (args[i] == "--quit-after") _quitAfter = F();
            if (args[i] == "--shot") _shotPath = v;
            if (args[i] == "--shot-after") _shotAfter = F();
        }
        if (_logPath != null) File.WriteAllText(_logPath, $"client {_name} bot '{_bot}'\n");
    }

    private void Log(string s)
    {
        if (_logPath != null) File.AppendAllText(_logPath, $"[{_clock,6:0.0}s sim {_net.SimTime,6:0}] {s}\n");
    }

    private void HarnessFrame(float dt)
    {
        if (_net.Events.Length > 0 && _net.Events[0] != _lastEvent)
        {
            foreach (var e in _net.Events.TakeWhile(e => e != _lastEvent).Reverse()) Log("event: " + e);
            _lastEvent = _net.Events[0];
        }
        _logT -= dt;
        var me = _net.Me();
        if (_logT <= 0 && me != null && _player != null)
        {
            _logT = 2;
            var veh = _net.Vehicles.Values.FirstOrDefault();
            var pos = me.Seat == 0 ? _player.GlobalPosition : _vehicle.GlobalPosition;
            var nearest = _net.Bodies.Values.Where(b => b.Alive && b.Side == 1)
                .Select(b => (b.Kind, D: new Vector2(b.X - pos.X, b.Z - pos.Z).Length())).OrderBy(x => x.D).FirstOrDefault();
            var s = _net.Sides;
            Log($"seat {(me.Seat == 0 ? "foot" : me.Seat == 1 ? "driver" : "gunner")} pos ({pos.X:0},{pos.Y:0},{pos.Z:0}) hp {me.Health:0}{(me.Down ? " DOWN" : "")} " +
                $"ifv {(veh == null ? "-" : veh.Down ? "DOWN" : $"{veh.Health:0}")} speed {(me.Seat == 1 ? _vehicle.Velocity.Length() : _player.Velocity.Length()):0.0} " +
                $"nearest enemy {(nearest.Kind == null ? "-" : $"{nearest.Kind} {nearest.D:0} m")} shots {R.GetGlobal("ShotsFired")} hits {R.GetGlobal("ShotsHit")} " +
                (s.Length == 2 ? $"| blue k{s[0].Kills} l{s[0].Losses} c{s[0].Caps} red k{s[1].Kills} l{s[1].Losses} c{s[1].Caps}" : ""));
        }
        if (_shotEvery > 0)
        {
            _shotT -= dt;
            if (_shotT <= 0)
            {
                _shotT = _shotEvery;
                var path = $"{_shotPrefix ?? "shot"}_{_shotN++:000}.png";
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
}
