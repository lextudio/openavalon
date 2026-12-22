using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace OpenAvalon.Web.WebView2.Core.Backends;

/// <summary>
/// The objects of the host (<see cref="Microsoft.Web.WebView2.Core.CoreWebView2.AddHostObjectToScript"/>) for an engine that has
/// none of its own: the script that stands for them in the page, and what answers its calls. The backend carries texts between
/// the two. Used on the thread of the web view.
/// </summary>
public sealed class WebViewHostObjects
{
    private const int MaximumDepth = 32; // of arrays, which may contain themselves

    /// <summary>
    /// A JavaScript expression: a function of two functions, <c>post(text)</c>, which sends a text to the host (for
    /// <see cref="Receive"/>), and <c>call(text)</c>, which waits for the host's answer (<see cref="Answer"/>). It returns
    /// <c>hostObjects</c>, for <c>chrome.webview.hostObjects</c>, and <c>answer(id, text)</c>, which the script of
    /// <see cref="Receive"/> calls.
    /// </summary>
    public const string Script = """
        ((post, call) => {
            // d: the document, o: the name or the number of an object, p: the members on the way, k: what to do, a: the arguments.
            const document = Math.random().toString(36).slice(2) + Date.now().toString(36);
            const waiting = new Map();
            const freed = typeof FinalizationRegistry === "undefined" ? null :
                new FinalizationRegistry(o => post("0\n" + JSON.stringify({ d: document, o, k: "release" })));
            let last = 0;
            const encode = value => {
                if (value === undefined || value === null) return null;
                switch (typeof value) {
                    case "boolean": case "string": return value;
                    case "number": return Number.isFinite(value) ? value : { $n: String(value) };
                    case "object":
                        if (value instanceof Date) return { $d: value.getTime() };
                        if (Array.isArray(value)) return Array.from(value, encode);
                }
                throw new TypeError("An object or a function of the page cannot be passed to the host.");
            };
            const request = (holder, p, k, a) => JSON.stringify({ d: document, o: holder.o, p, k, a: a.map(encode) });
            // make: the proxy of an object; self: what stands for the member that was asked for, where that is a method.
            const read = (text, holder, make, self) => {
                const decode = value => {
                    if (value === null || typeof value !== "object") return value;
                    if (Array.isArray(value)) return value.map(decode);
                    if ("$d" in value) return new Date(value.$d);
                    if ("$n" in value) return Number(value.$n);
                    if ("$s" in value) return make(holder);
                    if ("$m" in value) return self();
                    const held = { o: value.$h };
                    freed?.register(held, held.o);
                    return make(held);
                };
                const answer = JSON.parse(text);
                if (answer.e !== undefined) throw new Error(answer.e);
                return decode(answer.v);
            };

            const send = (holder, path, kind, values) => new Promise((resolve, reject) => {
                const text = request(holder, path, kind, values), id = ++last;
                waiting.set(id, { holder, path, resolve, reject });
                post(id + "\n" + text);
            });
            const answer = (id, text) => {
                const { holder, path, resolve, reject } = waiting.get(id);
                waiting.delete(id);
                try {
                    resolve(read(text, holder, o => later(o, [], true), () => later(holder, path, true)));
                } catch (error) {
                    reject(error);
                }
            };
            const ask = (holder, path, kind, values) =>
                read(call(request(holder, path, kind, values)) ?? '{"e":"The host does not answer."}', holder, now,
                    () => (...given) => ask(holder, path, "call", given));
            const local = name => name === Symbol.toPrimitive ? () => "[object HostObject]" : undefined;

            // A member of an object, asked for when it is awaited. What came from await itself must not be awaited again.
            const later = (holder, path, isSettled) => new Proxy(() => { }, {
                get(_, name) {
                    if (typeof name === "symbol" || name === "toJSON") return local(name);
                    if (name === "then" || name === "catch" || name === "finally") {
                        return isSettled ? undefined : (...given) => send(holder, path, "get", [])[name](...given);
                    }
                    switch (name) {
                        case "sync": return () => ask(holder, path, "get", []);
                        case "getHostProperty": return key => later(holder, [...path, key], false);
                        case "setHostProperty": return (key, value) => send(holder, [...path, key], "set", [value]);
                        case "applyHostFunction": return (...given) => send(holder, path, "call", given);
                    }
                    return later(holder, [...path, name], false);
                },
                set(_, name, value) {
                    if (typeof name === "symbol") return false;
                    send(holder, [...path, name], "set", [value]).catch(error => console.error(error));
                    return true;
                },
                apply: (_, self, given) => send(holder, path, "call", given),
            });

            // An object whose members answer at once.
            const now = holder => new Proxy(() => { }, {
                get(_, name) {
                    if (typeof name === "symbol" || name === "toJSON" || name === "then") return local(name);
                    switch (name) {
                        case "async": return () => later(holder, [], true);
                        case "getHostProperty": return key => ask(holder, [key], "get", []);
                        case "setHostProperty": return (key, value) => ask(holder, [key], "set", [value]);
                    }
                    return ask(holder, [name], "get", []);
                },
                set(_, name, value) {
                    if (typeof name === "symbol") return false;
                    ask(holder, [name], "set", [value]);
                    return true;
                },
            });

            const sync = new Proxy({}, { get: (_, name) => typeof name === "symbol" ? undefined : ask({ o: name }, [], "get", []) });
            const options = {};
            const hostObjects = new Proxy({}, {
                get(_, name) {
                    if (typeof name === "symbol" || name === "then") return undefined;
                    if (name === "sync") return sync;
                    if (name === "options") return options;
                    if (name === "cleanupSome") return () => { };
                    return later({ o: name }, [], false);
                },
            });
            return { hostObjects, answer };
        })
        """;

