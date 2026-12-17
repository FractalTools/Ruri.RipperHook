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
    public const string FILE_NAME = "RuriIl2Cpp.tpk";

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
        string outputPath = Path.GetFullPath(args.Length > 2 ? args[2] : Path.Combine(RepoLayout.HookSourceRoot, "TypeTree", FILE_NAME));
        Console.WriteLine($"[Il2Cpp] headers={headers}");
        Console.WriteLine($"[Il2Cpp] dumpRoot={dumpRoot}");
        Console.WriteLine($"[Il2Cpp] output={outputPath}");

        TpkCollectionBlob collection = new();
        Il2CppTypeTree.Manifest manifest = new();
        foreach (string file in Directory.GetFiles(headers, "*.h").Order(StringComparer.Ordinal))
        {
            string stem = Path.GetFileNameWithoutExtension(file);
            string[] bits = stem.Split('-');
            string? max = bits.Length == 2 ? bits[1] : bits[2].Length == 0 ? null : bits[2];
            foreach (int wordSize in (int[])[32, 64])
            {
                Il2CppTypeTree.Header header = new(wordSize + "/" + stem, wordSize, bits[0], bits[1], max);
                CppTypeCollection types = new(wordSize);
                types.AddFromDeclarationText(TypeHeaderText(file, header));
                Il2CppTypeTree tree = new() { Structs = types.Types.Values.Where(static type => type.IsComplex && type.Fields.Count > 0).Select(ToStruct).ToList() };
                collection.Add(header.Key, new TpkJsonBlob { Text = tree.ToJson() });
                manifest.Headers.Add(header);
                Console.WriteLine($"[Il2Cpp]   {header.Key}: {tree.Structs.Count} types");
            }
        }
        foreach (string file in Directory.GetFiles(dumpRoot, Il2CppTypeTree.FILE_NAME, SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            DirectoryInfo version = Directory.GetParent(file)!;
            Il2CppTypeTree.Overlay overlay = new(version.Parent!.Name + "/" + version.Name, version.Parent.Name, version.Name);
            Il2CppTypeTree tree = Il2CppTypeTree.FromJson(File.ReadAllText(file));
            collection.Add(overlay.Key, new TpkJsonBlob { Text = tree.ToJson() });
            manifest.Overlays.Add(overlay);
            Console.WriteLine($"[Il2Cpp]   overlay {overlay.Key}: {tree.Structs.Count} types");
        }
        collection.Add(Il2CppTypeTree.MANIFEST_BLOB_NAME, new TpkJsonBlob { Text = manifest.ToJson() });
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        TpkFile.FromBlob(collection, TpkCompressionType.Brotli).WriteToFile(outputPath);
        Console.WriteLine($"[Il2Cpp] Wrote {manifest.Headers.Count} headers and {manifest.Overlays.Count} overlays: {new FileInfo(outputPath).Length / 1024.0:F1} KB");
        return 0;
    }

    private static string TypeHeaderText(string file, Il2CppTypeTree.Header header)
    {
        string text = (header.WordSize == 32 ? "#define IS_32BIT\n" : "") + File.ReadAllText(file);
        if (Il2CppTypeTree.CompareUnityVersions(header.Min, "5.3.6") >= 0 && header.Max is not null
            && Il2CppTypeTree.CompareUnityVersions(header.Max, "5.4.6") <= 0)
        {
            text += "struct VirtualInvokeData\n{\n    Il2CppMethodPointer methodPtr;\n    const MethodInfo* method;\n};";
        }
        return text;
    }

    private static Il2CppStruct ToStruct(CppType type) => new(type.Name, type.Kind.ToString(), type.Size, ToFields(type));

    private static List<Il2CppField> ToFields(CppType type) => type.Fields.Values.SelectMany(static fields => fields)
        .Select(static field => new Il2CppField(field.Name, field.Type.IsComplex && field.Type.Name.Length == 0 ? field.Type.Kind.ToString() : field.Type.TypeName,
            field.Offset, field.Size, field.Type.IsComplex && field.Type.Name.Length == 0 ? ToFields(field.Type) : null, field.Value))
        .ToList();
}
