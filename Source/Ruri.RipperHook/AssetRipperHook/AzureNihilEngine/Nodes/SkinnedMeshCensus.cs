using System.Collections.Concurrent;
using AssetRipper.Assets;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_95;

namespace Ruri.RipperHook.AzureNihilEngine;

internal static class SkinnedMeshCensus
{
    private const string ExternalBone = "(outside this file)";

    private static readonly ConcurrentDictionary<string, byte> Ordered = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, byte> Unordered = new(StringComparer.Ordinal);

    public static void Reset()
    {
        Ordered.Clear();
        Unordered.Clear();
    }

    public static void Report(GapReport gaps)
    {
        gaps.Add(GapCategories.SkinnedMeshCensus, "distinct skeletons by root bone and ordered bone paths", null, Ordered.Count);
        gaps.Add(GapCategories.SkinnedMeshCensus, "distinct skeletons by root bone and bone path set", null, Unordered.Count);
    }

    public static void Observe(NodeFile file, GapReport gaps, string where)
    {
        IEqualityComparer<IUnityObjectBase> comparer = ReferenceEqualityComparer.Instance;
        Dictionary<IUnityObjectBase, NodeObject> byTransform = new(comparer);
        Dictionary<long, NodeObject> byKey = new();
        foreach (NodeObject node in file.Objects)
        {
            byTransform[node.Transform] = node;
            byKey[node.Key] = node;
        }
        HashSet<NodeObject> bones = new(ReferenceEqualityComparer.Instance);
        foreach (NodeObject node in file.Objects)
        {
            foreach (NodeComponent component in node.Components)
            {
                if (component.Component is ISkinnedMeshRenderer renderer)
                {
                    ObserveRenderer(node, renderer, byTransform, byKey, bones, gaps, where);
                }
            }
        }
        ObserveBones(bones, gaps, where);
    }

    private static void ObserveRenderer(NodeObject node, ISkinnedMeshRenderer renderer, Dictionary<IUnityObjectBase, NodeObject> byTransform, Dictionary<long, NodeObject> byKey, HashSet<NodeObject> bones, GapReport gaps, string where)
    {
        string sample = $"{where}: {node.Name}";
        gaps.Add(GapCategories.SkinnedMeshCensus, "skinned mesh renderers", sample);
        NodeObject? animatorRoot = null;
        for (NodeObject? parent = node.ParentKey == 0 ? null : byKey.GetValueOrDefault(node.ParentKey); parent is not null; parent = parent.ParentKey == 0 ? null : byKey.GetValueOrDefault(parent.ParentKey))
        {
            if (parent.Components.Exists(static component => component.Component is IAnimator))
            {
                animatorRoot = parent;
                break;
            }
        }
        if (animatorRoot is not null)
        {
            gaps.Add(GapCategories.SkinnedMeshCensus, "with an Animator on an ancestor", sample);
            gaps.Add(GapCategories.SkinnedMeshCensus, animatorRoot.Key == node.ParentKey ? "direct child of the nearest Animator root" : "deeper than the nearest Animator root", sample);
        }
        else
        {
            gaps.Add(GapCategories.SkinnedMeshCensus, node.Components.Exists(static component => component.Component is IAnimator) ? "Animator on the renderer object itself" : "no Animator on any ancestor or itself", sample);
        }
        List<NodeObject?> boneNodes = new();
        foreach (ITransform bone in renderer.BonesP)
        {
            boneNodes.Add(bone is not null && byTransform.TryGetValue(bone, out NodeObject? found) ? found : null);
        }
        if (boneNodes.Count == 0)
        {
            gaps.Add(GapCategories.SkinnedMeshCensus, "without bones", sample);
            gaps.Add(GapCategories.SkinnedMeshCensus, renderer.BlendShapeWeights.Count > 0 ? "without bones and with blend shape weights" : "without bones and without blend shape weights", sample);
            return;
        }
        NodeObject? root = renderer.RootBoneP is { } rootTransform && byTransform.TryGetValue(rootTransform, out NodeObject? rootNode) ? rootNode : null;
        List<string> paths = new(boneNodes.Count);
        foreach (NodeObject? bone in boneNodes)
        {
            if (bone is null)
            {
                paths.Add(ExternalBone);
                continue;
            }
            bones.Add(bone);
            paths.Add(PathOf(bone, root, byKey));
        }
        string head = (root?.Name ?? ExternalBone) + "|";
        Ordered.TryAdd(head + string.Join(",", paths), 0);
        Unordered.TryAdd(head + string.Join(",", paths.Order(StringComparer.Ordinal)), 0);
    }

    private static string PathOf(NodeObject bone, NodeObject? root, Dictionary<long, NodeObject> byKey)
    {
        List<string> parts = new();
        NodeObject? current = bone;
        while (current is not null)
        {
            parts.Add(current.Name);
            if (ReferenceEquals(current, root))
            {
                break;
            }
            current = current.ParentKey == 0 ? null : byKey.GetValueOrDefault(current.ParentKey);
        }
        parts.Reverse();
        return (root is null || !ReferenceEquals(current, root) ? "!" : string.Empty) + string.Join("/", parts);
    }

    private static void ObserveBones(HashSet<NodeObject> bones, GapReport gaps, string where)
    {
        HashSet<NodeObject> seen = new(ReferenceEqualityComparer.Instance);
        foreach (NodeObject bone in bones)
        {
            foreach (NodeComponent component in bone.Components)
            {
                gaps.Add(GapCategories.SkinnedMeshCensus, $"component on a bone: {component.ClassName}", $"{where}: {bone.Name}");
            }
            Stack<NodeObject> pending = new(bone.Children);
            while (pending.Count > 0)
            {
                NodeObject child = pending.Pop();
                if (bones.Contains(child) || !seen.Add(child))
                {
                    continue;
                }
                gaps.Add(GapCategories.SkinnedMeshCensus, "object under a bone that is not a bone", $"{where}: {bone.Name}/{child.Name}");
                foreach (NodeComponent component in child.Components)
                {
                    gaps.Add(GapCategories.SkinnedMeshCensus, $"component on an object under a bone that is not a bone: {component.ClassName}", $"{where}: {child.Name}");
                }
                foreach (NodeObject next in child.Children)
                {
                    pending.Push(next);
                }
            }
        }
    }
}