    private readonly Dictionary<string, object> _objects = new(StringComparer.Ordinal);
    private readonly Dictionary<int, object> _given = []; // objects that the page has got from members, by their numbers
    private string? _document;
    private int _lastGiven;

    /// <summary>Whether the pages may use them (<see cref="Microsoft.Web.WebView2.Core.CoreWebView2Settings.AreHostObjectsAllowed"/>).</summary>
    public bool IsAllowed { get; set; } = true;

    /// <summary>Gives the pages an object, in place of another one of this name.</summary>
    /// <exception cref="ArgumentException">Its type is not visible.</exception>
    [RequiresUnreferencedCode("The members of the object are found by reflection.")]
    public void Add(string name, object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Type type = value.GetType();
        if (!HostObjectMembers.IsVisible(type))
        {
            throw new ArgumentException($"A page can use only objects of types with [ComVisible(true)] or, for NativeAOT, [HostObject], which {type} does not have.", nameof(value));
        }

        _objects[name] = value;
    }

    /// <summary>Takes an object back. What the page has got from its members stays with the page.</summary>
    public void Remove(string name) => _objects.Remove(name);

    /// <summary>Takes a text that the page has sent with <c>post</c>.</summary>
    /// <param name="message">The text.</param>
    /// <param name="answer">An expression for the function <c>answer</c> of <see cref="Script"/> in that page.</param>
    /// <returns>The script that gives the page its answer, or null for none.</returns>
    public string? Receive(string message, string answer)
    {
        int end = message.IndexOf('\n');
        if (end < 0 || !int.TryParse(message.AsSpan(0, end), NumberStyles.None, CultureInfo.InvariantCulture, out int id))
        {
            return null;
        }

        string text = Answer(message[(end + 1)..]);
        return id == 0 ? null : $"{answer}({id.ToString(CultureInfo.InvariantCulture)}, \"{JsonEncodedText.Encode(text)}\")";
    }

