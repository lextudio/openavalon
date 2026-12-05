// Checks that every PresentationCore/WindowsBase member ProGPU.Wpf references exists in the PresentationCore/WindowsBase
// LibreWPF ships.
//
// Usage: dotnet run tools/CheckProGpuWpfSurface.cs -- <feed-dir> <allowlist>
//        dotnet run tools/CheckProGpuWpfSurface.cs -- <ProGPU.Wpf.dll> <PresentationCore.dll> <WindowsBase.dll> <allowlist>
//
// ProGPU.Wpf compiles against the private compatibility PresentationCore/WindowsBase under
// LibreWPF/src/ProGPU.Compatibility, whose API is ProGPU's own and differs from the canonical one in
// LibreWPF.Transport. A member that exists only in that compile-time surface compiles cleanly and then fails
// where it is used: MissingMethodException under the JIT, and under NativeAOT ILC turns the whole calling
// method into a throw ("will always throw because: Missing method ..."). Nothing else notices, because
// ProGPU.Wpf.Tests runs against the compatibility assemblies too.
//
// Every reference that does not resolve is reported. A reference listed in the allowlist (known
// compatibility-only code still to be removed) is tolerated; any other fails the check, and so does an
// allowlist entry that no longer occurs, so the list only shrinks.
using System.Collections.Immutable;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

byte[] consumerImage, coreImage, baseImage;
string allowlistPath;
if (args.Length == 2 && Directory.Exists(args[0]))
{
    consumerImage = Extract(args[0], "LibreWPF.ProGPU.", "lib/net10.0/ProGPU.Wpf.dll");
    coreImage = Extract(args[0], "LibreWPF.Transport.", "lib/net10.0/PresentationCore.dll");
    baseImage = Extract(args[0], "LibreWPF.Transport.", "lib/net10.0/WindowsBase.dll");
    allowlistPath = args[1];
}
else if (args.Length == 4)
{
    (consumerImage, coreImage, baseImage) = (File.ReadAllBytes(args[0]), File.ReadAllBytes(args[1]), File.ReadAllBytes(args[2]));
    allowlistPath = args[3];
}
else
{
    Console.Error.WriteLine("usage: CheckProGpuWpfSurface <feed-dir> <allowlist> | <ProGPU.Wpf.dll> <PresentationCore.dll> <WindowsBase.dll> <allowlist>");
    return 2;
}

// Read from memory: no temp file to delete and no file handle held open (a Windows lane cannot delete an open file).
var readers = new List<PEReader>();
var consumer = Open(consumerImage);
var targets = new Dictionary<string, Target>(StringComparer.Ordinal)
{
    ["PresentationCore"] = new Target(Open(coreImage)),
    ["WindowsBase"] = new Target(Open(baseImage)),
};

var missing = new SortedSet<string>(StringComparer.Ordinal);
var names = new NameProvider();

foreach (var handle in consumer.TypeReferences)
{
    if (TargetOf(handle) is { } target && target.Find(TypeRefName(handle)) is null && !target.IsForwarded(TypeRefName(handle)))
    {
        missing.Add($"T:{TypeRefName(handle)}");
    }
}

foreach (var handle in consumer.MemberReferences)
{
    var reference = consumer.GetMemberReference(handle);
    if (reference.Parent.Kind != HandleKind.TypeReference)
    {
        continue; // a generic instantiation or a vararg call site: not a member of a non-generic WPF type
    }

    var typeHandle = (TypeReferenceHandle)reference.Parent;
    if (TargetOf(typeHandle) is not { } target || target.Find(TypeRefName(typeHandle)) is not { } declaring)
    {
        continue; // a missing type is reported above; a type of another assembly is not this check's
    }

    var name = consumer.GetString(reference.Name);
    var signature = reference.GetKind() == MemberReferenceKind.Method
        ? MethodSignatureText(reference.DecodeMethodSignature(names, null))
        : reference.DecodeFieldSignature(names, null);
    if (!HasMember(target, declaring, name, reference.GetKind(), signature))
    {
        missing.Add($"M:{TypeRefName(typeHandle)}::{name}{(reference.GetKind() == MemberReferenceKind.Method ? signature : " : " + signature)}");
    }
}

var allowed = File.ReadAllLines(allowlistPath)
    .Select(l => l.Trim())
    .Where(l => l.Length > 0 && !l.StartsWith('#'))
    .ToHashSet(StringComparer.Ordinal);
var unexpected = missing.Where(m => !allowed.Contains(m)).ToList();
var stale = allowed.Where(a => !missing.Contains(a)).Order(StringComparer.Ordinal).ToList();

