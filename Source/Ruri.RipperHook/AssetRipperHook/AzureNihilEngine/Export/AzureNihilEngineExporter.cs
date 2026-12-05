using System.Collections.Concurrent;
using AssetRipper.Assets;
using AssetRipper.Export.UnityProjects;
using AssetRipper.IO.Files;
using AssetRipper.Processing.Prefabs;
using AssetRipper.SourceGenerated.Classes.ClassID_1120;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_128;
using AssetRipper.SourceGenerated.Classes.ClassID_240;
using AssetRipper.SourceGenerated.Classes.ClassID_74;

namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed class AzureNihilEngineExporter(AzureNihilEngineMapping mapping, EngineTypes types, RecordTable records, GapReport gaps) : IAssetExporter
{
    private readonly EntityDocumentBuilder builder = new(mapping, types, records, gaps);

    private readonly ConcurrentDictionary<GameObjectHierarchyObject, NodeFileCollection> nodeCollections = new(ReferenceEqualityComparer.Instance);

    private readonly ConcurrentDictionary<IAudioMixer, MixerFileCollection> mixerCollections = new(ReferenceEqualityComparer.Instance);

    public bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out IExportCollection? exportCollection)
    {
        ClassRow row = mapping.RowOf(asset.ClassName);
        if (asset.MainAsset is GameObjectHierarchyObject hierarchy)
        {
            NodeFileCollection nodes = nodeCollections.GetOrAdd(hierarchy, key => new NodeFileCollection(this, key, mapping, records, gaps));
            SkeletonPlans.Configure(NodeFiles);
            if (nodes.Contains(asset))
            {
                exportCollection = nodes;
                return true;
            }
        }
        if (asset.MainAsset is IAudioMixer mixer && mapping.RowOf(mixer.ClassName).Kind == ClassKind.Container)
        {
            MixerFileCollection mixers = mixerCollections.GetOrAdd(mixer, key => new MixerFileCollection(this, key, mapping, gaps));
            if (mixers.Contains(asset))
            {
                exportCollection = mixers;
                return true;
            }
        }
        if (asset is IAnimationClip clip && mapping.RowOf(clip.ClassName).Kind == ClassKind.Container)
        {
            exportCollection = new ClipFileCollection(this, clip, mapping, records, gaps);
            return true;
        }
        if (asset.MainAsset is ILightingDataAsset)
        {
            exportCollection = new SkipExportCollection(this, asset);
            return true;
        }
        if (row.Kind == ClassKind.Payload || asset.MainAsset is IFont)
        {
            exportCollection = null;
            return false;
        }
        if (IsConvertible(asset))
        {
            exportCollection = new EntityFileCollection(this, GroupOf(asset), mapping, builder, records, gaps);
            return true;
        }
        if (asset.Collection is not UnityYamlAssetCollection { Entry.Kind: ProjectFileKind.Script })
        {
            gaps.Add(GapCategories.UnmappedClass, row.Kind == ClassKind.Scripted ? $"{asset.ClassName} (component of a game object)" : asset.ClassName);
        }
        exportCollection = new SkipExportCollection(this, asset);
        return true;
    }

    private IReadOnlyList<(NodeFile File, string Where)> NodeFiles()
    {
        return [.. nodeCollections.Values.Select(static collection => (collection.Nodes, collection.Name))];
    }

    public AssetType ToExportType(IUnityObjectBase asset) => AssetType.Serialized;

    public bool ToUnknownExportType(Type type, out AssetType assetType)
    {
        assetType = AssetType.Serialized;
        return false;
    }

    private bool IsConvertible(IUnityObjectBase asset)
    {
        return mapping.RowOf(asset.ClassName).Kind switch
        {
            ClassKind.Scripted => asset is IMonoBehaviour { GameObjectP: null },
            ClassKind.Mapped => true,
            _ => false,
        };
    }

    private IReadOnlyList<IUnityObjectBase> GroupOf(IUnityObjectBase asset)
    {
        if (asset.Collection is not UnityYamlAssetCollection yaml)
        {
            return [asset];
        }
        List<IUnityObjectBase> members = new();
        foreach (IUnityObjectBase candidate in yaml)
        {
            if (IsConvertible(candidate))
            {
                members.Add(candidate);
            }
        }
        return members;
    }
}
