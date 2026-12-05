using System.Globalization;
using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.UnityProjects;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing.Prefabs;
using AssetRipper.SourceGenerated.Classes.ClassID_1034;

namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed class NodeFileCollection : ExportCollection
{
    private const string EntitiesKey = "entities";
    private const string SceneClass = "DefaultAsset";
    private const string PrefabClass = "GameObject";

    private readonly GameObjectHierarchyObject hierarchy;
    private readonly IReadOnlyList<IUnityObjectBase> members;
    private readonly HashSet<IUnityObjectBase> memberSet;
    private readonly AzureNihilEngineMapping mapping;
    private readonly RecordTable records;
    private readonly GapReport gaps;
    private readonly Lazy<NodeFile> nodes;

    public NodeFileCollection(IAssetExporter exporter, GameObjectHierarchyObject hierarchy, AzureNihilEngineMapping mapping, RecordTable records, GapReport gaps)
    {
        AssetExporter = exporter;
        this.hierarchy = hierarchy;
        this.mapping = mapping;
        this.records = records;
        this.gaps = gaps;
        members = [.. hierarchy.Assets, hierarchy];
        memberSet = new HashSet<IUnityObjectBase>(members, ReferenceEqualityComparer.Instance);
        nodes = new Lazy<NodeFile>(() => NodeSource.Read(hierarchy, records, gaps, Name));
        GUID = UnityGuid.Parse(EntityFileCollection.StableGuid(IdentityOf(hierarchy)).ToString("N", CultureInfo.InvariantCulture));
    }

    public override UnityGuid GUID { get; }

    public override IAssetExporter AssetExporter { get; }

    public override AssetCollection File => IdentityOf(hierarchy).Collection;

    public override IEnumerable<IUnityObjectBase> Assets => members;

    public override string Name => hierarchy is SceneHierarchyObject scene ? scene.Scene.Name : ((PrefabHierarchyObject)hierarchy).Root.Name;

    internal NodeFile Nodes => nodes.Value;

    public override bool Contains(IUnityObjectBase asset) => memberSet.Contains(asset);

    public override long GetExportID(IExportContainer container, IUnityObjectBase asset) => nodes.Value.KeyOf(asset);

    public override MetaPtr CreateExportPointer(IExportContainer container, IUnityObjectBase asset, bool isLocal)
    {
        long exportId = GetExportID(container, asset);
        return isLocal ? new MetaPtr(exportId) : new MetaPtr(exportId, GUID, AssetExporter.ToExportType(asset));
    }

    protected override string GetExportExtension(IUnityObjectBase asset) => mapping.ExtensionOf(hierarchy is SceneHierarchyObject ? SceneClass : PrefabClass);

    public override bool Export(IExportContainer container, string projectDirectory, FileSystem fileSystem)
    {
        string path = hierarchy is SceneHierarchyObject scene
            ? fileSystem.Path.Join(projectDirectory, scene.Scene.Path + "." + GetExportExtension(hierarchy))
            : PrefabPath(projectDirectory, fileSystem);
        Guid fileGuid = Guid.Parse(GUID.ToString());
        ReferenceResolver references = new(container, mapping, records, gaps, fileGuid, null);
        ObjectValue entities = new NodeEntityWriter(nodes.Value, fileGuid, Name, references, mapping, records, gaps, Name).Write();
        foreach (KeyValuePair<string, Value> entity in entities.Fields)
        {
            long key = long.Parse(entity.Key, CultureInfo.InvariantCulture);
            ReferenceLedger.Export(fileGuid, key, key == nodes.Value.RootKey);
        }
        if (entities.Count == 0)
        {
            return true;
        }
        ObjectValue document = new();
        document.Add(EntitiesKey, entities);
        fileSystem.Directory.Create(fileSystem.Path.GetDirectoryName(path));
        fileSystem.File.WriteAllBytes(path, JsonValueWriter.Write(document, path));
        INativeFormatImporter importer = NativeFormatImporter.Create(container.File, container.ExportVersion);
        importer.MainObjectFileID = nodes.Value.RootKey;
        ExportMeta(container, new Meta(GUID, importer), path, fileSystem);
        WriteSkeletons(container, projectDirectory, fileSystem);
        return true;
    }

    private void WriteSkeletons(IExportContainer container, string projectDirectory, FileSystem fileSystem)
    {
        foreach (SkeletonRoot root in SkeletonPlans.PlanOf(nodes.Value).Roots.Values)
        {
            if (!SkeletonPlans.TakeUnwritten(root.Asset))
            {
                continue;
            }
            string path = SkeletonAssetFile.Write(root.Asset, projectDirectory, fileSystem);
            INativeFormatImporter importer = NativeFormatImporter.Create(container.File, container.ExportVersion);
            importer.MainObjectFileID = SkeletonAssetFile.MainKey;
            ExportMeta(container, new Meta(UnityGuid.Parse(root.Asset.Guid.ToString("N", CultureInfo.InvariantCulture)), importer), path, fileSystem);
        }
    }

    private string PrefabPath(string projectDirectory, FileSystem fileSystem)
    {
        IUnityObjectBase main = IdentityOf(hierarchy);
        string directory = fileSystem.Path.Join(projectDirectory, FileSystem.FixInvalidPathCharacters(main.GetBestDirectory()));
        fileSystem.Directory.Create(directory);
        return fileSystem.Path.Join(directory, GetUniqueFileName(main, directory, fileSystem));
    }

    private static IUnityObjectBase IdentityOf(GameObjectHierarchyObject hierarchy)
    {
        if (hierarchy is PrefabHierarchyObject prefab)
        {
            return prefab.Root;
        }
        IUnityObjectBase? first = null;
        foreach (IUnityObjectBase gameObject in hierarchy.GameObjects)
        {
            if (first is null || string.CompareOrdinal(gameObject.Collection.Name, first.Collection.Name) is var order && (order < 0 || (order == 0 && gameObject.PathID < first.PathID)))
            {
                first = gameObject;
            }
        }
        return first ?? hierarchy;
    }
}