Console.WriteLine($"  {missing.Count} ProGPU.Wpf reference(s) to PresentationCore/WindowsBase do not resolve against the shipped assemblies; {missing.Count - unexpected.Count} allowlisted.");
foreach (var m in unexpected)
{
    Console.Error.WriteLine($"  not in the shipped assemblies: {m}");
}
foreach (var s in stale)
{
    Console.Error.WriteLine($"  allowlisted but gone (remove it from {Path.GetFileName(allowlistPath)}): {s}");
}
if (unexpected.Count > 0)
{
    Console.Error.WriteLine("  ProGPU.Wpf compiles against the compatibility PresentationCore/WindowsBase; use a member the canonical assemblies have.");
}

foreach (var reader in readers)
{
    reader.Dispose();
}
return unexpected.Count > 0 || stale.Count > 0 ? 1 : 0;

byte[] Extract(string feed, string idPrefix, string entryName)
{
    var package = Directory.GetFiles(feed, idPrefix + "*.nupkg")
        .Where(p => char.IsDigit(Path.GetFileName(p)[idPrefix.Length]))
        .OrderByDescending(File.GetLastWriteTimeUtc)
        .FirstOrDefault() ?? throw new FileNotFoundException($"no {idPrefix}*.nupkg in {feed}");
    using var zip = ZipFile.OpenRead(package);
    var entry = zip.GetEntry(entryName) ?? throw new FileNotFoundException($"{entryName} is not in {Path.GetFileName(package)}");
    using var source = entry.Open();
    using var image = new MemoryStream();
    source.CopyTo(image);
    return image.ToArray();
}

MetadataReader Open(byte[] image)
{
    var pe = new PEReader(ImmutableArray.Create(image));
    readers.Add(pe);
    return pe.GetMetadataReader();
}

Target? TargetOf(TypeReferenceHandle handle)
{
    var scope = consumer.GetTypeReference(handle).ResolutionScope;
    while (scope.Kind == HandleKind.TypeReference)
    {
        scope = consumer.GetTypeReference((TypeReferenceHandle)scope).ResolutionScope;
    }

    return scope.Kind == HandleKind.AssemblyReference
        && targets.TryGetValue(consumer.GetString(consumer.GetAssemblyReference((AssemblyReferenceHandle)scope).Name), out var target)
        ? target : null;
}

string TypeRefName(TypeReferenceHandle handle)
{
    var type = consumer.GetTypeReference(handle);
    var name = consumer.GetString(type.Name);
    if (type.ResolutionScope.Kind == HandleKind.TypeReference)
    {
        return TypeRefName((TypeReferenceHandle)type.ResolutionScope) + "+" + name;
    }

    var ns = consumer.GetString(type.Namespace);
    return ns.Length == 0 ? name : ns + "." + name;
}

static string MethodSignatureText(MethodSignature<string> signature) =>
    (signature.GenericParameterCount > 0 ? $"`{signature.GenericParameterCount}" : "")
    + "(" + string.Join(",", signature.ParameterTypes) + ")" + signature.ReturnType
    + (signature.Header.IsInstance ? "" : " static");

bool HasMember(Target target, TypeDefinitionHandle typeHandle, string name, MemberReferenceKind kind, string signature)
{
    var reader = target.Reader;
    var provider = new NameProvider();
    for (var current = (Target: target, Type: (TypeDefinitionHandle?)typeHandle); current.Type is { } handle;)
    {
        var definition = current.Target.Reader.GetTypeDefinition(handle);
        var currentReader = current.Target.Reader;
        var currentProvider = provider;
        if (kind == MemberReferenceKind.Method)
        {
            foreach (var m in definition.GetMethods())
            {
                var method = currentReader.GetMethodDefinition(m);
                if (currentReader.GetString(method.Name) == name
                    && MethodSignatureText(method.DecodeSignature(currentProvider, null)) == signature)
                {
                    return true;
                }
            }
        }
        else
        {
            foreach (var f in definition.GetFields())
            {
                var field = currentReader.GetFieldDefinition(f);
                if (currentReader.GetString(field.Name) == name && field.DecodeSignature(currentProvider, null) == signature)
                {
                    return true;
                }
            }
        }

        // The runtime resolves a member reference up the base chain; follow it while it stays in the checked assemblies.
        var baseType = definition.BaseType;
        if (baseType.IsNil)
        {
            return false;
        }
        if (baseType.Kind == HandleKind.TypeDefinition)
        {
            current = (current.Target, (TypeDefinitionHandle)baseType);
            continue;
        }
        if (baseType.Kind != HandleKind.TypeReference)
        {
            return true; // a generic base: not resolvable here, do not report
        }

        var baseRef = currentReader.GetTypeReference((TypeReferenceHandle)baseType);
        var scope = baseRef.ResolutionScope;
        if (scope.Kind != HandleKind.AssemblyReference
            || !targets.TryGetValue(currentReader.GetString(currentReader.GetAssemblyReference((AssemblyReferenceHandle)scope).Name), out var next))
        {
            // The base is outside PresentationCore/WindowsBase (System.Object, ValueType, Enum...), whose members are not loaded here:
            // a reference to one of System.Object's own is fine; anything else is reported (allowlist it, with the reason, if it really
            // is a framework base member).
            return kind == MemberReferenceKind.Method && name is "ToString" or "Equals" or "GetHashCode" or "GetType" or "Finalize" or "MemberwiseClone";
        }
        var baseName = NameProvider.Qualified(currentReader, baseRef);
        if (next.Find(baseName) is not { } nextHandle)
        {
            return true;
        }
        current = (next, nextHandle);
    }

    return false;
}

