using System;
using System.Collections.Generic;
using Godot;

namespace Battalion;

/// <summary>
/// Placeholder battle sounds, made up at start from noise and low tones (no sound files): a rifle's crack, a cannon's boom, a burst, a thud in the dirt.
/// Each is heard where it happens and when its sound gets to the camera (343 m/s), so a distant gun flashes first and booms after.
/// </summary>
public partial class Sounds : Node3D
{
    private const int Rate = 22050;
    private readonly Dictionary<string, (AudioStreamWav Wav, float Size, float Far, float Db)> _kinds = new();
    private readonly List<AudioStreamPlayer3D> _voices = new();
    private readonly List<(float At, string Kind, Vector3 P, float Pitch)> _coming = new();
    private readonly Random _rng = new(7);
    private float _clock;

    public override void _Ready()
    {
        // what it is like, how far it carries: the distance it is at full loudness to, and where it is no longer heard (metres)
        _kinds["rifle"] = (Make(0.45f, (t, hiss, rumble) => hiss * MathF.Exp(-t * 55) * 0.8f + rumble * MathF.Exp(-t * 13) * 1.4f), 14, 900, -4);
        _kinds["cannon"] = (Make(1.8f, (t, hiss, rumble) => hiss * MathF.Exp(-t * 30) * 0.5f + rumble * MathF.Exp(-t * 4) * 2 + MathF.Sin(MathF.Tau * (60 * t - 12 * t * t)) * MathF.Exp(-t * 4) * 0.7f), 60, 5000, 2);
        _kinds["blast"] = (Make(2.8f, (t, hiss, rumble) => hiss * MathF.Exp(-t * 18) * 0.5f + rumble * MathF.Exp(-t * 2.2f) * 2.6f + MathF.Sin(MathF.Tau * 38 * t) * MathF.Exp(-t * 3) * 0.6f), 50, 4000, 3);
        _kinds["charge"] = (Make(1.2f, (t, hiss, rumble) => MathF.Sin(MathF.Tau * (180 * t + 260 * t * t)) * MathF.Min(1, t * 2) * 0.35f + hiss * 0.05f), 20, 700, -2); // a rising whine
        _kinds["gun"] = (Make(6f, (t, hiss, rumble) => hiss * MathF.Exp(-t * 9) * 0.7f + rumble * MathF.Exp(-t * 0.8f) * 3.2f + MathF.Sin(MathF.Tau * (28 * t - 2 * t * t)) * MathF.Exp(-t * 0.9f) * 1.1f), 400, 12000, 8); // the great gun
        _kinds["beep"] = (Make(0.09f, (t, hiss, rumble) => MathF.Sin(MathF.Tau * 1400 * t) * 0.5f), 1, 10, -6); // the lock warning
        _kinds["pop"] = (Make(0.9f, (t, hiss, rumble) => hiss * MathF.Exp(-t * 25) * 0.6f + rumble * MathF.Exp(-t * 6) * 2), 35, 2500, 0);
        for (int i = 0; i < 40; i++)
        {
            AudioStreamPlayer3D v = new AudioStreamPlayer3D { AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance };
            AddChild(v);
            _voices.Add(v);
        }
    }

    /// <summary>A sound from its loudness at t seconds, given fresh noise (hiss) and the same noise dulled (rumble).</summary>
    private AudioStreamWav Make(float seconds, Func<float, float, float, float> at)
    {
        int n = (int)(seconds * Rate);
        byte[] data = new byte[n * 2];
        float low = 0;
        for (int i = 0; i < n; i++)
        {
            float hiss = (float)_rng.NextDouble() * 2 - 1;
            low += (hiss - low) * 0.06f;
            float fade = Math.Min(1, (n - i) / (0.1f * Rate));
            short s = (short)(Math.Clamp(at(i / (float)Rate, hiss, low) * fade, -1, 1) * 30000);
            data[2 * i] = (byte)(s & 0xFF);
            data[2 * i + 1] = (byte)((s >> 8) & 0xFF);
        }
        return new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = Rate, Data = data };
    }

    /// <summary>Something sounds at p now: the camera hears it once the sound has come that far, if it carries there at all.</summary>
    public void Play(string kind, Vector3 p)
    {
        if (GetViewport().GetCamera3D() is not { } cam) return;
        float d = cam.GlobalPosition.DistanceTo(p);
        if (d > _kinds[kind].Far || _coming.Count > 300) return;
        _coming.Add((_clock + d / 343f, kind, p, 0.9f + 0.2f * (float)_rng.NextDouble()));
    }

    /// <summary>A sound in the listener's ears (a cockpit warning).</summary>
    public void PlayHere(string kind)
    {
        if (GetViewport().GetCamera3D() is not { } cam) return;
        _coming.Add((_clock, kind, cam.GlobalPosition, 1));
    }

    public override void _Process(double delta)
    {
        _clock += (float)delta;
        for (int i = _coming.Count - 1; i >= 0; i--)
        {
            (float at, string kind, Vector3 p, float pitch) = _coming[i];
            if (at > _clock) continue;
            _coming.RemoveAt(i);
            AudioStreamPlayer3D free = _voices.Find(v => !v.Playing);
            if (free == null) continue; // too much going on at once: nobody misses one more shot
            (AudioStreamWav wav, float size, float far, float db) = _kinds[kind];
            free.Stream = wav;
            free.UnitSize = size;
            free.MaxDistance = far;
            free.VolumeDb = db;
            free.PitchScale = pitch;
            free.GlobalPosition = p;
            free.Play();
        }
    }
}
