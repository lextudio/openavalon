using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;

namespace OpenAvalon.Web.WebView2.Core.Backends.Windows;

/// <summary>
/// An object of the host as the IDispatch that the WebView2 runtime gives to the scripts of a page. The runtime of .NET has one of
/// its own, which NativeAOT lacks; this one finds the members by reflection.
/// </summary>
/// <remarks>
/// A page reaches only types that say so with <c>[ComVisible(true)]</c> or <see cref="HostObjectAttribute"/>, and none of the members of <see cref="object"/>: through
/// <c>GetType()</c> it would reach every type of the process.
/// </remarks>
[SupportedOSPlatform("windows")]
[RequiresUnreferencedCode("The members of the object are found by reflection.")]
internal sealed unsafe partial class HostObject
{
    private const int UnknownName = unchecked((int)0x80020006), MemberNotFound = unchecked((int)0x80020003),
        TypeMismatch = unchecked((int)0x80020005), BadParameterCount = unchecked((int)0x8002000E), ExceptionOccurred = unchecked((int)0x80020009);
    private const ushort InvokeMethod = 1, InvokeGet = 2, InvokePut = 4, InvokePutReference = 8;
    private const ushort VtVariant = 12;

    private static readonly Guid s_dispatch = new("00020400-0000-0000-c000-000000000046");
    private static readonly ConcurrentDictionary<Type, Members> s_members = new();
    private static readonly void** s_methods = CreateMethods();

    private struct Instance
    {
        internal void** Methods;
        internal int References;
        internal nint Target; // GCHandle of the HostObject
    }

#pragma warning disable CS0649 // set by the engine, or left empty for it
    private struct Parameters
    {
        internal ComVariant* Arguments; // the last one first
        internal int* Names;
        internal uint Count, NameCount;
    }

    private struct ExceptionInfo
    {
        internal ushort Code, Reserved;
        internal nint Source, Description, HelpFile;
        internal uint HelpContext;
        internal nint ReservedPointer, FillIn;
        internal int Result;
    }
#pragma warning restore CS0649

    /// <summary>The members of a type that a page can use, by their ids: one more than the index.</summary>
    [RequiresUnreferencedCode("The members of the object are found by reflection.")]
    private sealed class Members
    {
        private readonly List<string> _names = [];
        private readonly Dictionary<string, List<MemberInfo>> _byName = new(StringComparer.Ordinal);

        internal Members(Type type)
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
    }

    private readonly object _value;
    private readonly Members _all;

    private HostObject(object value)
    {
        _value = value;
        _all = s_members.GetOrAdd(value.GetType(), static type => new Members(type));
    }

    /// <summary>Whether a page may use objects of a type.</summary>
    internal static bool IsVisible(Type type) => type.GetCustomAttribute<HostObjectAttribute>() is { } own
        ? own.IsVisible
        : (type.GetCustomAttribute<ComVisibleAttribute>(inherit: false) ?? type.Assembly.GetCustomAttribute<ComVisibleAttribute>()) is { Value: true };

    /// <summary>The IDispatch with one reference, which the caller releases.</summary>
    /// <exception cref="ArgumentException">The type is not visible.</exception>
    internal static nint Create(object value)
    {
        Type type = value.GetType();
        if (!IsVisible(type))
        {
            throw new ArgumentException($"A page can use only objects of types with [ComVisible(true)] or, for NativeAOT, [HostObject], which {type} does not have.", nameof(value));
        }

        Instance* instance = (Instance*)NativeMemory.Alloc((nuint)sizeof(Instance));
        *instance = new Instance { Methods = s_methods, References = 1, Target = GCHandle.ToIntPtr(GCHandle.Alloc(new HostObject(value))) };
        return (nint)instance;
    }

