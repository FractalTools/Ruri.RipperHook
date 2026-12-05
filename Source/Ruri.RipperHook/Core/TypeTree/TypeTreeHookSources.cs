using System.Reflection;
using System.Reflection.Metadata;
using AssetRipper.SourceGenerated;
using Ruri.Hook.Attributes;

namespace Ruri.RipperHook.Core.TypeTree;

/// <summary>
/// The upstream methods type-tree hooks retarget: the <c>ReadRelease</c> of every generated version of each class some packed
/// build writes differently from its stock engine, found by name in the generated assembly's metadata so only those load.
/// </summary>
internal static class TypeTreeHookSources
{
    private const string GeneratedNamespace = "AssetRipper.SourceGenerated.Classes.ClassID_";

    [RetargetSources]
    internal static unsafe IEnumerable<MethodBase> ReadReleaseMethods()
    {
        HashSet<string> namespaces = new(StringComparer.Ordinal);
        foreach (ClassIDType classID in TypeTreeDatabase.DriftedClasses())
        {
            namespaces.Add(GeneratedNamespace + (int)classID);
        }

        Assembly generated = typeof(ClassIDType).Assembly;
        List<MethodBase> sources = new();
        if (!generated.TryGetRawMetadata(out byte* metadata, out int length))
        {
            return sources;
        }
        MetadataReader reader = new(metadata, length);
        foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
        {
            TypeDefinition definition = reader.GetTypeDefinition(handle);
            if (definition.Namespace.IsNil)
            {
                continue;
            }
            string typeNamespace = reader.GetString(definition.Namespace);
            if (!namespaces.Contains(typeNamespace) ||
                generated.GetType(typeNamespace + "." + reader.GetString(definition.Name)) is not { } type)
            {
                continue;
            }
            sources.AddRange(type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(method => method.Name == "ReadRelease"));
        }
        return sources;
    }
}