sealed class Target
{
    private readonly Dictionary<string, TypeDefinitionHandle> _types = new(StringComparer.Ordinal);
    private readonly HashSet<string> _forwarded = new(StringComparer.Ordinal);

    public Target(MetadataReader reader)
    {
        Reader = reader;
        foreach (var handle in reader.TypeDefinitions)
        {
            _types[FullName(handle)] = handle;
        }
        foreach (var handle in reader.ExportedTypes)
        {
            var exported = reader.GetExportedType(handle);
            var ns = reader.GetString(exported.Namespace);
            var name = reader.GetString(exported.Name);
            _forwarded.Add(ns.Length == 0 ? name : ns + "." + name);
        }
    }

    public MetadataReader Reader { get; }

    public TypeDefinitionHandle? Find(string fullName) => _types.TryGetValue(fullName, out var handle) ? handle : null;

    public bool IsForwarded(string fullName) => _forwarded.Contains(fullName);

    private string FullName(TypeDefinitionHandle handle)
    {
        var type = Reader.GetTypeDefinition(handle);
        var name = Reader.GetString(type.Name);
        if (type.GetDeclaringType() is { IsNil: false } declaring)
        {
            return FullName(declaring) + "+" + name;
        }

        var ns = Reader.GetString(type.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }
}

// Type names without assemblies, so a signature read from ProGPU.Wpf and one read from PresentationCore compare as text.
sealed class NameProvider : ISignatureTypeProvider<string, object?>
{
    public static string Qualified(MetadataReader reader, TypeReference type)
    {
        var name = reader.GetString(type.Name);
        if (type.ResolutionScope.Kind == HandleKind.TypeReference)
        {
            return Qualified(reader, reader.GetTypeReference((TypeReferenceHandle)type.ResolutionScope)) + "+" + name;
        }

        var ns = reader.GetString(type.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode.ToString();
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle handle, byte rawTypeKind) => Qualified(r, r.GetTypeReference(handle));
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle handle, byte rawTypeKind)
    {
        var type = r.GetTypeDefinition(handle);
        var name = r.GetString(type.Name);
        if (type.GetDeclaringType() is { IsNil: false } declaring)
        {
            return GetTypeFromDefinition(r, declaring, rawTypeKind) + "+" + name;
        }

        var ns = r.GetString(type.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }
    public string GetTypeFromSpecification(MetadataReader r, object? context, TypeSpecificationHandle handle, byte rawTypeKind) =>
        r.GetTypeSpecification(handle).DecodeSignature(this, context);
    public string GetSZArrayType(string elementType) => elementType + "[]";
    public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[" + new string(',', shape.Rank - 1) + "]";
    public string GetByReferenceType(string elementType) => elementType + "&";
    public string GetPointerType(string elementType) => elementType + "*";
    public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => genericType + "<" + string.Join(",", typeArguments) + ">";
    public string GetGenericTypeParameter(object? context, int index) => "!" + index;
    public string GetGenericMethodParameter(object? context, int index) => "!!" + index;
    public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr(" + string.Join(",", signature.ParameterTypes) + ")" + signature.ReturnType;
    public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => isRequired ? unmodifiedType + " modreq(" + modifier + ")" : unmodifiedType;
    public string GetPinnedType(string elementType) => elementType;
}
