using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Godot;
using Battalion.Logic;
using Ripple.Runtime;
using Ripple.Editor;
using RKey = Ripple.Builtins.Key;
using RInput = Ripple.Builtins.InputState;
using V2 = System.Numerics.Vector2;
using V3 = System.Numerics.Vector3;
using System.Net.Http;

namespace Battalion;

/// <summary>
/// The client's host. The client's gameplay logic is a Ripple program (logic/): looking, moving, driving, seats, weapons,
/// the HUD's content, what to tell the server, and the playtesting bot. Godot keeps what is Godot's: the window and mouse
/// capture, the network transport, physics bodies and ray casts, and drawing. Every physics tick the host writes the
/// program's inputs (keys, mouse, where the bodies are, what the server said, the rays it cast), runs one instant, and
/// applies the outputs. The program's editor runs on --editor-port (default 5051): its graph, values, history and why
/// chains cover the client the way the server's editor covers the battle.
/// Command line (after --): --host 127.0.0.1 --port 7777 --name Name [--editor-port 5051] [--bot driver|gunner|rifle]
/// </summary>
public partial class Main : Node3D
{
    private NetClient _net;
    private Terrain _terrain;
    private UnitsView _units;
    private GunView _gun;
    private PlayerController _player;
    private VehicleController _vehicle;
    private CraftController _craft;
    private bool _inCraft;
    private int _craftSeat;
    private Camera3D _overview;
    private RippleTools.RippleSpectator _spectator;
    private DecisionOverlay _decisions;
    private StrategyOverlay _strategy;
    private int _inspectSent = -1;
    private Godot.Environment _env;
    private Label _hud, _center, _events, _feed, _cross;
    private ColorRect _flash;
    private string _name = "player", _bot = "", _kit = "";
    private bool _uiTest;
    private float _wheel;
    private HelmetHud _helmet;
    private HoloMap _holo;
    private float _careAt = -99, _dragAt = -99, _spotAt = -99, _drawAt = -99, _uiAt = -99;
    private string _host = "127.0.0.1";
    private int _serverEditorPort = 5050;
    private static readonly System.Net.Http.HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(2) };
    private static readonly float[] ServerSpeeds = [0.25f, 0.5f, 1, 2, 4, 8];
    private float _askedSpeed = 1;
    private string _toast = "";
    private float _toastT = -99;
    private void Toast(string s) => (_toast, _toastT) = (s, _clock);
    private int _mapSeen = -1, _ownerSeen = -1, _mapSeed = int.MinValue, _serverSeen = -1, _editorPort = 5051;
    private int _dugoutsSeen = -1, _dugoutsMap = int.MinValue;
    private bool _spawned, _waterSent, _forceOverview;
    private float _clock, _sendT;

    // the client program
    private ProgramHost _logic;
    private EditorServer _editor;
    private RippleRuntime R => _logic.Runtime;
    private RInput _keys = RInput.Empty;
    private Vector2 _mouseDelta;
    private bool _inOverview, _ovSet, _ovDrag;
    private Vector3 _ovFocus;
    private float _ovZoom = 1;
    private ImmutableArray<RayHit> _answers = ImmutableArray<RayHit>.Empty;
    private float _teleportAt = -99, _mountAt = -99, _craftAt = -99, _hitsAt = -99, _laserAt = -99, _tracersAt = -99, _spendAt = -99;
    private bool _wasLasing;
    private HudView _hudView = new("", "", false, 0, "");
    private CameraCmd _camera = new("overview", 75, 55, 0);

    public override void _Ready()
    {
        string host = "127.0.0.1";
        int port = 7777;
        string[] args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--host") host = args[i + 1];
            if (args[i] == "--port") port = int.Parse(args[i + 1]);
            if (args[i] == "--name") _name = args[i + 1];
            if (args[i] == "--bot") _bot = args[i + 1];
            if (args[i] == "--kit") _kit = args[i + 1];
            if (args[i] == "--ui-test") _uiTest = args[i + 1] == "1";
            if (args[i] == "--editor-port") _editorPort = int.Parse(args[i + 1]);
            if (args[i] == "--server-editor-port") _serverEditorPort = int.Parse(args[i + 1]);
            if (args[i] == "--overview") _forceOverview = args[i + 1] == "1";
        }
        if (_name == "player") _name = "player" + (int)(Time.GetTicksMsec() % 1000);
        _host = host;
        HarnessArgs(args);
        _net = new NetClient(host, port);

        Godot.Environment env = _env = new Godot.Environment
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
            GlowEnabled = true, // rounds in flight glow
            GlowIntensity = 0.9f,
            GlowHdrThreshold = 1.2f,
        };
        AddChild(new WorldEnvironment { Environment = env });
        AddChild(new DirectionalLight3D { Rotation = new Vector3(-0.75f, 0.6f, 0), ShadowEnabled = true, DirectionalShadowMaxDistance = 250, LightEnergy = 0.85f });

        _terrain = new Terrain();
        AddChild(_terrain);
        _units = new UnitsView();
        AddChild(_units);
        _units.Init(_terrain, _net);
        _units.ShowHitboxes = _showHitboxesAtStart;
        _gun = new GunView();
        AddChild(_gun);
        _gun.Init(_terrain, _units.SoundsNode, _units.SmokeNode);
        AirView air = new AirView();
        AddChild(air);
        air.Init(_net, _units);
        EscortView escort = new EscortView();
        AddChild(escort);
        escort.Init(_net, _terrain, _units.SmokeNode);
        DrillView drills = new DrillView();
        AddChild(drills);
        drills.Init(_net, _terrain);
        LaserView lasers = new LaserView();
        AddChild(lasers);
        lasers.Init(_net, _terrain);
        // F1: the debug camera (fly, pick entities for the server's editor, run its clock)
        _spectator = new RippleTools.RippleSpectator
        {
            EditorUrl = $"http://{_host}:{_serverEditorPort}",
            Pick = (o, dir) => _units.Pick(o, dir),
            Locate = id => _units.Locate(id),
            Describe = id => _net.Units.TryGetValue(_net.Bodies.TryGetValue(id, out BodyView b) ? b.Platoon : id, out UnitView u) ? $"{u.Name}  {u.Ammo}" : "",
            Clock = () => (_net.Clock.Cursor, _net.Clock.Running, _net.Clock.Speed),
        };
        AddChild(_spectator);
        _decisions = new DecisionOverlay();
        AddChild(_decisions);
        // F2: the strategy layer, the points worth fighting over and the positions around them
        _strategy = new StrategyOverlay();
        AddChild(_strategy);
        _strategy.Init(_net, _terrain);
        if (_strategyAtStart) _strategy.CallDeferred(StrategyOverlay.MethodName.Toggle);
        _overview = new Camera3D { Far = 9000, Fov = 60 };
        AddChild(_overview);
        _overview.Current = true;
        BuildHud();
        StartLogic();
    }

    /// <summary>Loads the client program (hot-reloaded when its files change) and its editor.</summary>
    private void StartLogic()
    {
        Embedding.UseSharedFrameworks();
        _logic = ProgramHost.Load(ProjectSettings.GlobalizePath("res://logic"), new RuntimeOptions { DeltaTime = 1f / 60, RunSeed = 0 });
        _logic.StartWatching();
        _logic.Reloaded += r => GD.Print(r.Success ? $"logic reloaded (v{r.Version})" : "logic reload failed:\n" + string.Join("\n", r.Diagnostics.Where(d => d.IsError)));
        if (_editorPort > 0)
        {
            try
            {
                _editor = EditorServer.StartAsync(_logic, _editorPort).GetAwaiter().GetResult();
                GD.Print($"client logic editor: {_editor.Url}");
            }
            catch (Exception e) { GD.Print($"no editor for the client logic (port {_editorPort}): {e.GetBaseException().Message}"); }
        }
    }

    private void BuildHud()
    {
        CanvasLayer layer = new CanvasLayer();
        AddChild(layer);
        _flash = new ColorRect { Color = new Color(1, 0, 0, 0), AnchorRight = 1, AnchorBottom = 1, MouseFilter = Control.MouseFilterEnum.Ignore };
        layer.AddChild(_flash);
        _helmet = new HelmetHud();
        layer.AddChild(_helmet);
        _helmet.Init(_net, _units, _terrain);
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
        _feed = new Label { AnchorLeft = 1, AnchorRight = 1, OffsetLeft = -460, OffsetRight = -14, OffsetTop = 10, HorizontalAlignment = HorizontalAlignment.Right };
        _feed.AddThemeFontSizeOverride("font_size", 17);
        _feed.AddThemeColorOverride("font_color", new Color(1f, 0.82f, 0.78f));
        _feed.AddThemeColorOverride("font_outline_color", Colors.Black);
        _feed.AddThemeConstantOverride("outline_size", 5);
        layer.AddChild(_feed);
        _cross = new Label { Text = "+", AnchorLeft = 0.5f, AnchorTop = 0.5f, AnchorRight = 0.5f, AnchorBottom = 0.5f, Position = new Vector2(-6, -14) };
        _cross.AddThemeFontSizeOverride("font_size", 26);
        layer.AddChild(_cross);
        _center = new Label { AnchorLeft = 0.5f, AnchorTop = 0.4f, AnchorRight = 0.5f, AnchorBottom = 0.4f, Position = new Vector2(-300, 0), Size = new Vector2(600, 40), HorizontalAlignment = HorizontalAlignment.Center };
        _center.AddThemeFontSizeOverride("font_size", 28);
        _center.AddThemeColorOverride("font_outline_color", Colors.Black);
        _center.AddThemeConstantOverride("outline_size", 6);
        layer.AddChild(_center);
    }

    public override void _ExitTree()
    {
        _net?.Stop();
        _editor?.StopAsync().Wait(1000);
        _logic?.Dispose();
    }

    // ------------------------------------------------------------------ the window's input (Godot's business)

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey f1 && f1.Pressed && !f1.Echo && f1.Keycode == Key.F1) { ToggleSpectator(); return; }
        if (e is InputEventKey f2 && f2.Pressed && !f2.Echo && f2.Keycode == Key.F2) { _strategy.Toggle(); return; }
        if (e is InputEventKey f4 && f4.Pressed && !f4.Echo && f4.Keycode == Key.F4) { ToTheFight(); return; }
        if (_spectator.Active) return; // the debug camera has the mouse and keys
        if (OverviewInput(e)) return;
        if (e is InputEventMouseButton mb && mb.Pressed && Input.MouseMode != Input.MouseModeEnum.Captured && _bot == "")
        {
            Input.MouseMode = Input.MouseModeEnum.Captured;
            return;
        }
        if (e is InputEventKey k && k.Pressed && !k.Echo && k.Keycode == Key.Escape) Input.MouseMode = Input.MouseModeEnum.Visible;
        if (e is InputEventKey f3 && f3.Pressed && !f3.Echo && f3.Keycode == Key.F3) _units.ShowHitboxes = !_units.ShowHitboxes; // draw every hit box
        if (e is InputEventKey f5 && f5.Pressed && !f5.Echo && (f5.Keycode == Key.F5 || f5.Keycode == Key.F6)) StepServerSpeed(f5.Keycode == Key.F6 ? 1 : -1);
        if (e is InputEventMouseMotion mm) _mouseDelta += mm.Relative;
        if (e is InputEventMouseButton wb && wb.Pressed && !_inOverview && (wb.ButtonIndex == MouseButton.WheelUp || wb.ButtonIndex == MouseButton.WheelDown))
            _wheel += wb.ButtonIndex == MouseButton.WheelUp ? 1 : -1; // the hologram map's zoom
    }

    private static readonly (RKey Ripple, Key Godot)[] KeyMap = BuildKeyMap();

    private static (RKey, Key)[] BuildKeyMap()
    {
        List<(RKey, Key)> map = new List<(RKey, Key)>
        {
            (RKey.Left, Key.Left), (RKey.Right, Key.Right), (RKey.Up, Key.Up), (RKey.Down, Key.Down), (RKey.Space, Key.Space),
            (RKey.Enter, Key.Enter), (RKey.Escape, Key.Escape), (RKey.Tab, Key.Tab), (RKey.Backspace, Key.Backspace),
            (RKey.LeftShift, Key.Shift), (RKey.LeftControl, Key.Ctrl),
        };
        for (char c = 'A'; c <= 'Z'; c++) map.Add((Enum.Parse<RKey>(c.ToString()), Enum.Parse<Key>(c.ToString())));
        string[] digits = ["Zero", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine"];
        for (int d = 0; d < 10; d++) map.Add((Enum.Parse<RKey>(digits[d]), Key.Key0 + d));
        return [.. map];
    }

    private RInput ReadKeys()
    {
        bool focused = GetWindow().HasFocus() && _bot == "" && !_spectator.Active;
        return RInput.Next(_keys, focused ? KeyMap.Where(k => Input.IsPhysicalKeyPressed(k.Godot)).Select(k => k.Ripple) : []);
    }

    // ------------------------------------------------------------------ every frame: drawing what the program decided

    public override void _Process(double delta)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        ProcessFrame(delta);
        Perf.Add(ref Perf.Process, t0);
    }

    private void ProcessFrame(double delta)
    {
        Perf.Frame();
        float dt = (float)delta;
        _clock += dt;
        long tp = System.Diagnostics.Stopwatch.GetTimestamp();
        _net.Poll();
        Perf.Add(ref Perf.Poll, tp);
        if (_net.Map != null && _mapSeen != _net.MapVersion)
        {
            _mapSeen = _net.MapVersion;
            _waterSent = false;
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
            _ovSet = false; // the overview starts over on a new map
        }
        if (_terrain.Map == null) { _hud.Text = $"Battalion - {_net.Status}"; return; }
        if (_ownerSeen != _net.OwnerVersion) { _ownerSeen = _net.OwnerVersion; _terrain.UpdateOwners(_net.Owner); }
        if (_dugoutsSeen != _net.DugoutsVersion || _dugoutsMap != _mapSeed) { (_dugoutsSeen, _dugoutsMap) = (_net.DugoutsVersion, _mapSeed); _terrain.SetTrenches(_net.Dugouts); }
        VehicleView veh = _net.Vehicles.Values.FirstOrDefault();
        if (veh != null) { _vehicle.UnitId = veh.Id; _vehicle.SetNet(veh); }
        _craft.SetNet(_net.Crafts.Values.FirstOrDefault());
        _gun.SetNet(_net.Gun);

        _hud.Text = _hudView.Text + $"\nF2 strategy   F3 hit boxes   F4 to the fight   F5/F6 battle slower/faster (now {_units.TimeScale:0.#}×)" + (_inOverview ? "\nOverview: wheel zooms, drag pans, Home shows it all" : "") + (_clock - _toastT < 3 ? "\n" + _toast : "");
        _center.Text = _hudView.Center;
        _events.Text = _spectator.Active ? "" : _hudView.Events; // the debug camera has the bottom of the screen
        _feed.Text = _hudView.Feed;
        _cross.Text = _hudView.HitMark ? "x" : "+";
        _cross.Modulate = _hudView.HitMark ? new Color(1, 0.3f, 0.3f) : Colors.White;
        // the crosshair sits where the gun points (it drifts and kicks; the view does not)
        Vector2 mid = GetViewport().GetVisibleRect().Size / 2;
        Vector2 crossAt = mid;
        Camera3D crossCam = GetViewport().GetCamera3D();
        Vector3 crossP = new Vector3(_hudView.Cross.X, _hudView.Cross.Y, _hudView.Cross.Z);
        if (crossP != Vector3.Zero && crossCam != null && HelmetHud.ScreenOf(crossCam, crossP, mid * 2) is Vector2 cs) crossAt = cs;
        _cross.Position = crossAt + new Vector2(-6, -14);
        _flash.Color = _flash.Color with { A = _hudView.Flash };
        UpdateCameras();
        UpdateInspect();
        HarnessFrame(dt);
    }

    // ------------------------------------------------------------------ testing tools

    /// <summary>F4: puts the player (on foot) 80 m behind the blue body nearest the enemy, where the fighting is; in the debug
    /// camera, flies it there instead.</summary>
    private void ToTheFight()
    {
        if (_spectator.Active) { SpectateFight(); return; }
        if (_player == null || !_player.Visible || _inCraft) return;
        List<BodyView> blue = _net.Bodies.Values.Where(b => b.Alive && b.Side == 0).ToList();
        List<BodyView> red = _net.Bodies.Values.Where(b => b.Alive && b.Side == 1).ToList();
        if (blue.Count == 0 || red.Count == 0) return;
        float best = float.MaxValue;
        Vector2 from = default, to = default;
        foreach (BodyView b in blue)
            foreach (BodyView r in red)
            {
                float d = (b.X - r.X) * (b.X - r.X) + (b.Z - r.Z) * (b.Z - r.Z);
                if (d < best) (best, from, to) = (d, new Vector2(b.X, b.Z), new Vector2(r.X, r.Z));
            }
        Vector2 p = from - (to - from).Normalized() * 80;
        _player.GlobalPosition = new Vector3(p.X, _terrain.HeightAt(p.X, p.Y) + 1.5f, p.Y);
        _player.ResetPhysicsInterpolation();
        _player.Velocity = Vector3.Zero;
        Toast($"to the fight: enemy {Mathf.Sqrt(best) + 80:0} m ahead, {Mathf.RadToDeg(Mathf.Atan2(to.X - from.X, -(to.Y - from.Y))):0}°");
    }

    /// <summary>F5 / F6: asks the server's editor (--server-editor-port, default 5050) to run the battle slower / faster.</summary>
    private void StepServerSpeed(int step)
    {
        int now = Array.IndexOf(ServerSpeeds, _net.Clock.Speed);
        if (now < 0) now = 2;
        _askedSpeed = ServerSpeeds[Math.Clamp(now + step, 0, ServerSpeeds.Length - 1)];
        StringContent body = new System.Net.Http.StringContent($"{{\"action\":\"speed\",\"scale\":{_askedSpeed.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}", System.Text.Encoding.UTF8, "application/json");
        string url = $"http://{_host}:{_serverEditorPort}/api/control";
        _ = Http.PostAsync(url, body).ContinueWith(t => GD.Print(t.IsCompletedSuccessfully ? $"server speed {_askedSpeed}x: {(int)t.Result.StatusCode}" : $"server speed: {url} unreachable"));
        Toast($"battle speed {_askedSpeed:0.##}×");
    }

    /// <summary>In the debug camera, the selected body's platoon is explained: the server is told which unit (it answers
    /// in NetDecisions twice a second) and the overlay draws its battalion's decision. Out of it, the server is told to stop.</summary>
    private void UpdateInspect()
    {
        int sel = _spectator.Active ? _spectator.Selected : -1;
        int unit = sel < 0 ? -1 : _net.Bodies.TryGetValue(sel, out BodyView b) ? b.Platoon : _net.Units.ContainsKey(sel) ? sel : -1;
        if (unit != _inspectSent)
        {
            _inspectSent = unit;
            _net.SendAction(new ClientAction("inspect", unit, default, default, 0));
        }
        if (!_spectator.Active || sel < 0) { _decisions.Hide3D(); return; }
        DecisionView d = unit < 0 ? null : _net.Decisions.FirstOrDefault(x => x.Unit == unit);
        _decisions.Show(d, unit < 0 ? sel : unit, _spectator.Camera, _terrain, _net);
    }

    /// <summary>F1: into the debug camera, from wherever the view is now; and back to playing (your soldier stayed put).</summary>
    private void ToggleSpectator()
    {
        if (_spectator.Active)
        {
            _spectator.Exit();
            return;
        }
        Camera3D cam = GetViewport().GetCamera3D();
        _spectator.Enter(cam?.GlobalTransform ?? new Transform3D(Basis.Identity, new Vector3(_terrain.Width / 2, 300, _terrain.Depth)));
    }

    private void SpawnLocal()
    {
        if (_spawned) return;
        // physics interpolation (project setting) draws what moves in physics steps smoothly between them, at any frame rate:
        // only for the bodies moved there (the player, the vehicle, the dropship while flown here); the rest moves every frame
        PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
        _player = new PlayerController();
        AddChild(_player);
        _vehicle = new VehicleController();
        AddChild(_vehicle);
        _player.PhysicsInterpolationMode = PhysicsInterpolationModeEnum.On;
        _vehicle.PhysicsInterpolationMode = PhysicsInterpolationModeEnum.On;
        _vehicle.Init(_terrain);
        _craft = new CraftController();
        AddChild(_craft);
        _craft.Init(_terrain);
        _units.Craft = _craft;
        _holo = new HoloMap();
        _player.Camera.AddChild(_holo);
        _holo.Init(_net, _terrain, _units);
        _spawned = true;
        float x = _net.Map.StartX;
        float z = _net.Map.StartZ + 8;
        _player.GlobalPosition = new Vector3(x, _terrain.HeightAt(x, z) + 1, z);
        _player.ResetPhysicsInterpolation();
    }

    /// <summary>The overview camera: looking at _ovFocus from the south and above, _ovZoom of the way out to seeing the
    /// whole battlefield (1).</summary>
    private void PlaceOverview()
    {
        if (_terrain.Width <= 0) return;
        Vector3 home = new Vector3(_terrain.Width / 2, 0, _terrain.Depth / 2 + Math.Max(_terrain.Width / 1.7f, _terrain.Depth) * 0.05f);
        float reach = Math.Max(_terrain.Width / 1.7f, _terrain.Depth);
        if (!_ovSet) { _ovFocus = _ovStartHex >= 0 ? _terrain.HexCenter(_ovStartHex) : home; _ovZoom = _ovStartZoom; _ovSet = true; } // --ov-hex, --ov-zoom: where a test starts
        _ovZoom = Math.Clamp(_ovZoom, 0.03f, 1.6f);
        _ovFocus = new Vector3(Math.Clamp(_ovFocus.X, 0, _terrain.Width), 0, Math.Clamp(_ovFocus.Z, 0, _terrain.Depth));
        _overview.GlobalPosition = _ovFocus + new Vector3(0, reach * 0.95f, reach * 0.5f) * _ovZoom;
        _overview.LookAt(_ovFocus, Vector3.Up);
    }

    /// <summary>Where the ray through a point of the screen meets the ground (as if flat, at sea level).</summary>
    private Vector3 OverviewGround(Vector2 screen)
    {
        Vector3 o = _overview.ProjectRayOrigin(screen), d = _overview.ProjectRayNormal(screen);
        return d.Y < -1e-4f ? o + d * (-o.Y / d.Y) : _ovFocus;
    }

    /// <summary>In the overview: the wheel zooms toward the cursor, dragging with any button pans, Home shows it all.</summary>
    private bool OverviewInput(InputEvent e)
    {
        if (!_inOverview || _spectator.Active) return false;
        if (e is InputEventKey h && h.Pressed && !h.Echo && h.Keycode == Key.Home) { _ovSet = false; PlaceOverview(); return true; }
        if (e is InputEventMouseButton b)
        {
            if (b.Pressed && (b.ButtonIndex == MouseButton.WheelUp || b.ButtonIndex == MouseButton.WheelDown))
            {
                Vector3 before = OverviewGround(b.Position);
                _ovZoom *= b.ButtonIndex == MouseButton.WheelUp ? 0.85f : 1 / 0.85f;
                PlaceOverview();
                _ovFocus += before - OverviewGround(b.Position); // the ground under the cursor stays under it
                PlaceOverview();
                return true;
            }
            if (b.ButtonIndex is MouseButton.Left or MouseButton.Right or MouseButton.Middle) { _ovDrag = b.Pressed; return true; }
        }
        if (_ovDrag && !Input.IsMouseButtonPressed(MouseButton.Left) && !Input.IsMouseButtonPressed(MouseButton.Right) && !Input.IsMouseButtonPressed(MouseButton.Middle)) _ovDrag = false; // a release that went elsewhere
        if (e is InputEventMouseMotion mm && _ovDrag)
        {
            _ovFocus += OverviewGround(mm.Position - mm.Relative) - OverviewGround(mm.Position);
            PlaceOverview();
            return true;
        }
        return false;
    }

    private void UpdateCameras()
    {
        if (_spectator.Active) { _units.Overview = false; _env.FogEnabled = true; return; }
        string mode = _forceOverview || _player == null ? "overview" : _camera.Mode;
        if (mode == "overview")
        {
            // the whole battlefield, seen from above its south edge, without haze; the wheel zooms, dragging pans, Home resets
            _inOverview = true;
            PlaceOverview();
            _overview.Current = true;
            _env.FogEnabled = false;
            _units.Overview = true;
            return;
        }
        _inOverview = false;
        _env.FogEnabled = true;
        _units.Overview = false;
        _player.Camera.Fov = _camera.PlayerFov;
        _vehicle.GunnerCam.Fov = _camera.GunnerFov;
        _craft.GunCamL.Fov = _craft.GunCamR.Fov = _craft.ChinCam.Fov = _camera.GunnerFov;
        _craft.AboardCam.Fov = _camera.PlayerFov;
        if (mode == "player") _player.Camera.Current = true;
        else if (mode == "chase") _vehicle.ChaseCam.Current = true;
        else if (mode == "fly") _craft.ChaseCam.Current = true;
        else if (mode == "door") (_craftSeat == 5 ? _craft.GunCamR : _craftSeat == 8 ? _craft.ChinCam : _craft.GunCamL).Current = true;
        else if (mode == "aboard") _craft.AboardCam.Current = true;
        else _vehicle.GunnerCam.Current = true;
    }

    // ------------------------------------------------------------------ every physics tick: one instant of the program

    public override void _PhysicsProcess(double delta)
    {
        if (!_spawned) return;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        PhysicsFrame();
        Perf.Add(ref Perf.Physics, t0);
    }

    private void PhysicsFrame()
    {
        BodyReport report = Report();
        FrameReport ran = R.Advance(() =>
        {
            _keys = ReadKeys();
            R.SetInput("Args", new HostArgs(_name, _bot, _kit, _uiTest));
            bool mouse = !_spectator.Active; // the debug camera's clicks are not the player's
            R.SetInput("Mouse", new MouseState(new V2(_mouseDelta.X, _mouseDelta.Y), mouse && Input.IsMouseButtonPressed(MouseButton.Left),
                mouse && Input.IsMouseButtonPressed(MouseButton.Right), mouse && Input.MouseMode == Input.MouseModeEnum.Captured, _wheel,
                mouse && Input.IsMouseButtonPressed(MouseButton.Xbutton2), Input.IsKeyPressed(Key.Alt)));
            R.SetInput("Body", report);
            // a lase goes stale without a message: while any is fresh, the server's view is looked at again every frame
            bool lasing = _net.Players.Values.Any(p => p.LaserSeq > 0 && Godot.Time.GetTicksMsec() - p.LaserAt < 800);
            if (_serverSeen != _net.Version || lasing || _wasLasing) { _serverSeen = _net.Version; R.SetInput("Server", ServerNow()); }
            _wasLasing = lasing;
            if (!_waterSent && _net.Map != null) { _waterSent = true; R.SetInput("Water", WaterNow()); }
            R.SetInput("Rays", _answers);
            return _keys;
        }, scaled: false);
        _mouseDelta = Vector2.Zero;
        _wheel = 0;
        if (ran is null) return; // paused in the editor: the client stands still
        ApplyOutputs();
    }

    private static V3 N(Vector3 v) => new(v.X, v.Y, v.Z);
    private static Vector3 G(V3 v) => new(v.X, v.Y, v.Z);

    /// <summary>Where Godot's physics put the bodies.</summary>
    private BodyReport Report()
    {
        (Vector3 muzzle, Vector3 dir) = _vehicle.Muzzle();
        (Vector3 gun, Vector3 gunDir) = _craft.Muzzle(_craftSeat);
        // aboard, the body is on the still copy of the dropship's inside: its place there is its place in the dropship
        Vector3 aboard = _inCraft ? _player.GlobalPosition - CraftController.ProxyOrigin : _craft.ToLocal(_player.GlobalPosition);
        Camera3D view = _inCraft && _craftSeat == 3 ? _craft.ChaseCam : _inCraft ? _craft.AboardCam : _player.Camera; // the pilot aims with his chase view
        return new BodyReport(N(_player.GlobalPosition), N(_player.Velocity), _player.IsOnFloor(), N(view.GlobalPosition),
            N(_vehicle.GlobalPosition), N(_vehicle.Velocity), _vehicle.Rotation.Y, _vehicle.Hull.Rotation.X, _vehicle.Hull.Rotation.Z,
            N(_vehicle.Turret.GlobalPosition), N(muzzle), N(dir),
            N(_craft.GlobalPosition), N(_craft.Velocity), _craft.Rotation.Y, _craft.Rotation.X, _craft.Rotation.Z, _craft.Agl, N(aboard),
            N(-view.GlobalBasis.Z), N(gun), N(gunDir));
    }

    /// <summary>What the server said, for the program.</summary>
    private ServerView ServerNow()
    {
        PlayerView me = _net.Me();
        VehicleView v = _net.Vehicles.Values.FirstOrDefault();
        CraftView k = _net.Crafts.Values.FirstOrDefault();
        ImmutableArray<SideInfo> sides = _net.Sides.Select((s, i) => new SideInfo(s.Kills, s.Losses, s.Caps, _net.Units.Values.Count(u => u.Side == i && u.Kind != "Log"))).ToImmutableArray();
        ImmutableArray<EnemyBody> enemies = _net.Bodies.Values.Where(b => b.Alive && b.Side == 1)
            .Select(b => new EnemyBody(b.Id, b.Kind, new V3(b.X, _terrain.FloorAt(b.X, b.Z) + (b.Kind == "Inf" ? b.Stance switch { 0 => 1.1f, 1 => 0.7f, _ => 0.25f } : 1.6f), b.Z))).ToImmutableArray();
        MapView m = _net.Map;
        return new ServerView(_net.Connected, _net.MyId, m?.Seed ?? 0, m?.StartX ?? 0, m?.StartZ ?? 0, _terrain.Width, _terrain.Depth, _net.SimTime, _net.Winner,
            me == null ? new PlayerInfo(false, 0, 100, false) : new PlayerInfo(true, me.Seat, me.Health, me.Down, me.Bleed, me.Dragger, me.Kit),
            v == null ? new VehicleInfo(false, -1, V3.Zero, 0, 100, false, -1, -1) : new VehicleInfo(true, v.Id, new V3(v.X, v.Y, v.Z), v.Yaw, v.Health, v.Down, v.Driver, v.Gunner),
            sides, [.. _net.Events], enemies,
            k == null ? new CraftInfo(false, -1, V3.Zero, 0, -1, -1, -1) : new CraftInfo(true, k.Id, N(k.Position), k.Yaw, k.Pilot, k.GunL, k.GunR, k.Chin, k.Rockets, k.Flares, k.Hp, k.Lock, k.Lost, k.Loading, k.ChinGunner),
            Lasing(),
            _net.Players.Values.Select(p => new Mate(p.Client, p.Name, new V3(p.X, p.Y, p.Z), p.Kit, p.Health, p.Bleed, p.Down, p.Seat, p.Leader, p.Dragger)).ToImmutableArray(),
            [.. _net.Spots], _net.Drill?.Ux ?? 0, _net.Drill?.Uz ?? 0, _net.Drill?.Kx ?? 0, _net.Drill?.Kz ?? 0);
    }

    /// <summary>The UI test area's laser: from a post on its pad, held on the second of its men, always (its mark renewed every 0.4 s, as a held one is).</summary>
    private void FixedLase()
    {
        DrillInfo d = _net.Drill;
        if (d == null || d.Ux == 0 || _terrain?.Map == null) { _net.Fixed.Clear(); return; }
        if (_net.Fixed.Count == 0) _net.Fixed.Add(new PlayerView { Id = -9, Client = -9, Name = "UI TEST" });
        PlayerView f = _net.Fixed[0];
        ulong now = Godot.Time.GetTicksMsec();
        f.LaserFrom = new Vector3(d.Ux + 6, _terrain.HeightAt(d.Ux + 6, d.Uz - 5) + 1.6f, d.Uz - 5);
        f.LaserTo = new Vector3(d.Ux - 5, _terrain.HeightAt(d.Ux - 5, d.Uz - 70) + 1.1f, d.Uz - 70);
        f.LaserDistance = f.LaserFrom.DistanceTo(f.LaserTo);
        int seq = 1 + (int)(now / 400);
        if (seq != f.LaserSeq) { f.LaserSeq = seq; f.LaserAt = now; }
    }

    /// <summary>The spots players are lasing now: their mark changed within the last 0.7 s.</summary>
    private ImmutableArray<Lase> Lasing()
    {
        ulong now = Godot.Time.GetTicksMsec();
        return _net.Lasers.Where(p => p.LaserSeq > 0 && !p.Down && now - p.LaserAt < 700).Select(p => new Lase(p.Client, p.Name, N(p.LaserTo))).ToImmutableArray();
    }

    private WaterMap WaterNow()
    {
        MapView m = _net.Map;
        return new WaterMap(m.W, m.H, m.HexMeters, Enumerable.Range(0, m.W * m.H).Select(t => m.River[t] && !m.Bridge[t]).ToImmutableArray());
    }

    private T Out<T>(string name) => R.GetAs<T>(name);

    private void ApplyOutputs()
    {
        PlayerCmd pc = Out<PlayerCmd>("Player");
        VehicleCmd vc = Out<VehicleCmd>("VehicleOut");
        bool mounted = vc.Drive || vc.Gun;
        _player.Visible = !mounted;
        CraftCmd kc = Out<CraftCmd>("CraftOut");
        _craftSeat = kc.Seat;
        bool inCraft = pc.Frame == 1;
        if (inCraft != _inCraft) Embark(inCraft);
        _player.Pinned = inCraft && pc.Pinned;
        if (_player.Pinned)
        {
            _player.GlobalPosition = CraftController.ProxyOrigin + G(pc.PinAt);
            _player.Velocity = Vector3.Zero;
        }
        _player.CollisionLayer = mounted || inCraft ? 0u : 1u;
        // in a trench he stands on its floor, not on the open ground over it
        _player.CollisionMask = inCraft ? CraftController.ProxyLayer : _terrain.InTrenchCell(_player.GlobalPosition.X, _player.GlobalPosition.Z) ? Terrain.WallLayer | Terrain.TrenchLayer : 1u;
        _player.ViewmodelTo(inCraft ? _craft.AboardCam : _player.Camera);
        _craft.Rider = inCraft ? _player.Camera : null;
        if (_net.Me() is PlayerView kitMe) _player.SetKit(kitMe.Kit);
        _player.Command(pc);
        _player.ShowRig(Out<RigView>("Rig"), !inCraft && pc.OnFoot && !Out<HoloCmd>("Holo").Out); // the rig hides while the map is out, not to cover it
        _craft.Command(kc);
        _camera = Out<CameraCmd>("Camera");
        _holo.Show(Out<HoloCmd>("Holo"), (float)GetProcessDeltaTime());
        FixedLase();
        _helmet.Active = !_spectator.Active && _camera.Mode != "overview";
        _helmet.Gunship = _inCraft && _craftSeat == 3 ? 1 : _inCraft && _craftSeat == 8 ? 2 : 0;
        _helmet.CraftVelocity = _craft.Velocity;
        _helmet.SightExclude = new Godot.Collections.Array<Rid> { _player.GetRid(), _vehicle.GetRid() };
        if (_inCraft) _helmet.SightExclude.Add(_craft.ShellRid);
        _helmet.NoseAt = _craft.GlobalPosition + new Vector3(0, 0.8f, 0) - _craft.GlobalBasis.Z * 6;
        _helmet.NoseDir = -_craft.GlobalBasis.Z;
        _cross.Visible = _helmet.Gunship != 1; // the pilot's crosshair is the helmet's, off the nose
        V3 lockAt = Out<V3>("SnapAt");
        _helmet.LockAt = new Vector3(lockAt.X, lockAt.Y, lockAt.Z);
        _vehicle.Command(vc, _camera.ChaseYaw);
        // the local player and the vehicle as the AI's rounds see them (UnitsView draws those rounds stopping there)
        PlayerView me = _net.Me();
        _units.LocalPlayer = mounted || inCraft || me == null || me.Down ? null : _player.GlobalPosition;
        _units.LocalVehicle = _vehicle.Visible ? (_vehicle.GlobalPosition, -_vehicle.Rotation.Y) : null;
        _hudView = Out<HudView>("Hud");

        Place place = Out<Place>("Teleport");
        if (place.At != _teleportAt && place.At >= 0)
        {
            _teleportAt = place.At;
            _player.GlobalPosition = new Vector3(place.X, _terrain.HeightAt(place.X, place.Z) + 1, place.Z);
            _player.ResetPhysicsInterpolation();
            _player.Velocity = Vector3.Zero;
        }

        // rays the program asked for this frame: the answers are next frame's input
        ImmutableArray<RayQuery> queries = Out<ImmutableArray<RayQuery>>("RayQueries");
        _answers = queries.IsDefaultOrEmpty ? ImmutableArray<RayHit>.Empty : queries.Select(Cast).ToImmutableArray();

        Volley volley = Out<Volley>("Tracers");
        if (volley.At != _tracersAt)
        {
            _tracersAt = volley.At;
            foreach (Tracer t in volley.Lines) _units.LocalTracer(G(t.From), G(t.To), t.Cannon, t.Impact);
        }
        Sent mount = Out<Sent>("MountSent");
        if (mount.At != _mountAt) { _mountAt = mount.At; foreach (ClientAction a in mount.Actions) _net.SendAction(a); }
        Sent boarding = Out<Sent>("CraftSent");
        if (boarding.At != _craftAt && boarding.At >= 0) { _craftAt = boarding.At; foreach (ClientAction a in boarding.Actions) _net.SendAction(a); }
        Sent hits = Out<Sent>("HitsSent");
        if (hits.At != _hitsAt) { _hitsAt = hits.At; foreach (ClientAction a in hits.Actions) _net.SendAction(a); }
        Sent spend = Out<Sent>("SpendSent");
        if (spend.At != _spendAt && spend.At >= 0) { _spendAt = spend.At; foreach (ClientAction a in spend.Actions) _net.SendAction(a); }
        Sent laser = Out<Sent>("LaserSent");
        if (laser.At != _laserAt && laser.At >= 0) { _laserAt = laser.At; foreach (ClientAction a in laser.Actions) _net.SendAction(a); }
        // reviving, dragging, spotting and the hologram map's pings and lines
        foreach ((string name, Func<float> get, Action<float> set) in new (string, Func<float>, Action<float>)[]
        {
            ("CareSent", () => _careAt, v => _careAt = v), ("DragSent", () => _dragAt, v => _dragAt = v),
            ("SpotSent", () => _spotAt, v => _spotAt = v), ("DrawSent", () => _drawAt, v => _drawAt = v),
        })
        {
            Sent s = Out<Sent>(name);
            if (s.At == get() || s.At < 0) continue;
            set(s.At);
            foreach (ClientAction a in s.Actions) _net.SendAction(a);
        }
        _sendT -= 1f / 60;
        if (_sendT <= 0)
        {
            _sendT = 1f / 30;
            _net.SendState(Out<ClientState>("NetState"));
        }
    }

    /// <summary>
    /// The body goes aboard the dropship (onto the still copy of its inside, where it is now in the dropship's frame, or at
    /// the nearer door when it boarded from outside), or back out into the world where it is aboard, moving as the dropship
    /// was plus its own step.
    /// </summary>
    private void Embark(bool aboard)
    {
        _inCraft = aboard;
        if (aboard)
        {
            Vector3 local = _craft.ToLocal(_player.GlobalPosition);
            bool inside = Mathf.Abs(local.X) < 2.2f && local.Z > -7 && local.Z < 4.4f && local.Y > 0.3f && local.Y < 3;
            if (!inside) local = new Vector3(local.X < 0 ? -1.4f : 1.4f, 0.65f, 0);
            _player.GlobalPosition = CraftController.ProxyOrigin + local;
            _player.Velocity = Vector3.Zero;
        }
        else
        {
            Vector3 local = _player.GlobalPosition - CraftController.ProxyOrigin;
            Vector3 world = _craft.ToGlobal(local);
            float ground = _terrain.HeightAt(world.X, world.Z);
            _player.GlobalPosition = world with { Y = Mathf.Max(world.Y, ground + 0.05f) };
            _player.Velocity = _craft.Velocity + _craft.GlobalBasis * _player.Velocity;
        }
        _player.Pinned = false;
    }

    /// <summary>Casts one of the program's rays against the terrain, buildings, trees and the drawn enemy bodies.</summary>
    private RayHit Cast(RayQuery q)
    {
        Vector3 origin = G(q.From);
        Vector3 dir = G(q.Dir).Normalized();
        PhysicsRayQueryParameters3D ray = PhysicsRayQueryParameters3D.Create(origin, origin + dir * q.Range);
        ray.Exclude = new Godot.Collections.Array<Rid> { _player.GetRid(), _vehicle.GetRid() };
        if (_craftSeat is 3 or 4 or 5 or 8) ray.Exclude.Add(_craft.ShellRid); // a door gun fires from outside the hull, past it
        Godot.Collections.Dictionary hit = GetWorld3D().DirectSpaceState.IntersectRay(ray);
        float wall = hit.Count > 0 ? origin.DistanceTo((Vector3)hit["position"]) : q.Range;
        if (hit.Count > 0 && (Rid)hit["rid"] == _terrain.GroundRid && (Vector3)hit["position"] is Vector3 g && _terrain.InTrenchCell(g.X, g.Z))
        {
            // over a trench the open ground is not really there: on to the trench itself
            ray.Exclude = new Godot.Collections.Array<Rid>(ray.Exclude) { _terrain.GroundRid };
            hit = GetWorld3D().DirectSpaceState.IntersectRay(ray);
            wall = Math.Min(wall + 15, hit.Count > 0 ? origin.DistanceTo((Vector3)hit["position"]) : q.Range);
        }
        float tree = _terrain.SegObstacle(origin, origin + dir * wall); // trees (buildings are in the physics world too)
        if (tree >= 0) wall *= tree;
        (int body, float dist) = _units.RayHit(origin, dir, wall, 0);
        string kind = body >= 0 && _net.Bodies.TryGetValue(body, out BodyView b) ? b.Kind : "";
        return new RayHit(q, body >= 0 ? dist : wall, body, kind);
    }
}
