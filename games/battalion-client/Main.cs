using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Battalion;

/// <summary>
/// The client: connects to the Ripple battle server, builds the battlefield when the map arrives, and runs the local player
/// (on foot, driving, or in the turret), the cameras, the weapons and the HUD.
/// Keys: WASD move / drive, mouse look / aim, LMB fire, E mount or dismount, Tab overview, Esc free the mouse.
/// Command line (after --): --host 127.0.0.1 --port 7777 --name Name
/// </summary>
public partial class Main : Node3D
{
    private NetClient _net;
    private Terrain _terrain;
    private UnitsView _units;
    private PlayerController _player;
    private VehicleController _vehicle;
    private Camera3D _overview;
    private Godot.Environment _env;
    private Label _hud, _center, _events, _cross;
    private ColorRect _flash;
    private string _name = "player";
    private int _mapSeen = -1, _ownerSeen = -1, _mapSeed = int.MinValue;
    private int _seat;
    private bool _wasDown, _overviewOn, _spawned;
    private float _sendT, _fireCool, _hitMarkT, _lastHealth = 100, _clock;
    private string _note = "";
    private float _noteT;
    private string _shotPath;
    private float _shotAfter = 10;
    private int _shots;

    public override void _Ready()
    {
        string host = "127.0.0.1";
        var port = 7777;
        var args = OS.GetCmdlineUserArgs();
        for (var i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--host") host = args[i + 1];
            if (args[i] == "--port") port = int.Parse(args[i + 1]);
            if (args[i] == "--name") _name = args[i + 1];
            if (args[i] == "--shot") _shotPath = args[i + 1];
            if (args[i] == "--shot-after") _shotAfter = float.Parse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture);
            if (args[i] == "--overview") _overviewOn = args[i + 1] == "1";
        }
        if (_name == "player") _name = "player" + (int)(Time.GetTicksMsec() % 1000);
        _net = new NetClient(host, port);
        BotArgs(args);

