using System.Globalization;
using AssetRipper.Export.UnityProjects;
using AssetRipper.IO.Files;

namespace Ruri.RipperHook.AzureNihilEngine;

internal static class SkeletonAssetFile
{
    public const long MainKey = 100000;

    private const string FolderName = "Skeleton";
    private const string Extension = ".asset";
    private const string TableType = "Ruri.Engine.SkeletonTable";

    public static string Write(SkeletonAssetData asset, string projectDirectory, FileSystem fileSystem)
    {
        ObjectValue table = new();
        table.Add("jointTokens", EngineValues.Texts(asset.Paths));
        table.Add("jointSourcePaths", EngineValues.Texts(asset.Paths));
        ArrayValue parents = new();
        foreach (int parent in asset.Parents)
        {
            parents.Items.Add(ScalarValue.FromInteger(parent));
        }
        table.Add("parentIndices", parents);
        ArrayValue translations = new();
        ArrayValue rotations = new();
        ArrayValue scales = new();
        for (int index = 0; index < asset.Paths.Length; index++)
        {
            translations.Items.Add(EngineValues.Vector3(asset.Translations[index].X, asset.Translations[index].Y, asset.Translations[index].Z));
            rotations.Items.Add(EngineValues.Vector4(asset.Rotations[index].X, asset.Rotations[index].Y, asset.Rotations[index].Z, asset.Rotations[index].W));
            scales.Items.Add(EngineValues.Vector3(asset.Scales[index].X, asset.Scales[index].Y, asset.Scales[index].Z));
        }
        table.Add("restTranslations", translations);
        table.Add("restRotations", rotations);
        table.Add("restScales", scales);
        ObjectValue components = new();
        components.Add(TableType, table);
        ObjectValue entity = new();
        entity.Add("components", components);
        ObjectValue entities = new();
        entities.Add(MainKey.ToString(CultureInfo.InvariantCulture), entity);
        ObjectValue document = new();
        document.Add("entities", entities);
        string directory = fileSystem.Path.Join(projectDirectory, "Assets", FolderName);
        fileSystem.Directory.Create(directory);
        string path = fileSystem.Path.Join(directory, $"{FileSystem.FixInvalidPathCharacters(asset.Name)}_{asset.Guid.ToString("N", CultureInfo.InvariantCulture)[..8]}{Extension}");
        fileSystem.File.WriteAllBytes(path, JsonValueWriter.Write(document, path));
        ReferenceLedger.Export(asset.Guid, MainKey, true);
        return path;
    }
}
