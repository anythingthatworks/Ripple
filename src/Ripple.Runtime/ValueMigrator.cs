using System.Collections;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Ripple.Runtime;

/// <summary>
/// Converts values whose types came from an older compiled assembly into the equivalent types of the
/// new assembly after a hot reload. Types are matched by full name; records and structs are copied
/// field by field (including compiler-generated backing fields).
/// </summary>
public static class ValueMigrator
{
    public static bool TryConvert(object? value, Type target, out object? result)
    {
        try
        {
            result = Convert(value, target);
            return true;
        }
        catch (Exception)
        {
            result = null;
            return false;
        }
    }

    private static object? Convert(object? value, Type target)
    {
        if (value is null) return target.IsValueType && Nullable.GetUnderlyingType(target) is null ? Activator.CreateInstance(target) : null;
        var source = value.GetType();
        if (target.IsAssignableFrom(source)) return value;

        var underlying = Nullable.GetUnderlyingType(target);
        if (underlying is not null) return Convert(value, underlying);

        if (target.IsEnum)
            return Enum.Parse(target, value.ToString()!);

        if (target.IsGenericType && source.IsGenericType)
        {
            var def = target.GetGenericTypeDefinition();
            if (def.FullName!.StartsWith("System.ValueTuple`", StringComparison.Ordinal))
                return ConvertFields(value, target);
            if (target.Namespace == "System.Collections.Immutable")
                return ConvertImmutable(value, target, def);
        }

        if (source.FullName != target.FullName)
            throw new InvalidOperationException($"Cannot convert {source.FullName} to {target.FullName}.");

        return ConvertFields(value, target);
    }

    private static object ConvertFields(object value, Type target)
    {
        var source = value.GetType();
        var result = RuntimeHelpers.GetUninitializedObject(target);
        foreach (var field in AllInstanceFields(target))
        {
            var sourceField = AllInstanceFields(source).FirstOrDefault(f => f.Name == field.Name);
            var fieldValue = sourceField is null
                ? (field.FieldType.IsValueType ? Activator.CreateInstance(field.FieldType) : null)
                : Convert(sourceField.GetValue(value), field.FieldType);
            field.SetValue(result, fieldValue);
        }
        return result;
    }

    private static IEnumerable<FieldInfo> AllInstanceFields(Type t)
    {
        for (var cur = t; cur is not null && cur != typeof(object) && cur != typeof(ValueType); cur = cur.BaseType)
            foreach (var f in cur.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                yield return f;
    }

    private static object ConvertImmutable(object value, Type target, Type def)
    {
        var args = target.GetGenericArguments();
        if (args.Length == 2 && value is IEnumerable pairs) // ImmutableDictionary / ImmutableSortedDictionary
        {
            var builderType = typeof(KeyValuePair<,>).MakeGenericType(args);
            var converted = new List<object>();
            foreach (var pair in pairs)
            {
                var pt = pair.GetType();
                var k = Convert(pt.GetProperty("Key")!.GetValue(pair), args[0]);
                var v = Convert(pt.GetProperty("Value")!.GetValue(pair), args[1]);
                converted.Add(Activator.CreateInstance(builderType, k, v)!);
            }
            var factory = def.Name.StartsWith("ImmutableSortedDictionary") ? typeof(ImmutableSortedDictionary) : typeof(ImmutableDictionary);
            return CreateRange(factory, args, Cast(converted, builderType));
        }

        if (args.Length == 1 && value is IEnumerable items)
        {
            var converted = new List<object?>();
            foreach (var item in items) converted.Add(Convert(item, args[0]));
            var factory = def.Name switch
            {
                "ImmutableArray`1" => typeof(ImmutableArray),
                "ImmutableList`1" => typeof(ImmutableList),
                "ImmutableHashSet`1" => typeof(ImmutableHashSet),
                "ImmutableSortedSet`1" => typeof(ImmutableSortedSet),
                "ImmutableQueue`1" => typeof(ImmutableQueue),
                "ImmutableStack`1" => typeof(ImmutableStack),
                _ => throw new InvalidOperationException($"Unsupported immutable collection {def.Name}."),
            };
            if (def.Name == "ImmutableStack`1") converted.Reverse(); // enumeration is top-first
            return CreateRange(factory, args, Cast(converted, args[0]));
        }

        throw new InvalidOperationException($"Unsupported immutable collection {def.Name}.");
    }

    private static object CreateRange(Type factory, Type[] args, object enumerable)
    {
        var method = factory.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.Name is "CreateRange" && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == args.Length)
            .First(m => m.GetParameters() is [{ ParameterType.IsGenericType: true } p] && p.ParameterType.GetGenericTypeDefinition() == typeof(IEnumerable<>));
        return method.MakeGenericMethod(args).Invoke(null, [enumerable])!;
    }

    private static object Cast(IEnumerable<object?> items, Type element) =>
        typeof(Enumerable).GetMethod(nameof(Enumerable.Cast))!.MakeGenericMethod(element).Invoke(null, [items])!;
}
