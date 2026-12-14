using System;
using System.Globalization;
using System.Net.Http;
using System.Text;
using Godot;

namespace RippleTools;

/// <summary>
/// A debug camera for a game whose world runs in a Ripple server with its editor attached. It knows nothing about the
/// game: the game says what a ray picks (<see cref="Pick"/>), where a picked entity is now (<see cref="Locate"/>), and what
/// the server's clock is (<see cref="Clock"/>).
///
/// Fly: W/S forward and back, A/D sideways, E/Q up and down, Shift fast. Hold the right mouse button to look (yaw and
/// pitch only, never roll). Left click picks an entity: it is marked here, and every open page of the server's editor
/// inspects it (POST /api/select). The clock (through the editor's POST /api/control): Space pauses and resumes, Right and
/// Left step a frame forward and back while paused, [ and ] run slower and faster.
/// </summary>
public partial class RippleSpectator : Node3D
{
    /// <summary>The server's Ripple editor, e.g. http://127.0.0.1:5050.</summary>
    public string EditorUrl = "http://127.0.0.1:5050";
    /// <summary>The entity a ray (origin, unit direction) meets first, and where; null when none.</summary>
    public Func<Vector3, Vector3, (int Entity, Vector3 At)?> Pick;
    /// <summary>Where a picked entity stands now (its feet), or null when it is gone.</summary>
    public Func<int, Vector3?> Locate;
    /// <summary>What the game says about a picked entity, under its id (empty: nothing).</summary>
    public Func<int, string> Describe;
    /// <summary>The server's clock: the frame on screen, whether time runs, and the time scale.</summary>
    public Func<(long Frame, bool Running, float Speed)> Clock;

    /// <summary>Metres a second, and with Shift held.</summary>
    public float Speed = 30, FastSpeed = 200;
    public float LookSensitivity = 0.0035f;

    public Camera3D Camera { get; private set; }
    public bool Active { get; private set; }
    /// <summary>The picked entity, or -1.</summary>
    public int Selected { get; private set; } = -1;

