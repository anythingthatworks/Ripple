using System.Collections;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Text;

namespace Ripple.Builtins;

/// <summary>One helper call in a recorded frame: who called it (by index), its arguments and result as short text.</summary>
public sealed record CallNode(int Index, int Parent, int Depth, string Function, string Invocation, string Args, string? Result);

/// <summary>
/// The calls of every helper, recorded while a past frame is replayed for the editor. The compiler wraps each helper's
/// body in <see cref="Enter"/> and <see cref="Exit{T}"/>; when nothing records (live play), they cost a field read.
/// Arguments are summarised when the call starts (state can be mutated later in the frame), shallowly and briefly.
/// </summary>
public static class CallTrace
{
    [ThreadStatic] private static CallRecorder? _recorder;

    /// <summary>True while a frame is being recorded on this thread.</summary>
    public static bool On => _recorder is not null;

    /// <summary>Starts recording on this thread; dispose to stop.</summary>
    public static CallRecorder Record(int budget = 60000)
    {
        CallRecorder r = new CallRecorder(budget);
        _recorder = r;
        return r;
    }

    internal static void Stop(CallRecorder r)
    {
        if (_recorder == r) _recorder = null;
    }

    /// <summary>The reaction (or definition) run the next calls belong to, set by the runtime.</summary>
    public static void Invocation(string label)
    {
        if (_recorder is { } r) r.Current = label;
    }

    /// <summary>Called at the top of a helper: returns a token for <see cref="Exit{T}"/> (-1 when not recording).</summary>
    public static int Enter(string function, object?[] args) => _recorder?.Enter(function, args) ?? -1;

    /// <summary>Called with every value a helper returns.</summary>
    public static T Exit<T>(int token, T value)
    {
        if (token >= 0) _recorder?.Exit(token, Summary.Of(value));
        return value;
    }

    /// <summary>The end of a helper that returns nothing.</summary>
    public static void Exit(int token)
    {
        if (token >= 0) _recorder?.Exit(token, null);
    }
}

public sealed class CallRecorder : IDisposable
{
    private readonly int _budget;
    private readonly List<CallNode> _calls = [];
    private readonly Stack<int> _open = new();

    internal CallRecorder(int budget) => _budget = budget;

    public string Current { get; internal set; } = "";
    public IReadOnlyList<CallNode> Calls => _calls;

    /// <summary>More calls were made than the budget allowed; the rest were not recorded.</summary>
    public bool Truncated { get; private set; }

    internal int Enter(string function, object?[] args)
    {
        if (_calls.Count >= _budget) { Truncated = true; return -1; }
        int index = _calls.Count;
        int parent = _open.Count > 0 ? _open.Peek() : -1;
        StringBuilder text = new StringBuilder();
        for (int i = 0; i < args.Length; i++)
        {
            if (i > 0) text.Append(", ");
            // with several arguments, a big record (a whole world) is named only, so the ones that matter fit
            text.Append(args.Length > 1 && Summary.IsBig(args[i]) ? Summary.TypeName(args[i]!) : Summary.Of(args[i]));
        }
        _calls.Add(new CallNode(index, parent, _open.Count, function, Current, Summary.Cap(text.ToString(), 400), null));
        _open.Push(index);
        return index;
    }

    internal void Exit(int token, string? result)
    {
        // a call that threw leaves deeper calls open: close them with it
        while (_open.Count > 0 && _open.Peek() != token) _open.Pop();
        if (_open.Count > 0) _open.Pop();
        if (token < _calls.Count) _calls[token] = _calls[token] with { Result = result ?? "" };
    }

    public void Dispose() => CallTrace.Stop(this);
}

/// <summary>Short, shallow text for a value: numbers, strings, vectors, small collections and records one level deep.</summary>
public static class Summary
{
    public static string Cap(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    public static string Of(object? v)
    {
        try { return Cap(Write(v, 0), 240); }
        catch (Exception) { return v?.GetType().Name ?? "null"; } // e.g. a default ImmutableArray
    }

    private static string Write(object? v, int depth)
    {
        switch (v)
        {
            case null: return "null";
            case string s: return "\"" + Cap(s, 60) + "\"";
            case bool b: return b ? "true" : "false";
            case float f: return f.ToString("0.###", CultureInfo.InvariantCulture);
            case double d: return d.ToString("0.###", CultureInfo.InvariantCulture);
            case Enum e: return e.ToString();
            case Vector2 a: return $"({Write(a.X, 1)}, {Write(a.Y, 1)})";
            case Vector3 a: return $"({Write(a.X, 1)}, {Write(a.Y, 1)}, {Write(a.Z, 1)})";
            case IConvertible c when v.GetType().IsPrimitive: return c.ToString(CultureInfo.InvariantCulture);
            case Entity e: return $"#{e.Id}";
            case IEnumerable items:
            {
                    List<object?> list = new List<object?>();
                foreach (object? x in items) { list.Add(x); if (list.Count > 5) break; }
                    int count = items is ICollection c2 ? c2.Count : CountOf(items);
                if (count == 0) return "[]";
                if (depth > 0 || count > 4 || list.Any(x => x is not null && !IsSimple(x))) return $"[{count} items]";
                return "[" + string.Join(", ", list.Select(x => Write(x, depth + 1))) + "]";
            }
        }
        Type type = v.GetType();
        if (type.IsGenericType && type.FullName!.StartsWith("System.ValueTuple`", StringComparison.Ordinal))
            return "(" + string.Join(", ", type.GetFields().Select(f => Write(f.GetValue(v), depth + 1))) + ")";
        if (depth > 0) return Name(type);
        List<PropertyInfo> props = type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0 && p.Name != "EqualityContract").Take(8).ToList();
        List<MemberInfo> fields = props.Count == 0 ? type.GetFields(BindingFlags.Public | BindingFlags.Instance).Take(8).Cast<MemberInfo>().ToList() : props.Cast<MemberInfo>().ToList();
        IEnumerable<string> parts = fields.Select(m =>
        {
            object? x;
            try { x = m is PropertyInfo p ? p.GetValue(v) : ((FieldInfo)m).GetValue(v); }
            catch { x = "?"; }
            return $"{m.Name}: {Write(x, depth + 1)}";
        });
        return Name(type) + " { " + string.Join(", ", parts) + " }";
    }

    /// <summary>A record or object with many members (not a collection or a simple value).</summary>
    public static bool IsBig(object? v) =>
        v is not null && v is not (string or IEnumerable or Enum or Vector2 or Vector3) && !v.GetType().IsPrimitive &&
        v.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Count(p => p.GetIndexParameters().Length == 0 && p.Name != "EqualityContract") > 8;

    /// <summary>The type's name, with its Id when it has one ("UnitState #12"), so an entity stays findable.</summary>
    public static string TypeName(object v)
    {
        PropertyInfo? id = v.GetType().GetProperty("Id") ?? v.GetType().GetProperty("Entity");
        object? value = null;
        try { value = id?.GetValue(v); } catch { // unreadable: just the name
        }
        return value is int or long or Entity ? $"{Name(v.GetType())} #{(value is Entity e ? e.Id : value)}" : Name(v.GetType());
    }

    private static bool IsSimple(object x) => x is string or bool or Enum or Vector2 or Vector3 || x.GetType().IsPrimitive;

    private static int CountOf(IEnumerable items)
    {
        int n = 0;
        foreach (object? _ in items) if (++n > 10000) break;
        return n;
    }

    private static string Name(Type t) => t.IsGenericType ? t.Name[..t.Name.IndexOf('`')] : t.Name;
}
