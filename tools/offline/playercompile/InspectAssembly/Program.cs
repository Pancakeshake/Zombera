using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

// Reads an assembly's metadata without resolving its references (unlike Assembly.LoadFrom,
// which cannot load a Mono player assembly outside Unity). Prints the assembly references and
// the type/method names matching a filter, so "is this editor-only symbol really in the
// player build?" can be answered from the file.
if (args.Length == 0)
{
    Console.WriteLine("usage: InspectAssembly <assembly.dll> [type-name-filter]");
    return 2;
}

var path = args[0];
var filter = args.Length > 1 ? args[1] : null;

using var stream = File.OpenRead(path);
using var pe = new PEReader(stream);
if (!pe.HasMetadata)
{
    Console.WriteLine("no metadata");
    return 1;
}

var reader = pe.GetMetadataReader();

Console.WriteLine("assembly refs:");
foreach (var handle in reader.AssemblyReferences)
{
    var reference = reader.GetAssemblyReference(handle);
    Console.WriteLine($"  {reader.GetString(reference.Name)} {reference.Version}");
}

Console.WriteLine("type defs:");
foreach (var handle in reader.TypeDefinitions)
{
    var type = reader.GetTypeDefinition(handle);
    var ns = reader.GetString(type.Namespace);
    var name = reader.GetString(type.Name);
    if (filter != null
        && !name.Contains(filter, StringComparison.OrdinalIgnoreCase)
        && !ns.Contains(filter, StringComparison.OrdinalIgnoreCase))
    {
        continue;
    }

    Console.WriteLine($"  {ns}.{name}");
    foreach (var methodHandle in type.GetMethods())
    {
        var method = reader.GetMethodDefinition(methodHandle);
        Console.WriteLine($"    method {reader.GetString(method.Name)}");
    }
    foreach (var fieldHandle in type.GetFields())
    {
        var field = reader.GetFieldDefinition(fieldHandle);
        Console.WriteLine($"    field {reader.GetString(field.Name)}");
    }
}

Console.WriteLine("type refs:");
foreach (var handle in reader.TypeReferences)
{
    var type = reader.GetTypeReference(handle);
    var ns = reader.GetString(type.Namespace);
    var name = reader.GetString(type.Name);
    if (filter == null || name.Contains(filter, StringComparison.OrdinalIgnoreCase))
    {
        Console.WriteLine($"  {ns}.{name}");
    }
}
return 0;
