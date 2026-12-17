using System.Text.Json;
using AssetRipper.Primitives;
using AssetRipper.Tpk;
using Ruri.RipperHook.Il2CppMethodDump;
using Ruri.Tpk.Pipeline;

namespace Ruri.Tpk.Il2Cpp;

/// <summary>
/// The IL2CPP lane of the packer: every runtime header of Il2CppInspectorRedux, parsed and laid out by a port of its
/// own declaration parser for both word sizes, plus every build whose engine moved those structures, stated as an
/// Il2Cpp.json beside that build's type tree dump. One blob per header and per such build.
/// </summary>
internal static class Il2CppTpkLane
{
    public const string Switch = "--il2cpp";

    public static string DefaultHeaders => Path.Combine(RepoLayout.Root, "ReferenceProjects", "Il2CppInspectorRedux",
        "Il2CppInspector.Common", "Cpp", "UnityHeaders");

    public static int Run(string[] args)
    {
        if (args.Length > 3)
        {
            throw new ArgumentException($"Usage: Ruri.Tpk {Switch} [<UnityHeaders directory>] [<TypeTree dump root>] [<output.tpk>]");
        }
        string headers = Path.GetFullPath(args.Length > 0 ? args[0] : DefaultHeaders);
        string dumpRoot = Path.GetFullPath(args.Length > 1 ? args[1] : Program.DefaultDumpRoot);
        string outputPath = Path.GetFullPath(args.Length > 2 ? args[2] : Path.Combine(RepoLayout.HookSourceRoot, "TypeTree", Il2CppLayoutBlob.RESOURCE_NAME));
        Console.WriteLine($"[Il2Cpp] headers={headers}");
        Console.WriteLine($"[Il2Cpp] dumpRoot={dumpRoot}");
        Console.WriteLine($"[Il2Cpp] output={outputPath}");

        TpkCollectionBlob collection = new();
        Il2CppLayoutBlob.Manifest manifest = new([], []);
        foreach (string file in Directory.GetFiles(headers, "*.h").Order(StringComparer.Ordinal))
        {
            string stem = Path.GetFileNameWithoutExtension(file);
            string[] bits = stem.Split('-');
            UnityVersion min = Bound(bits[1], UnityVersionType.MinValue, byte.MinValue);
            UnityVersion max = bits.Length == 2 ? Bound(bits[1], UnityVersionType.MaxValue, byte.MaxValue)
                : bits[2].Length == 0 ? UnityVersion.MaxVersion : Bound(bits[2], UnityVersionType.MaxValue, byte.MaxValue);
            foreach (int wordSize in (int[])[32, 64])
            {
                Il2CppLayoutBlob.Header header = new(wordSize + "/" + stem, wordSize, min.GetBits(), max.GetBits());
                CppTypeCollection types = new(wordSize);
                types.AddFromDeclarationText(TypeHeaderText(file, wordSize, min, max));
                List<Il2CppStruct> structs = types.Types.Values.Where(static type => type.IsComplex && type.Fields.Count > 0).Select(ToStruct).ToList();
                collection.Add(header.Key, new TpkJsonBlob { Text = JsonSerializer.Serialize(structs.ToDictionary(static type => type.Name, ToLayout)) });
                manifest.Headers.Add(header);
                Console.WriteLine($"[Il2Cpp]   {header.Key}: {structs.Count} types");
            }
        }
        foreach (string file in Directory.GetFiles(dumpRoot, Il2CppTypeTree.FILE_NAME, SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            DirectoryInfo version = Directory.GetParent(file)!;
            Il2CppLayoutBlob.Overlay overlay = new(version.Parent!.Name + "/" + version.Name, version.Parent.Name, version.Name);
            Il2CppTypeTree tree = JsonSerializer.Deserialize<Il2CppTypeTree>(File.ReadAllText(file))!;
            collection.Add(overlay.Key, new TpkJsonBlob { Text = JsonSerializer.Serialize(tree.Structs.ToDictionary(static type => type.Name, ToLayout)) });
            manifest.Overlays.Add(overlay);
            Console.WriteLine($"[Il2Cpp]   overlay {overlay.Key}: {tree.Structs.Count} types");
        }
        collection.Add(Il2CppLayoutBlob.MANIFEST_NAME, new TpkJsonBlob { Text = JsonSerializer.Serialize(manifest) });
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        TpkFile.FromBlob(collection, TpkCompressionType.Brotli).WriteToFile(outputPath);
        Console.WriteLine($"[Il2Cpp] Wrote {manifest.Headers.Count} headers and {manifest.Overlays.Count} overlays: {new FileInfo(outputPath).Length / 1024.0:F1} KB");
        return 0;
    }

    private static UnityVersion Bound(string version, UnityVersionType type, byte number) => version.Any(char.IsLetter)
        ? UnityVersion.Parse(version)
        : UnityVersion.Parse(version).ChangeType(type).ChangeTypeNumber(number);

    private static string TypeHeaderText(string file, int wordSize, UnityVersion min, UnityVersion max)
    {
        string text = (wordSize == 32 ? "#define IS_32BIT\n" : "") + File.ReadAllText(file);
        if (min >= Bound("5.3.6", UnityVersionType.MinValue, byte.MinValue) && max <= Bound("5.4.6", UnityVersionType.MaxValue, byte.MaxValue))
        {
            text += "struct VirtualInvokeData\n{\n    Il2CppMethodPointer methodPtr;\n    const MethodInfo* method;\n};";
        }
        return text;
    }

    private static Il2CppLayoutBlob.Struct ToLayout(Il2CppStruct type)
    {
        Dictionary<string, int> offsets = [];
        AddOffsets(offsets, type.Fields, 0);
        return new Il2CppLayoutBlob.Struct(type.Size / 8, offsets);
    }

    private static void AddOffsets(Dictionary<string, int> offsets, List<Il2CppField> fields, int origin)
    {
        foreach (Il2CppField field in fields)
        {
            offsets.TryAdd(field.Name, (origin + field.Offset) / 8);
            if (field.Fields is not null)
            {
                AddOffsets(offsets, field.Fields, origin + field.Offset);
            }
        }
    }

    private static Il2CppStruct ToStruct(CppType type) => new(type.Name, type.Kind.ToString(), type.Size, ToFields(type));

    private static List<Il2CppField> ToFields(CppType type) => type.Fields.Values.SelectMany(static fields => fields)
        .Select(static field => new Il2CppField(field.Name, field.Type.IsComplex && field.Type.Name.Length == 0 ? field.Type.Kind.ToString() : field.Type.TypeName,
            field.Offset, field.Size, field.Type.IsComplex && field.Type.Name.Length == 0 ? ToFields(field.Type) : null, field.Value))
        .ToList();
}