        var env = _env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = new ProceduralSkyMaterial() },
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightEnergy = 0.35f,
            FogEnabled = true,
            FogDensity = 0.00012f,
            FogLightColor = new Color(0.62f, 0.68f, 0.76f),
            FogSkyAffect = 0.3f,
            TonemapMode = Godot.Environment.ToneMapper.Aces,
            TonemapExposure = 0.9f,
        };
        AddChild(new WorldEnvironment { Environment = env });
        AddChild(new DirectionalLight3D { Rotation = new Vector3(-0.75f, 0.6f, 0), ShadowEnabled = true, DirectionalShadowMaxDistance = 250, LightEnergy = 0.85f });

        _terrain = new Terrain();
        AddChild(_terrain);
        _units = new UnitsView();
        AddChild(_units);
        _units.Init(_terrain, _net);
        _overview = new Camera3D { Far = 9000, Fov = 60 };
        AddChild(_overview);
        _overview.Current = true;
        BuildHud();
    }

    private void BuildHud()
    {
        var layer = new CanvasLayer();
        AddChild(layer);
        _flash = new ColorRect { Color = new Color(1, 0, 0, 0), AnchorRight = 1, AnchorBottom = 1, MouseFilter = Control.MouseFilterEnum.Ignore };
        layer.AddChild(_flash);
        _hud = new Label { Position = new Vector2(12, 8) };
        _hud.AddThemeFontSizeOverride("font_size", 16);
        _hud.AddThemeColorOverride("font_outline_color", Colors.Black);
        _hud.AddThemeConstantOverride("outline_size", 4);
        layer.AddChild(_hud);
        _events = new Label { AnchorTop = 1, AnchorBottom = 1, Position = new Vector2(12, -190) };
        _events.AddThemeFontSizeOverride("font_size", 14);
        _events.AddThemeColorOverride("font_outline_color", Colors.Black);
        _events.AddThemeConstantOverride("outline_size", 4);
        layer.AddChild(_events);
        _cross = new Label { Text = "+", AnchorLeft = 0.5f, AnchorTop = 0.5f, AnchorRight = 0.5f, AnchorBottom = 0.5f, Position = new Vector2(-6, -14) };
        _cross.AddThemeFontSizeOverride("font_size", 26);
        layer.AddChild(_cross);
        _center = new Label { AnchorLeft = 0.5f, AnchorTop = 0.4f, AnchorRight = 0.5f, AnchorBottom = 0.4f, Position = new Vector2(-200, 0), Size = new Vector2(400, 40), HorizontalAlignment = HorizontalAlignment.Center };
        _center.AddThemeFontSizeOverride("font_size", 28);
        _center.AddThemeColorOverride("font_outline_color", Colors.Black);
        _center.AddThemeConstantOverride("outline_size", 6);
        layer.AddChild(_center);
    }

    public override void _ExitTree() => _net?.Stop();

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseButton mb && mb.Pressed && Input.MouseMode != Input.MouseModeEnum.Captured)
        {
            Input.MouseMode = Input.MouseModeEnum.Captured;
            _fireCool = 0.3f; // the click that captures the mouse does not fire
            return;
        }
        if (e is InputEventKey k && k.Pressed && !k.Echo)
        {
            if (k.Keycode == Key.Escape) Input.MouseMode = Input.MouseModeEnum.Visible;
            if (k.Keycode == Key.Tab) _overviewOn = !_overviewOn;
            if (k.Keycode == Key.E) ToggleMount();
        }
        if (e is InputEventMouseMotion mm && Input.MouseMode == Input.MouseModeEnum.Captured && !_overviewOn)
        {
            if (_seat == 0 && _player != null) _player.Look(mm.Relative);
            else if (_seat == 2 && _vehicle != null) _vehicle.Aim(mm.Relative);
            else if (_seat == 1 && _vehicle != null) _vehicle.ChaseLook(mm.Relative);
        }
    }

    private void ToggleMount()
    {
        if (_player == null || _vehicle == null) return;
        if (_seat != 0) { _net.SendAction("dismount"); return; }
        if (_player.GlobalPosition.DistanceTo(_vehicle.GlobalPosition) < 8 && _vehicle.UnitId >= 0) _net.SendAction("mount", _vehicle.UnitId);
        else Note("get closer to the vehicle to mount (E)");
    }

    /// <summary>Right mouse button: aim down the sights (rifle) or the gunner's magnified sight.</summary>
    private void Zoom(float dt)
    {
        var on = _botZoom || (Input.MouseMode == Input.MouseModeEnum.Captured && Input.IsMouseButtonPressed(MouseButton.Right));
        if (_player != null) _player.Camera.Fov = Mathf.Lerp(_player.Camera.Fov, on && _seat == 0 ? 30 : 75, Math.Min(1, dt * 14));
        if (_vehicle != null) _vehicle.GunnerCam.Fov = Mathf.Lerp(_vehicle.GunnerCam.Fov, on && _seat == 2 ? 18 : 55, Math.Min(1, dt * 14));
    }

    private void Note(string s) { _note = s; _noteT = 2.5f; }

    public override void _Process(double delta)
    {
        var dt = (float)delta;
        _clock += dt;
        _net.Poll();
        if (_net.Map != null && _mapSeen != _net.MapVersion)
        {
            _mapSeen = _net.MapVersion;
            if (_net.Map.Seed != _mapSeed || _terrain.Map == null)
            {
                _mapSeed = _net.Map.Seed;
                _terrain.Build(_net.Map);
                SpawnLocal();
            }
            else
            {
                _terrain.Map = _net.Map;
                _terrain.BuildTrees();
            }
            _ownerSeen = -1;
        }
        if (_terrain.Map == null) { _hud.Text = $"Battalion - {_net.Status}"; return; }
        if (_ownerSeen != _net.OwnerVersion) { _ownerSeen = _net.OwnerVersion; _terrain.UpdateOwners(_net.Owner); }

        var me = _net.Me();
        var veh = _net.Vehicles.Values.FirstOrDefault();
        if (veh != null) { _vehicle.UnitId = veh.Id; _vehicle.SetNet(veh); }
        var seat = me?.Seat ?? 0;
        if (seat != _seat) ChangeSeat(seat);
        var down = me?.Down ?? false;
        if (down && !_wasDown) { if (_seat != 0) ChangeSeat(0); _player.Controlled = false; }
        if (!down && _wasDown) { Respawn(); }
        _wasDown = down;
        if (me != null)
        {
            if (me.Health < _lastHealth - 0.5f) _flash.Color = new Color(1, 0, 0, Math.Min(0.6f, (_lastHealth - me.Health) / 60f + 0.15f));
            _lastHealth = me.Health;
        }
        _flash.Color = _flash.Color with { A = Math.Max(0, _flash.Color.A - dt) };

        Zoom(dt);
        Fire(dt);
        SendState(dt);
        UpdateCameras();
        UpdateHud(me, veh, down);
        BotTick(dt);
        if (_shotPath != null && _clock > _shotAfter + _shots * 4 && _shots < 3)
        {
            var img = GetViewport().GetTexture().GetImage();
            img.SavePng(_shotPath.Replace(".png", $"_{_shots}.png"));
            GD.Print($"screenshot {_shots}: bodies {_net.Bodies.Count} units {_net.Units.Count} players {_net.Players.Count} t={_net.SimTime}");
            _shots++;
            if (_shots == 3 && OS.GetCmdlineUserArgs().Contains("--quit-after-shots")) GetTree().Quit();
        }
    }

    private void SpawnLocal()
    {
        if (!_spawned)
        {
            _player = new PlayerController();
            AddChild(_player);
            _vehicle = new VehicleController();
            AddChild(_vehicle);
            _vehicle.Init(_terrain);
            _spawned = true;
        }
        Respawn();
    }

    private void Respawn()
    {
        var m = _net.Map;
        var x = m.StartX - 6 + (_net.MyId % 4) * 3;
        var z = m.StartZ + 8;
        _player.GlobalPosition = new Vector3(x, _terrain.HeightAt(x, z) + 1.0f, z);
        _player.Velocity = Vector3.Zero;
        _player.Controlled = true;
        _lastHealth = 100;
    }

    private void ChangeSeat(int seat)
    {
        _seat = seat;
        _vehicle.LocalDriver = seat == 1;
        _vehicle.LocalGunner = seat == 2;
        if (seat == 0)
        {
            var p = _vehicle.GlobalPosition + _vehicle.Transform.Basis.X * 3.5f;
            _player.GlobalPosition = new Vector3(p.X, _terrain.HeightAt(p.X, p.Z) + 1f, p.Z);
            _player.Visible = true;
            _player.ProcessMode = ProcessModeEnum.Inherit;
            _player.CollisionLayer = 1;
            Note("on foot");
        }
        else
        {
            _player.Visible = false;
            _player.ProcessMode = ProcessModeEnum.Disabled;
            _player.CollisionLayer = 0;
            Note(seat == 1 ? "driving: W/S throttle, A/D steer, Space brake, E to get out" : "gunner: mouse aims, LMB fires the 25 mm, E to get out");
        }
    }

    private void UpdateCameras()
    {
        if (_overviewOn || _player == null)
        {
            // the whole battlefield, seen from above its south edge, without haze
            var c = new Vector3(_terrain.Width / 2, 0, _terrain.Depth / 2);
            var reach = Math.Max(_terrain.Width / 1.7f, _terrain.Depth);
            _overview.GlobalPosition = c + new Vector3(0, reach * 0.95f, reach * 0.55f);
            _overview.LookAt(c + new Vector3(0, 0, reach * 0.05f), Vector3.Up);
            _overview.Current = true;
            _env.FogEnabled = false;
            _units.Overview = true;
            return;
        }
        _env.FogEnabled = true;
        _units.Overview = false;
        if (_seat == 0) _player.Camera.Current = true;
        else if (_seat == 1) _vehicle.ChaseCam.Current = true;
        else _vehicle.GunnerCam.Current = true;
    }

    private void SendState(float dt)
    {
        _sendT -= dt;
        if (_sendT > 0 || _player == null) return;
        _sendT = 1f / 30;
        if (_seat == 0)
            _net.SendState(_name, _player.GlobalPosition, _player.Velocity, _player.Yaw, _player.Pitch, 0, 0);
        else if (_seat == 1)
            _net.SendState(_name, _vehicle.GlobalPosition, _vehicle.Velocity, _vehicle.Yaw, 0, 0, 0);
        else
            _net.SendState(_name, _vehicle.GlobalPosition, Vector3.Zero, _vehicle.Yaw, 0, _vehicle.TurretYaw, _vehicle.TurretPitch);
    }

    private void Fire(float dt)
    {
        _fireCool -= dt;
        _hitMarkT -= dt;
        if (_player == null || _overviewOn || _wasDown) return;
        var pull = _botFire || (Input.MouseMode == Input.MouseModeEnum.Captured && Input.IsMouseButtonPressed(MouseButton.Left));
        if (!pull || _fireCool > 0 || _seat == 1) return;
        _botShots++;
        var cannon = _seat == 2;
        _fireCool = cannon ? 0.35f : 0.13f;
        Vector3 origin, dir;
        if (cannon) (origin, dir) = _vehicle.Muzzle();
        else
        {
            var cam = _player.Camera.GlobalTransform;
            origin = cam.Origin;
            dir = -cam.Basis.Z;
        }
        var range = cannon ? 1600f : 700f;
        var space = GetWorld3D().DirectSpaceState;
        var q = PhysicsRayQueryParameters3D.Create(origin, origin + dir * range);
        q.Exclude = new Godot.Collections.Array<Rid> { _player.GetRid(), _vehicle.GetRid() };
        var hit = space.IntersectRay(q);
        var wallDist = hit.Count > 0 ? origin.DistanceTo((Vector3)hit["position"]) : range;
        var (body, dist) = _units.RayHit(origin, dir, wallDist, 0);
        var end = origin + dir * (body >= 0 ? dist : wallDist);
        _units.LocalTracer(origin + dir * 1.5f, end, cannon);
        var targets = new HashSet<int>();
        if (body >= 0 && !cannon && _net.Bodies.TryGetValue(body, out var hb) && hb.Kind is "Tank" or "Art" or "Ifv")
        {
            // a rifle bullet does nothing to armour: no hit marker, a hint instead
            if (_noteT <= 0) Note("rifle rounds bounce off armour");
            body = -1;
        }
        if (body >= 0) targets.Add(body);
        if (cannon)
        {
            // 25 mm high explosive: soldiers within 4 m of the impact are hit too
            foreach (var b in _net.Bodies.Values)
                if (b.Alive && b.Side != 0 && b.Kind == "Inf" && new Vector2(b.X - end.X, b.Z - end.Z).Length() < 4) targets.Add(b.Id);
        }
        foreach (var t in targets) _net.SendAction(cannon ? "cannon" : "hit", t);
        if (targets.Count > 0) { _hitMarkT = 0.25f; _botHits++; }
    }

    private void UpdateHud(PlayerView me, VehicleView veh, bool down)
    {
        var sides = _net.Sides;
        string Side(int i, string name) => i < sides.Length ? $"{name}: kills {sides[i].Kills} losses {sides[i].Losses} captures {sides[i].Caps} supply {sides[i].Supply:0}" : "";
        var seatName = _seat == 0 ? "on foot" : _seat == 1 ? "DRIVING" : "GUNNER";
        var nearVeh = _seat == 0 && _player != null && _vehicle != null && _player.GlobalPosition.DistanceTo(_vehicle.GlobalPosition) < 8;
        var friendly = _net.Units.Values.Count(u => u.Side == 0 && u.Kind != "Log");
        var enemy = _net.Units.Values.Count(u => u.Side == 1 && u.Kind != "Log");
        _hud.Text =
            $"BATTALION   battle time {_net.SimTime:0}s   {(_net.Winner >= 0 ? (_net.Winner == 0 ? "BLUE WINS" : "RED WINS") : "")}\n" +
            $"{Side(0, "Blue")}  ({friendly} platoons)\n{Side(1, "Red")}  ({enemy} platoons)\n" +
            $"health {(me?.Health ?? 100):0}   {seatName}" + (veh != null ? (veh.Down ? "   IFV DESTROYED (back soon)" : $"   IFV {Math.Max(0, veh.Health):0}%") : "") +
            (nearVeh ? "   [E] mount" : "") + $"\n{_net.Status}   Tab overview   Esc mouse";
        _events.Text = string.Join("\n", _net.Events.Take(8));
        _cross.Text = _hitMarkT > 0 ? "x" : "+";
        _cross.Modulate = _hitMarkT > 0 ? new Color(1, 0.3f, 0.3f) : Colors.White;
        _noteT -= (float)GetProcessDeltaTime();
        _center.Text = down ? "DOWN - respawning" : _noteT > 0 ? _note : "";
    }
}