    private static readonly float[] Speeds = [0.1f, 0.25f, 0.5f, 1, 2, 4, 8];
    private static readonly System.Net.Http.HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(2) };
    private float _yaw, _pitch;
    private bool _looking;
    private Vector3 _pickedAt;
    private MeshInstance3D _ring;
    private Label3D _tag;
    private Label _hud;
    private CanvasLayer _layer;
    private string _note = "";
    private double _noteAt = -99, _now;

    public override void _Ready()
    {
        Camera = new Camera3D { Far = 9000, Fov = 70 };
        AddChild(Camera);
        _ring = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 1.5f, OuterRadius = 1.9f, Rings = 32, RingSegments = 6 },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1, 0.85f, 0.1f),
                NoDepthTest = true, EmissionEnabled = true, Emission = new Color(1, 0.85f, 0.1f), EmissionEnergyMultiplier = 3,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        AddChild(_ring);
        _tag = new Label3D
        {
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, FixedSize = true, PixelSize = 0.0015f,
            FontSize = 28, OutlineSize = 8, Modulate = new Color(1, 0.9f, 0.3f), Visible = false,
        };
        AddChild(_tag);
        _layer = new CanvasLayer { Layer = 5, Visible = false };
        AddChild(_layer);
        _hud = new Label { AnchorTop = 1, AnchorBottom = 1, Position = new Vector2(12, -64) };
        _hud.AddThemeFontSizeOverride("font_size", 15);
        _hud.AddThemeColorOverride("font_outline_color", Colors.Black);
        _hud.AddThemeConstantOverride("outline_size", 4);
        _layer.AddChild(_hud);
    }

    /// <summary>Starts flying from where a camera is (keeping its heading, levelled: no roll).</summary>
    public void Enter(Transform3D from)
    {
        Active = true;
        Camera.GlobalPosition = from.Origin;
        Vector3 fwd = -from.Basis.Z;
        _yaw = Mathf.Atan2(-fwd.X, -fwd.Z);
        _pitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(fwd.Y, -1, 1)), -1.5f, 1.5f);
        ApplyLook();
        Camera.Current = true;
        _layer.Visible = true;
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    public void Exit()
    {
        Active = false;
        _looking = false;
        _layer.Visible = false;
        _ring.Visible = _tag.Visible = false;
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    private void ApplyLook() => Camera.Basis = new Basis(Vector3.Up, _yaw) * new Basis(Vector3.Right, _pitch);

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Active) return;
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Right } rb:
                _looking = rb.Pressed;
                Input.MouseMode = _looking ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;
                GetViewport().SetInputAsHandled();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } lb:
                PickAt(lb.Position);
                GetViewport().SetInputAsHandled();
                break;
            case InputEventMouseMotion mm when _looking:
                _yaw -= mm.Relative.X * LookSensitivity;
                _pitch = Mathf.Clamp(_pitch - mm.Relative.Y * LookSensitivity, -1.5f, 1.5f);
                ApplyLook();
                GetViewport().SetInputAsHandled();
                break;
            case InputEventKey { Pressed: true, Echo: false } k:
                if (ClockKey(k.Keycode)) GetViewport().SetInputAsHandled();
                break;
        }
    }

    public override void _Process(double delta)
    {
        _now += delta;
        if (!Active) return;
        float dt = (float)delta;
        Vector3 move = Vector3.Zero;
        if (Input.IsPhysicalKeyPressed(Key.W)) move.Z -= 1;
        if (Input.IsPhysicalKeyPressed(Key.S)) move.Z += 1;
        if (Input.IsPhysicalKeyPressed(Key.A)) move.X -= 1;
        if (Input.IsPhysicalKeyPressed(Key.D)) move.X += 1;
        int up = (Input.IsPhysicalKeyPressed(Key.E) ? 1 : 0) - (Input.IsPhysicalKeyPressed(Key.Q) ? 1 : 0);
        float speed = Input.IsPhysicalKeyPressed(Key.Shift) ? FastSpeed : Speed;
        if (move != Vector3.Zero) Camera.GlobalPosition += Camera.GlobalBasis * move.Normalized() * speed * dt;
        Camera.GlobalPosition += Vector3.Up * up * speed * dt;

        // the pick's marker: a ring at its feet and its id, growing with distance so it stays visible
        Vector3? at = Selected >= 0 ? Locate?.Invoke(Selected) : null;
        _ring.Visible = _tag.Visible = Selected >= 0;
        if (Selected >= 0)
        {
            Vector3 p = at ?? _pickedAt;
            float k = Math.Max(1, Camera.GlobalPosition.DistanceTo(p) / 80);
            _ring.GlobalPosition = p + Vector3.Up * 0.3f;
            _ring.Scale = new Vector3(k, 1, k) * (1 + 0.25f * Mathf.Max(0, 1 - (float)(_now - _noteAt) * 3));
            _tag.GlobalPosition = p + Vector3.Up * (3.5f * k);
            _tag.Text = at is null ? $"#{Selected} (gone)" : $"#{Selected}" + (Describe?.Invoke(Selected) is { Length: > 0 } about ? $"\n{about}" : "");
        }

        (long Frame, bool Running, float Speed)? clock = Clock?.Invoke();
        string time = clock is { } c ? $"frame {c.Frame}   {(c.Running ? $"{c.Speed:0.##}×" : "paused")}" : "";
        _hud.Text = $"DEBUG CAMERA   {time}   {(Selected >= 0 ? $"selected #{Selected}" : "")}" + (_now - _noteAt < 3 ? $"   {_note}" : "") +
            "\nWASD fly  E/Q up/down  Shift fast  right mouse look  left click select  F4 to the fight  Space pause  ← → step  [ ] speed";
    }

    /// <summary>Picks what is under a point of the screen, as a left click does.</summary>
    public void PickAt(Vector2 screen)
    {
        Vector3 o = Camera.ProjectRayOrigin(screen);
        Vector3 dir = Camera.ProjectRayNormal(screen);
        if (Pick?.Invoke(o, dir) is not { } hit)
        {
            Note("nothing there");
            return;
        }
        Selected = hit.Entity;
        _pickedAt = hit.At;
        Note($"#{hit.Entity} sent to the editor");
        Post("/api/select", $"{{\"entity\":{hit.Entity}}}");
    }

    /// <summary>Space, Right, Left, [ and ]: the server's clock, through its editor.</summary>
    private bool ClockKey(Key key)
    {
        (long Frame, bool Running, float Speed)? c = Clock?.Invoke();
        switch (key)
        {
            case Key.Space:
                Post("/api/control", c is { Running: false } ? "{\"action\":\"resume\"}" : "{\"action\":\"pause\"}");
                return true;
            case Key.Right:
                Post("/api/control", c is { Running: true } ? "{\"action\":\"pause\"}" : "{\"action\":\"step\"}");
                return true;
            case Key.Left:
                Post("/api/control", c is { Running: true } ? "{\"action\":\"pause\"}" : "{\"action\":\"stepBack\"}");
                return true;
            case Key.Bracketleft or Key.Bracketright:
                int now = Array.IndexOf(Speeds, c?.Speed ?? 1);
                if (now < 0) now = 3;
                float next = Speeds[Math.Clamp(now + (key == Key.Bracketright ? 1 : -1), 0, Speeds.Length - 1)];
                Post("/api/control", $"{{\"action\":\"speed\",\"scale\":{next.ToString(CultureInfo.InvariantCulture)}}}");
                Note($"speed {next:0.##}×");
                return true;
        }
        return false;
    }

    private void Note(string text) => (_note, _noteAt) = (text, _now);

    private void Post(string path, string json)
    {
        string url = EditorUrl.TrimEnd('/') + path;
        _ = Http.PostAsync(url, new StringContent(json, Encoding.UTF8, "application/json")).ContinueWith(t =>
        {
            if (!t.IsCompletedSuccessfully) GD.PrintErr($"debug camera: {url} unreachable");
        });
    }
}
