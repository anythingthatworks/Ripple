using System.Text.Json;
using System.Text.Json.Serialization;
using Ripple.Builtins;

namespace Ripple.Runtime;

/// <summary>
/// Scripted input for headless runs: a list of <c>{ "frame": 10, "down": ["Left"], "pressed": ["Space"] }</c>.
/// <c>down</c> replaces the set of held keys from that frame on (keys stay down until a later entry
/// with <c>down</c> changes them); <c>pressed</c> applies to that frame only.
/// </summary>
public sealed class InputScript
{
    public sealed record Entry(
        [property: JsonPropertyName("frame")] long Frame,
        [property: JsonPropertyName("down")] string[]? Down = null,
        [property: JsonPropertyName("pressed")] string[]? Pressed = null);

    private readonly List<Entry> _entries;

    public InputScript(IEnumerable<Entry> entries) => _entries = entries.OrderBy(e => e.Frame).ToList();

    public static InputScript Empty => new([]);

    public static InputScript Parse(string json) =>
        new(JsonSerializer.Deserialize<List<Entry>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? []);

    public static InputScript Load(string path) => Parse(File.ReadAllText(path));

    /// <summary>
    /// The input state for a frame. It depends only on the frame (the previous frame's keys are worked out from the
    /// script too), so frames may be asked for in any order: after the tape is cut, frame numbers start again lower.
    /// </summary>
    public InputState StateFor(long frame) => InputState.Next(Held(frame - 1), Down(frame), Pressed(frame));

    private IEnumerable<Key> Down(long frame) =>
        (_entries.LastOrDefault(e => e.Frame <= frame && e.Down is not null)?.Down ?? []).Select(ParseKey);

    private IEnumerable<Key> Pressed(long frame) =>
        _entries.Where(e => e.Frame == frame && e.Pressed is not null).SelectMany(e => e.Pressed!).Select(ParseKey);

    /// <summary>The keys down in a frame: the held ones plus that frame's presses (as <see cref="InputState.Next"/> counts them).</summary>
    private InputState Held(long frame) =>
        frame < 0 ? InputState.Empty : InputState.Next(InputState.Empty, Down(frame), Pressed(frame));

    private static Key ParseKey(string name) =>
        Enum.TryParse<Key>(name, ignoreCase: true, out var key) ? key : throw new FormatException($"Unknown key '{name}' in input script.");
}