    /// <summary>Answers a text that the page has given to <c>call</c>. An error is an answer too, which the page throws.</summary>
    public string Answer(string request)
    {
        using var buffer = new MemoryStream();
        try
        {
            object? value = Run(request);
            using var writer = new Utf8JsonWriter(buffer);
            writer.WriteStartObject();
            writer.WritePropertyName("v");
            Write(writer, value, 0);
            writer.WriteEndObject();
        }
        catch (Exception e)
        {
            if (e is TargetInvocationException { InnerException: { } inner })
            {
                e = inner;
            }

            buffer.SetLength(0);
            using var writer = new Utf8JsonWriter(buffer);
            writer.WriteStartObject();
            writer.WriteString("e", e.Message);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    private enum Mark
    {
        /// <summary>The object that the request names.</summary>
        Self,

        /// <summary>A method, which the page can call.</summary>
        Method,
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The objects come from Add, which says it.")]
    private object? Run(string request)
    {
        using JsonDocument document = JsonDocument.Parse(request);
        JsonElement root = document.RootElement;
        string kind = root.GetProperty("k").GetString()!, page = root.GetProperty("d").GetString()!;
        JsonElement named = root.GetProperty("o");
        if (kind == "release")
        {
            if (page == _document)
            {
                _given.Remove(named.GetInt32());
            }

            return null;
        }

        if (page != _document)
        {
            // The objects of the page before are of no more use.
            _document = page;
            _given.Clear();
        }

        if (!IsAllowed)
        {
            throw new InvalidOperationException("The settings of the web view do not allow objects of the host.");
        }

        object? target;
        if (named.ValueKind == JsonValueKind.Number ? !_given.TryGetValue(named.GetInt32(), out target) : !_objects.TryGetValue(named.GetString()!, out target))
        {
            throw new InvalidOperationException("The host has no object " + named + ".");
        }

        string[] path = [.. root.GetProperty("p").EnumerateArray().Select(name => name.GetString() ?? string.Empty)];
        if (path.Length == 0)
        {
            return kind == "get" ? Mark.Self : throw new InvalidOperationException("The object " + named + " is no function.");
        }

        foreach (string name in path.AsSpan(0, path.Length - 1))
        {
            target = Get(target, name);
            if (target is null or Mark || !HostObjectMembers.IsVisible(target.GetType()))
            {
                throw new InvalidOperationException(name + " is no object that the page can use.");
            }
        }

        object?[] arguments = [.. root.GetProperty("a").EnumerateArray().Select(Read)];
        return kind switch
        {
            "get" => Get(target, path[^1]),
            "set" => Set(target, path[^1], arguments[0]),
            _ => Call(target, path[^1], arguments),
        };
    }

    [RequiresUnreferencedCode("The members of the object are found by reflection.")]
    private static List<MemberInfo> Find(object target, string name)
    {
        HostObjectMembers members = HostObjectMembers.Of(target.GetType());
        return members.Find(members.GetId(name)) ?? throw new MissingMemberException("The object has no member " + name + ".");
    }

    [RequiresUnreferencedCode("The members of the object are found by reflection.")]
    private static object? Get(object target, string name) => Find(target, name)[0] switch
    {
        PropertyInfo { GetMethod.IsPublic: true } property => property.GetValue(target),
        FieldInfo field => field.GetValue(target),
        MethodInfo => Mark.Method,
        _ => throw new InvalidOperationException(name + " cannot be read."),
    };

    [RequiresUnreferencedCode("The members of the object are found by reflection.")]
    private static object? Set(object target, string name, object? value)
    {
        MemberInfo member = Find(target, name)[0];
        Type type = member switch
        {
            PropertyInfo { SetMethod.IsPublic: true } property => property.PropertyType,
            FieldInfo { IsInitOnly: false } field => field.FieldType,
            _ => throw new InvalidOperationException(name + " is read-only."),
        };
        if (!HostObjectMembers.TryConvert(value, type, out object? converted))
        {
            throw new ArgumentException("The value does not fit " + name + ".");
        }

        (member as PropertyInfo)?.SetValue(target, converted);
        (member as FieldInfo)?.SetValue(target, converted);
        return null;
    }

    [RequiresUnreferencedCode("The members of the object are found by reflection.")]
    private static object? Call(object target, string name, object?[] arguments)
    {
        bool isCounted = false;
        List<MemberInfo> members = Find(target, name);
        foreach (MethodInfo method in members.OfType<MethodInfo>())
        {
            if (HostObjectMembers.TryBind(method.GetParameters(), arguments, out object?[] bound, ref isCounted))
            {
                return method.Invoke(target, bound);
            }
        }

        throw members[0] is not MethodInfo ? new InvalidOperationException(name + " is no method.")
            : new ArgumentException(isCounted ? "The arguments do not fit " + name + "." : name + " takes another number of arguments.");
    }

    private static object? Read(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.True or JsonValueKind.False:
                return value.GetBoolean();
            case JsonValueKind.String:
                return value.GetString();
            case JsonValueKind.Number:
                return value.TryGetInt32(out int number) ? number : value.GetDouble();
            case JsonValueKind.Array:
                return value.EnumerateArray().Select(Read).ToArray();
            case JsonValueKind.Object when value.TryGetProperty("$d", out JsonElement time):
                return time.ValueKind == JsonValueKind.Number ? DateTime.UnixEpoch.AddMilliseconds(time.GetDouble()).ToLocalTime() : throw new ArgumentException("The date is not valid.");
            case JsonValueKind.Object:
                return value.GetProperty("$n").GetString() switch { "Infinity" => double.PositiveInfinity, "-Infinity" => double.NegativeInfinity, _ => double.NaN };
            default:
                return null;
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The objects come from Add, which says it.")]
    private void Write(Utf8JsonWriter writer, object? value, int depth)
    {
        void WriteMark(string name, Action write)
        {
            writer.WriteStartObject();
            writer.WritePropertyName(name);
            write();
            writer.WriteEndObject();
        }

        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case Mark mark:
                WriteMark(mark == Mark.Self ? "$s" : "$m", () => writer.WriteBooleanValue(true));
                break;
            case string or char or Guid:
                writer.WriteStringValue(value.ToString());
                break;
            case bool flag:
                writer.WriteBooleanValue(flag);
                break;
            case DateTime time:
                WriteMark("$d", () => writer.WriteNumberValue(Math.Round((time.ToUniversalTime() - DateTime.UnixEpoch).TotalMilliseconds)));
                break;
            case Enum:
                Write(writer, Convert.ChangeType(value, Enum.GetUnderlyingType(value.GetType()), CultureInfo.InvariantCulture), depth);
                break;
            case int or short or sbyte or byte or ushort or uint or long or ulong or float or double or decimal: // the numbers of a script
                double number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsFinite(number))
                {
                    writer.WriteNumberValue(number);
                }
                else
                {
                    WriteMark("$n", () => writer.WriteStringValue(double.IsNaN(number) ? "NaN" : number > 0 ? "Infinity" : "-Infinity"));
                }

                break;
            case IList list when !HostObjectMembers.IsVisible(value.GetType()):
                if (depth == MaximumDepth)
                {
                    throw new InvalidOperationException("The array is too deep.");
                }

                writer.WriteStartArray();
                foreach (object? item in list)
                {
                    Write(writer, item, depth + 1);
                }

                writer.WriteEndArray();
                break;
            default:
                if (!HostObjectMembers.IsVisible(value.GetType()))
                {
                    throw new ArgumentException($"A page can use only objects of types with [ComVisible(true)] or, for NativeAOT, [HostObject], which {value.GetType()} does not have.");
                }

                _given[++_lastGiven] = value;
                WriteMark("$h", () => writer.WriteNumberValue(_lastGiven));
                break;
        }
    }
}
