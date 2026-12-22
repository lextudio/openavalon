// Compares the public members of Microsoft's WebView2 assemblies with OpenAvalon's (methods by name and number of parameters):
// "-" lists what is missing, "+" what is there. A member that is there may still do nothing on some system: see doc/webview2-api.md.
// It reads the metadata only; nothing of Microsoft's is loaded. From the root of the repository, after a build of src/OpenAvalon.Web.WebView2.*:
//   dotnet run tests/WebView2/CompareApi.cs -- <microsoft.web.webview2 package>/lib_manual/netcoreapp3.0
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

foreach (string part in new[] { "Core", "Wpf", "WinForms" })
{
    var theirs = Read(Path.Combine(args[0], $"Microsoft.Web.WebView2.{part}.dll"));
    string name = $"OpenAvalon.Web.WebView2.{part}";
    var ours = Read(Directory.GetFiles($"src/{name}/bin", name + ".dll", SearchOption.AllDirectories).MaxBy(File.GetLastWriteTimeUtc)!);
    int all = theirs.Values.Sum(members => members.Count), have = theirs.Sum(type => ours.TryGetValue(type.Key, out var members) ? type.Value.Count(members.Contains) : 0);
    Console.WriteLine($"# {part}: {theirs.Keys.Count(ours.ContainsKey)} of {theirs.Count} types, {have} of {all} members");
    foreach (var (type, members) in theirs)
    {
        if (!ours.TryGetValue(type, out var own)) Console.WriteLine($"- {type} (no such type): {string.Join(", ", members)}");
        else
        {
            if (members.Except(own).ToArray() is { Length: > 0 } missing) Console.WriteLine($"- {type}: {string.Join(", ", missing)}");
            Console.WriteLine($"+ {type}: {string.Join(", ", members.Intersect(own))}");
        }
    }
}

static SortedDictionary<string, SortedSet<string>> Read(string path)
{
    using var file = new PEReader(File.OpenRead(path));
    MetadataReader reader = file.GetMetadataReader();
    var types = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
    foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
    {
        TypeDefinition type = reader.GetTypeDefinition(handle);
        TypeDefinition shown = type;
        if ((type.Attributes & TypeAttributes.VisibilityMask) != TypeAttributes.Public ||
            reader.GetString(type.Namespace) is not ("Microsoft.Web.WebView2.Core" or "Microsoft.Web.WebView2.Wpf" or "Microsoft.Web.WebView2.WinForms")) continue; // not the COM interfaces
        var members = new SortedSet<string>(StringComparer.Ordinal);
        bool IsSeen(MethodDefinitionHandle method) => !method.IsNil &&
            (reader.GetMethodDefinition(method).Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public;
        while (true)
        {
            Add(type);
            if (type.BaseType.IsNil || type.BaseType.Kind != HandleKind.TypeDefinition) break; // an interface, or a base of another assembly
            type = reader.GetTypeDefinition((TypeDefinitionHandle)type.BaseType);
        }
        types[reader.GetString(shown.Name)] = members;

        void Add(TypeDefinition type)
        {
            foreach (PropertyDefinitionHandle p in type.GetProperties())
            {
                PropertyDefinition property = reader.GetPropertyDefinition(p);
                PropertyAccessors accessors = property.GetAccessors();
                if (IsSeen(accessors.Getter)) members.Add(reader.GetString(property.Name));
                if (IsSeen(accessors.Setter)) members.Add(reader.GetString(property.Name) + " (set)");
            }
            foreach (EventDefinitionHandle e in type.GetEvents())
                if (IsSeen(reader.GetEventDefinition(e).GetAccessors().Adder)) members.Add(reader.GetString(reader.GetEventDefinition(e).Name) + " (event)");
            foreach (MethodDefinitionHandle m in type.GetMethods())
            {
                MethodDefinition method = reader.GetMethodDefinition(m);
                string name = reader.GetString(method.Name);
                if (!IsSeen(m) || name == ".ctor" || (method.Attributes & MethodAttributes.SpecialName) != 0) continue;
                BlobReader signature = reader.GetBlobReader(method.Signature);
                if (signature.ReadSignatureHeader().IsGeneric) signature.ReadCompressedInteger();
                members.Add($"{name}/{signature.ReadCompressedInteger()}");
            }
            foreach (FieldDefinitionHandle f in type.GetFields())
            {
                FieldDefinition field = reader.GetFieldDefinition(f);
                if ((field.Attributes & FieldAttributes.FieldAccessMask) == FieldAttributes.Public && (field.Attributes & FieldAttributes.SpecialName) == 0) members.Add(reader.GetString(field.Name));
            }
        }
    }
    return types;
}
