using System.Numerics;

namespace Ripple.Builtins;

/// <summary>
/// One key of a <c>Chaos(...)</c> call: an int, long, float, double, bool, enum, Vector2, Entity or string, converted
/// implicitly. Use values from the game's own logic (loop indices, wave numbers, event payload fields, positions, the
/// frame a round started). Do not use entity ids: they come from a counter, so one extra spawn shifts every id after it.
/// A default key counts as absent.
/// </summary>
public readonly struct ChaosKey : IEquatable<ChaosKey>
{
    // Type tags. int and long share one: an integer is the same key whatever its width.
    internal const byte Absent = 0, Integer = 1, Single = 2, Double = 3, Boolean = 4, EnumValue = 5, Vector = 6, EntityId = 7, Text = 8;

    internal readonly ulong Bits;
    internal readonly byte Tag;

    private ChaosKey(byte tag, ulong bits)
    {
        Tag = tag;
        Bits = bits;
    }

    public bool IsAbsent => Tag == Absent;

    public static implicit operator ChaosKey(int value) => new(Integer, unchecked((ulong)(long)value));
    public static implicit operator ChaosKey(long value) => new(Integer, unchecked((ulong)value));
    public static implicit operator ChaosKey(float value) => new(Single, SingleBits(value));
    public static implicit operator ChaosKey(double value) => new(Double, DoubleBits(value));
    public static implicit operator ChaosKey(bool value) => new(Boolean, value ? 1UL : 0UL);
    public static implicit operator ChaosKey(Vector2 value) => new(Vector, (SingleBits(value.X) << 32) | SingleBits(value.Y));
    public static implicit operator ChaosKey(Entity value) => new(EntityId, unchecked((ulong)(long)value.Id));
    public static implicit operator ChaosKey(string value) => new(Text, StringBits(value));

    /// <summary>Any enum: its underlying number.</summary>
    public static implicit operator ChaosKey(Enum value) =>
        new(EnumValue, Type.GetTypeCode(Enum.GetUnderlyingType(value.GetType())) == TypeCode.UInt64
            ? Convert.ToUInt64(value)
            : unchecked((ulong)Convert.ToInt64(value)));

    /// <summary>-0 is 0 and every NaN is the one canonical NaN, so equal-looking values give equal keys.</summary>
    private static ulong SingleBits(float value)
    {
        if (float.IsNaN(value)) return 0x7FC00000u;
        if (value == 0f) return 0;
        return unchecked((uint)BitConverter.SingleToInt32Bits(value));
    }

    private static ulong DoubleBits(double value)
    {
        if (double.IsNaN(value)) return 0x7FF8000000000000UL;
        if (value == 0d) return 0;
        return unchecked((ulong)BitConverter.DoubleToInt64Bits(value));
    }

    /// <summary>FNV-1a over the UTF-16 code units: fixed, unlike <c>string.GetHashCode</c>, which differs per process.</summary>
    private static ulong StringBits(string? value)
    {
        ulong h = 0xCBF29CE484222325UL;
        foreach (char c in value ?? "")
        {
            h ^= c;
            h *= 0x100000001B3UL;
        }
        return h;
    }

    public bool Equals(ChaosKey other) => Tag == other.Tag && Bits == other.Bits;
    public override bool Equals(object? obj) => obj is ChaosKey k && Equals(k);
    public override int GetHashCode() => unchecked((int)(Bits ^ (Bits >> 32)) * 31 + Tag);
    public override string ToString() => IsAbsent ? "(absent)" : $"{Tag}:{Bits:X16}";
}

/// <summary>
/// The chaos hash: SplitMix64-style mixing of each present key's bits and type tag, in order. It never uses
/// <c>GetHashCode</c>, so the same keys give the same value in every process and every version (fixed by a test).
/// </summary>
public static class ChaosHash
{
    private const ulong Start = 0x5249_5050_4C45_4348UL; // "RIPPLECH"
    private const ulong TagMultiplier = 0xD6E8_FEB8_6659_FD93UL;

    public static ulong Mix(ulong z)
    {
        unchecked
        {
            z += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }

    public static ulong Hash(ChaosKey a, ChaosKey b, ChaosKey c, ChaosKey d)
    {
        ulong h = Start;
        h = Add(h, a);
        h = Add(h, b);
        h = Add(h, c);
        h = Add(h, d);
        return h;
    }

    private static ulong Add(ulong h, ChaosKey key) =>
        key.IsAbsent ? h : Mix(h ^ Mix(key.Bits) ^ unchecked(key.Tag * TagMultiplier));

    /// <summary>A float in [0, 1) from the top 24 bits of the hash.</summary>
    public static float Unit(ChaosKey a, ChaosKey b, ChaosKey c, ChaosKey d) =>
        (Hash(a, b, c, d) >> 40) * (1f / (1 << 24));
}
