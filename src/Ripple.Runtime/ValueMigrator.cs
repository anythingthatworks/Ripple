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
    /// <summary>
    /// Converts <paramref name="value"/> to <paramref name="target"/>. Records, structs and tuples copy field by field. Normally the types
    /// must have the same full name (a hot reload); <paramref name="byShape"/> matches any two such types with fields of the same names,
    /// which is how a host passes its own records to a program and reads the program's back.
    /// </summary>
    public static bool TryConvert(object? value, Type target, out object? result, bool byShape = false)
    {
        try
        {
            result = Convert(value, target, byShape);
            return true;
        }
        catch (Exception)
        {
            result = null;
            return false;
        }
    }

    private static object? Convert(object? value, Type target, bool shape)
    {
        if (value is null) return target.IsValueType && Nullable.GetUnderlyingType(target) is null ? Activator.CreateInstance(target) : null;
        Type source = value.GetType();
        if (target.IsAssignableFrom(source)) return value;

        Type? underlying = Nullable.GetUnderlyingType(target);
        if (underlying is not null) return Convert(value, underlying, shape);

        if (target.IsEnum)
            return Enum.Parse(target, value.ToString()!);

        if (target.IsGenericType && source.IsGenericType)
        {
            Type def = target.GetGenericTypeDefinition();
            if (def.FullName!.StartsWith("System.ValueTuple`", StringComparison.Ordinal))
                return ConvertFields(value, target, shape);
            if (target.Namespace == "System.Collections.Immutable")
                return ConvertImmutable(value, target, def, shape);
        }

        if (!shape && source.FullName != target.FullName)
            throw new InvalidOperationException($"Cannot convert {source.FullName} to {target.FullName}.");

        if (shape && (target.IsPrimitive || target == typeof(string) || target == typeof(decimal)))
            return System.Convert.ChangeType(value, target, System.Globalization.CultureInfo.InvariantCulture);
        return ConvertFields(value, target, shape);
    }

    private static object ConvertFields(object value, Type target, bool shape)
    {
        Type source = value.GetType();
        object result = RuntimeHelpers.GetUninitializedObject(target);
        Dictionary<string, FieldInfo> sourceFields = FieldsOf(source);
        foreach (FieldInfo field in FieldsOf(target).Values)
        {
            FieldInfo? sourceField = sourceFields.GetValueOrDefault(field.Name);
            object? fieldValue = sourceField is null
                ? (field.FieldType.IsValueType ? Activator.CreateInstance(field.FieldType) : null)
                : Convert(sourceField.GetValue(value), field.FieldType, shape);
            field.SetValue(result, fieldValue);
        }
        return result;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, Dictionary<string, FieldInfo>> Fields = new();

    private static Dictionary<string, FieldInfo> FieldsOf(Type t) => Fields.GetOrAdd(t, x => AllInstanceFields(x).GroupBy(f => f.Name).ToDictionary(g => g.Key, g => g.First()));

    private static IEnumerable<FieldInfo> AllInstanceFields(Type t)
    {
        for (Type? cur = t; cur is not null && cur != typeof(object) && cur != typeof(ValueType); cur = cur.BaseType)
            foreach (FieldInfo f in cur.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                yield return f;
    }

    private static object ConvertImmutable(object value, Type target, Type def, bool shape)
    {
        Type[] args = target.GetGenericArguments();
        if (args.Length == 2 && value is IEnumerable pairs) // ImmutableDictionary / ImmutableSortedDictionary
        {
            Type builderType = typeof(KeyValuePair<,>).MakeGenericType(args);
            List<object> converted = new List<object>();
            foreach (object? pair in pairs)
            {
                Type pt = pair.GetType();
                object? k = Convert(pt.GetProperty("Key")!.GetValue(pair), args[0], shape);
                object? v = Convert(pt.GetProperty("Value")!.GetValue(pair), args[1], shape);
                converted.Add(Activator.CreateInstance(builderType, k, v)!);
            }
            Type factory = def.Name.StartsWith("ImmutableSortedDictionary") ? typeof(ImmutableSortedDictionary) : typeof(ImmutableDictionary);
            return CreateRange(factory, args, Cast(converted, builderType));
        }

        if (args.Length == 1 && value is IEnumerable items)
        {
            List<object?> converted = new List<object?>();
            foreach (object? item in items) converted.Add(Convert(item, args[0], shape));
            Type factory = def.Name switch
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
        MethodInfo method = factory.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.Name is "CreateRange" && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == args.Length)
            .First(m => m.GetParameters() is [{ ParameterType.IsGenericType: true } p] && p.ParameterType.GetGenericTypeDefinition() == typeof(IEnumerable<>));
        return method.MakeGenericMethod(args).Invoke(null, [enumerable])!;
    }

    private static object Cast(IEnumerable<object?> items, Type element) =>
        typeof(Enumerable).GetMethod(nameof(Enumerable.Cast))!.MakeGenericMethod(element).Invoke(null, [items])!;
}
