using AssetRipper.Assets;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Processing.Prefabs;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_33;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;

namespace Ruri.RipperHook.AzureNihilEngine;

internal static class NodeSource
{
    private const int DefaultAssetClassId = 1029;
    private const int PrefabInstanceClassId = 1001;

    public static NodeFile Read(GameObjectHierarchyObject hierarchy, RecordTable records, GapReport gaps, string file)
    {
        bool scene = hierarchy is SceneHierarchyObject;
        long rootKey = ExportIdHandler.GetMainExportID(scene ? DefaultAssetClassId : PrefabInstanceClassId);
        Dictionary<IUnityObjectBase, long> hosts = new(ReferenceEqualityComparer.Instance);
        List<NodeObject> ordered = new();
        HashSet<long> keys = new();
        foreach (ITransform root in RootsOf(hierarchy))
        {
            Collect(root, null, scene ? 0 : rootKey, ordered, keys, records, gaps, file);
        }
        if (scene)
        {
            hosts[hierarchy] = rootKey;
        }
        foreach (NodeObject node in ordered)
        {
            Place(node, hosts);
        }
        return new NodeFile(rootKey, scene, ordered, hosts);
    }

    private static IEnumerable<ITransform> RootsOf(GameObjectHierarchyObject hierarchy)
    {
        if (hierarchy is PrefabHierarchyObject prefab)
        {
            return prefab.Root.TryGetComponent(out ITransform? root) ? [root] : [];
        }
        List<ITransform> roots = new();
        foreach (IGameObject gameObject in hierarchy.GameObjects)
        {
            if (gameObject.IsRoot() && gameObject.TryGetComponent(out ITransform? transform))
            {
                roots.Add(transform);
            }
        }
        return roots.OrderBy(static transform => transform.RootOrder_C4).ThenBy(static transform => transform.PathID);
    }

    private static void Collect(ITransform transform, NodeObject? parent, long keyOverride, List<NodeObject> ordered, HashSet<long> keys, RecordTable records, GapReport gaps, string file)
    {
        IGameObject? gameObject = transform.GameObject_C4P;
        if (gameObject is null)
        {
            gaps.Add(GapCategories.UnreadableFile, "transform without a game object", file);
            return;
        }
        NodeObject node = new()
        {
            Key = keyOverride != 0 ? keyOverride : gameObject.PathID,
            GameObject = gameObject,
            Transform = transform,
            Name = gameObject.Name,
            Active = gameObject.GetIsActive(),
            ParentKey = parent?.Key ?? 0,
        };
        foreach (IComponent? component in gameObject.GetComponentAccessList())
        {
            if (component is null)
            {
                gaps.Add(GapCategories.UnreadableFile, "component missing from the file", file);
            }
            else if (component is not ITransform)
            {
                node.Components.Add(Describe(component, records, gaps, file));
            }
        }
        if (!keys.Add(node.Key))
        {
            throw new InvalidDataException($"{file}: two game objects share the key {node.Key}");
        }
        parent?.Children.Add(node);
        ordered.Add(node);
        foreach (ITransform? child in transform.Children_C4P)
        {
            if (child is not null)
            {
                Collect(child, node, 0, ordered, keys, records, gaps, file);
            }
        }
    }

    private static NodeComponent Describe(IComponent component, RecordTable records, GapReport gaps, string file)
    {
        if (component is IMeshFilter or IMeshRenderer or ISkinnedMeshRenderer)
        {
            return new NodeComponent { Component = component, ClassName = component.ClassName, Bound = true };
        }
        string className;
        bool found;
        RecordClass? row;
        if (component is IMonoBehaviour behaviour)
        {
            if (behaviour.ScriptP is not { } script)
            {
                gaps.Add(GapCategories.UnresolvedScript, "(no script reference)", file);
                return new NodeComponent { Component = component, ClassName = component.ClassName };
            }
            className = script.ClassName_R.String;
            found = records.TryFind(script, out row);
        }
        else
        {
            className = component.ClassName;
            found = records.TryFind(className, null, null, out row);
        }
        if (!found)
        {
            gaps.Add(GapCategories.UnmappedClass, $"{className} (component of a game object)", file);
            return new NodeComponent { Component = component, ClassName = className };
        }
        if (row!.Dropped)
        {
            return new NodeComponent { Component = component, ClassName = className, Dropped = true };
        }
        if (row.TargetOnly)
        {
            gaps.Add(GapCategories.UnmappedClass, $"{className} (the record table names its component type only)", file);
            return new NodeComponent { Component = component, ClassName = className };
        }
        return new NodeComponent { Component = component, ClassName = className, Row = row };
    }

    private static void Place(NodeObject node, Dictionary<IUnityObjectBase, long> hosts)
    {
        hosts[node.GameObject] = node.Key;
        hosts[node.Transform] = node.Key;
        HashSet<string> used = new(StringComparer.Ordinal);
        foreach (NodeComponent component in node.Components)
        {
            List<string> types = component.Row?.OutputTypes() ?? [];
            component.HostKey = types.Exists(used.Contains) ? component.Component.PathID : node.Key;
            if (component.HostKey == node.Key)
            {
                used.UnionWith(types);
            }
            hosts[component.Component] = component.HostKey;
        }
    }
}
