using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;

namespace OpenAvalon.Web.WebView2.Core.Backends;

/// <summary>The members of a type that a page can use (<see cref="HostObjectAttribute"/>), by their ids: one more than the index.</summary>
/// <remarks>
/// None of the members of <see cref="object"/> are among them: through <c>GetType()</c> a page would reach every type of the process.
/// </remarks>
[RequiresUnreferencedCode("The members of the object are found by reflection.")]
internal sealed class HostObjectMembers
{
    private static readonly ConcurrentDictionary<Type, HostObjectMembers> s_members = new();

    private readonly List<string> _names = [];
    private readonly Dictionary<string, List<MemberInfo>> _byName = new(StringComparer.Ordinal);

    private HostObjectMembers(Type type)
    {
        foreach (MemberInfo member in type.GetMembers(BindingFlags.Public | BindingFlags.Instance))
        {
            if (member.DeclaringType == typeof(object) || IsHidden(member) ||
                member is MethodInfo { IsSpecialName: true } or MethodInfo { IsGenericMethodDefinition: true } ||
                (member is MethodInfo method && method.GetBaseDefinition().DeclaringType == typeof(object)) ||
                (member is PropertyInfo property && property.GetIndexParameters().Length != 0) ||
                member is not (MethodInfo or PropertyInfo or FieldInfo))
            {
                continue;
            }

            if (!_byName.TryGetValue(member.Name, out List<MemberInfo>? overloads))
            {
                _byName.Add(member.Name, overloads = []);
                _names.Add(member.Name);
            }

            overloads.Add(member);
        }
    }

    private static bool IsHidden(MemberInfo member) => member.GetCustomAttribute<HostObjectAttribute>() is { } own
        ? !own.IsVisible
        : member.GetCustomAttribute<ComVisibleAttribute>() is { Value: false };

    // As COM of .NET: the case of the letters decides only between names that differ in nothing else.
    internal int GetId(string name)
    {
        int index = _names.IndexOf(name);
        return (index >= 0 ? index : _names.FindIndex(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))) + 1;
    }

    internal List<MemberInfo>? Find(int id) => id > 0 && id <= _names.Count ? _byName[_names[id - 1]] : null;

    internal static HostObjectMembers Of(Type type) => s_members.GetOrAdd(type, static type => new HostObjectMembers(type));

    /// <summary>Whether a page may use objects of a type.</summary>
    internal static bool IsVisible(Type type) => type.GetCustomAttribute<HostObjectAttribute>() is { } own
        ? own.IsVisible
        : (type.GetCustomAttribute<ComVisibleAttribute>(inherit: false) ?? type.Assembly.GetCustomAttribute<ComVisibleAttribute>()) is { Value: true };

    internal static bool TryBind(ParameterInfo[] parameters, object?[] arguments, out object?[] bound, ref bool isCounted)
    {
        bound = new object?[parameters.Length];
        if (arguments.Length > parameters.Length || parameters.Skip(arguments.Length).Any(p => !p.IsOptional))
        {
            return false;
        }

        isCounted = true;
        for (int i = 0; i < parameters.Length; i++)
        {
            if (i >= arguments.Length)
            {
                bound[i] = Type.Missing;
            }
            else if (parameters[i].ParameterType.IsByRef || !TryConvert(arguments[i], parameters[i].ParameterType, out bound[i]))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool TryConvert(object? value, Type type, out object? converted)
    {
        converted = value;
        Type? underlying = Nullable.GetUnderlyingType(type);
        if (value == null)
        {
            return !type.IsValueType || underlying != null;
        }

        type = underlying ?? type;
        if (type.IsInstanceOfType(value))
        {
            return true;
        }

        try
        {
            if (type.IsEnum)
            {
                converted = value is string name ? Enum.Parse(type, name) : Enum.ToObject(type, Convert.ToInt64(value, CultureInfo.InvariantCulture));
                return true;
            }

            if (type.IsArray && value is object?[] items)
            {
                Type element = type.GetElementType()!;
                Array array = Array.CreateInstanceFromArrayType(type, items.Length);
                for (int i = 0; i < items.Length; i++)
                {
                    if (!TryConvert(items[i], element, out object? item))
                    {
                        return false;
                    }

                    array.SetValue(item, i);
                }

                converted = array;
                return true;
            }

            // A number of a script is a double where it does not fit an int: it must not lose its fraction unnoticed.
            if (value is double number && type.IsPrimitive && type != typeof(double) && type != typeof(float) && Math.Truncate(number) != number)
            {
                return false;
            }

            // Numbers among each other, and anything simple to a text; a text is no number.
            if (value is IConvertible && (type == typeof(string) || (type.IsPrimitive || type == typeof(decimal)) && value is not (string or bool)))
            {
                converted = Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
                return true;
            }
        }
        catch (Exception e) when (e is FormatException or OverflowException or InvalidCastException or ArgumentException)
        {
        }

        return false;
    }
}