    private static void** CreateMethods()
    {
        void** methods = (void**)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(HostObject), 7 * sizeof(void*));
        methods[0] = (delegate* unmanaged[Stdcall]<Instance*, Guid*, nint*, int>)&QueryInterface;
        methods[1] = (delegate* unmanaged[Stdcall]<Instance*, uint>)&AddRef;
        methods[2] = (delegate* unmanaged[Stdcall]<Instance*, uint>)&Release;
        methods[3] = (delegate* unmanaged[Stdcall]<Instance*, uint*, int>)&GetTypeInfoCount;
        methods[4] = (delegate* unmanaged[Stdcall]<Instance*, uint, uint, nint*, int>)&GetTypeInfo;
        methods[5] = (delegate* unmanaged[Stdcall]<Instance*, Guid*, char**, uint, uint, int*, int>)&GetIdsOfNames;
        methods[6] = (delegate* unmanaged[Stdcall]<Instance*, int, Guid*, uint, ushort, Parameters*, ComVariant*, ExceptionInfo*, uint*, int>)&Invoke;
        return methods;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryInterface(Instance* self, Guid* iid, nint* result)
    {
        if (result == null)
        {
            return Com.Pointer;
        }

        if (*iid == Iid.Unknown || *iid == s_dispatch)
        {
            Interlocked.Increment(ref self->References);
            *result = (nint)self;
            return Com.Ok;
        }

        *result = 0;
        return Com.NoInterface;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRef(Instance* self) => (uint)Interlocked.Increment(ref self->References);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Release(Instance* self)
    {
        int references = Interlocked.Decrement(ref self->References);
        if (references == 0)
        {
            GCHandle.FromIntPtr(self->Target).Free();
            NativeMemory.Free(self);
        }

        return (uint)references;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetTypeInfoCount(Instance* self, uint* count)
    {
        if (count == null)
        {
            return Com.Pointer;
        }

        *count = 0;
        return Com.Ok;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetTypeInfo(Instance* self, uint index, uint locale, nint* info)
    {
        if (info != null)
        {
            *info = 0;
        }

        return Com.NotImplemented;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetIdsOfNames(Instance* self, Guid* reserved, char** names, uint count, uint locale, int* ids)
    {
        if (names == null || ids == null || count == 0)
        {
            return Com.Pointer;
        }

        // The names after the first are those of parameters, which scripts do not have.
        for (uint i = 0; i < count; i++)
        {
            ids[i] = -1;
        }

        int id = Get(self)._all.GetId(new string(names[0]));
        if (id == 0)
        {
            return UnknownName;
        }

        ids[0] = id;
        return count == 1 ? Com.Ok : UnknownName;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Invoke(Instance* self, int id, Guid* reserved, uint locale, ushort kind, Parameters* parameters, ComVariant* result,
        ExceptionInfo* exception, uint* badArgument)
    {
        try
        {
            if (result != null)
            {
                *result = default;
            }

            return Get(self).Invoke(id, kind, parameters, result);
        }
        catch (Exception e)
        {
            if (e is TargetInvocationException { InnerException: { } inner })
            {
                e = inner;
            }

            if (exception == null)
            {
                return e.HResult < 0 ? e.HResult : Com.Fail;
            }

            *exception = new ExceptionInfo
            {
                Source = Marshal.StringToBSTR(e.GetType().FullName),
                Description = Marshal.StringToBSTR(e.Message),
                Result = e.HResult < 0 ? e.HResult : Com.Fail,
            };
            return ExceptionOccurred;
        }
    }

    private static HostObject Get(Instance* self) => (HostObject)GCHandle.FromIntPtr(self->Target).Target!;

    private int Invoke(int id, ushort kind, Parameters* parameters, ComVariant* result)
    {
        if (_all.Find(id) is not { } members)
        {
            return MemberNotFound;
        }

        int count = parameters == null ? 0 : (int)parameters->Count;
        var arguments = new object?[count];
        for (int i = 0; i < count; i++)
        {
            if (!TryRead(&parameters->Arguments[count - 1 - i], out arguments[i]))
            {
                return TypeMismatch;
            }
        }

        object? value;
        if (members[0] is MethodInfo)
        {
            if ((kind & InvokeMethod) == 0)
            {
                return MemberNotFound; // the engine makes a function of it
            }

            bool isCounted = false;
            foreach (MethodInfo method in members.OfType<MethodInfo>())
            {
                if (TryBind(method.GetParameters(), arguments, out object?[] bound, ref isCounted))
                {
                    value = method.Invoke(_value, bound);
                    return method.ReturnType == typeof(void) ? Com.Ok : Write(value, result);
                }
            }

            return isCounted ? TypeMismatch : BadParameterCount;
        }

        Type type = members[0] is PropertyInfo p ? p.PropertyType : ((FieldInfo)members[0]).FieldType;
        if ((kind & (InvokePut | InvokePutReference)) != 0)
        {
            if (count != 1)
            {
                return BadParameterCount;
            }

            if (!TryConvert(arguments[0], type, out value))
            {
                return TypeMismatch;
            }

            switch (members[0])
            {
                case PropertyInfo { SetMethod.IsPublic: true } property:
                    property.SetValue(_value, value);
                    return Com.Ok;
                case FieldInfo { IsInitOnly: false } field:
                    field.SetValue(_value, value);
                    return Com.Ok;
                default:
                    throw new InvalidOperationException(members[0].Name + " is read-only.");
            }
        }

        if ((kind & InvokeGet) == 0 || count != 0)
        {
            return MemberNotFound;
        }

        return members[0] switch
        {
            PropertyInfo { GetMethod.IsPublic: true } property => Write(property.GetValue(_value), result),
            FieldInfo field => Write(field.GetValue(_value), result),
            _ => MemberNotFound,
        };
    }

    private static bool TryBind(ParameterInfo[] parameters, object?[] arguments, out object?[] bound, ref bool isCounted)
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

    private static bool TryConvert(object? value, Type type, out object? converted)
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

    // What the script passed. False for what has no counterpart: an object or a function of the page.
    private static bool TryRead(ComVariant* variant, out object? value)
    {
        value = null;
        if (variant->VarType == (VarEnum.VT_BYREF | VarEnum.VT_VARIANT))
        {
            variant = (ComVariant*)variant->GetRawDataRef<nint>();
        }

        switch (variant->VarType)
        {
            case VarEnum.VT_EMPTY or VarEnum.VT_NULL:
                return true;
            case VarEnum.VT_BSTR:
                value = Marshal.PtrToStringBSTR(variant->GetRawDataRef<nint>());
                return true;
            case VarEnum.VT_BOOL:
                value = variant->GetRawDataRef<short>() != 0;
                return true;
            case VarEnum.VT_I2:
                value = (int)variant->GetRawDataRef<short>();
                return true;
            case VarEnum.VT_I4 or VarEnum.VT_INT:
                value = variant->GetRawDataRef<int>();
                return true;
            case VarEnum.VT_UI4 or VarEnum.VT_UINT:
                value = variant->GetRawDataRef<uint>();
                return true;
            case VarEnum.VT_I8:
                value = variant->GetRawDataRef<long>();
                return true;
            case VarEnum.VT_UI8:
                value = variant->GetRawDataRef<ulong>();
                return true;
            case VarEnum.VT_R4:
                value = (double)variant->GetRawDataRef<float>();
                return true;
            case VarEnum.VT_R8:
                value = variant->GetRawDataRef<double>();
                return true;
            case VarEnum.VT_DATE:
                value = DateTime.FromOADate(variant->GetRawDataRef<double>());
                return true;
            case VarEnum.VT_ARRAY | VarEnum.VT_VARIANT:
                return TryReadArray(variant->GetRawDataRef<nint>(), out value);
            default:
                return false;
        }
    }

    private static bool TryReadArray(nint array, out object? value)
    {
        value = null;
        if (SafeArrayGetDim(array) != 1 || SafeArrayGetLBound(array, 1, out int first) < 0 || SafeArrayGetUBound(array, 1, out int last) < 0)
        {
            return false;
        }

        var items = new object?[last - first + 1];
        Com.Check(SafeArrayAccessData(array, out ComVariant* data));
        try
        {
            for (int i = 0; i < items.Length; i++)
            {
                if (!TryRead(&data[i], out items[i]))
                {
                    return false;
                }
            }
        }
        finally
        {
            _ = SafeArrayUnaccessData(array);
        }

        value = items;
        return true;
    }

    private static int Write(object? value, ComVariant* result)
    {
        if (result != null)
        {
            *result = ToVariant(value);
        }

        return Com.Ok;
    }

    private static ComVariant ToVariant(object? value)
    {
        switch (value)
        {
            case null:
                return ComVariant.Null;
            case string text:
                return ComVariant.Create(text);
            case bool flag:
                return ComVariant.Create(flag);
            case DateTime time:
                return ComVariant.Create(time);
            case Enum:
                return ToVariant(Convert.ChangeType(value, Enum.GetUnderlyingType(value.GetType()), CultureInfo.InvariantCulture));
            case char or Guid:
                return ComVariant.Create(value.ToString()!);
            case int or short or sbyte or byte or ushort:
                return ComVariant.Create(Convert.ToInt32(value, CultureInfo.InvariantCulture));
            case uint or long or ulong or float or double or decimal: // the numbers of a script
                return ComVariant.Create(Convert.ToDouble(value, CultureInfo.InvariantCulture));
            case IList list when !IsVisible(value.GetType()):
                return ToArray(list);
            default:
                return ComVariant.CreateRaw(VarEnum.VT_DISPATCH, Create(value));
        }
    }

    private static ComVariant ToArray(IList list)
    {
        nint array = SafeArrayCreateVector(VtVariant, 0, (uint)list.Count);
        if (array == 0)
        {
            throw new OutOfMemoryException();
        }

        try
        {
            Com.Check(SafeArrayAccessData(array, out ComVariant* data));
            try
            {
                for (int i = 0; i < list.Count; i++)
                {
                    data[i] = ToVariant(list[i]);
                }
            }
            finally
            {
                _ = SafeArrayUnaccessData(array);
            }
        }
        catch
        {
            _ = SafeArrayDestroy(array); // with what is in it
            throw;
        }

        return ComVariant.CreateRaw(VarEnum.VT_ARRAY | VarEnum.VT_VARIANT, array);
    }

    [LibraryImport("oleaut32")]
    private static partial nint SafeArrayCreateVector(ushort type, int first, uint count);

    [LibraryImport("oleaut32")]
    private static partial int SafeArrayDestroy(nint array);

    [LibraryImport("oleaut32")]
    private static partial uint SafeArrayGetDim(nint array);

    [LibraryImport("oleaut32")]
    private static partial int SafeArrayGetLBound(nint array, uint dimension, out int bound);

    [LibraryImport("oleaut32")]
    private static partial int SafeArrayGetUBound(nint array, uint dimension, out int bound);

    [LibraryImport("oleaut32")]
    private static partial int SafeArrayAccessData(nint array, out ComVariant* data);

    [LibraryImport("oleaut32")]
    private static partial int SafeArrayUnaccessData(nint array);
}
