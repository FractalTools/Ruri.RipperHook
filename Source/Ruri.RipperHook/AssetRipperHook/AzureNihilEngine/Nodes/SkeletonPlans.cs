using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO.Hashing;
using System.Numerics;
using System.Text;
using AssetRipper.Assets;
using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Classes.ClassID_95;
using AssetRipper.SourceGenerated.Extensions;

namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed class SkeletonAssetData
{
    public required Guid Guid { get; init; }

    public required string Name { get; init; }

    public required string[] Paths { get; init; }

    public required int[] Parents { get; init; }

    public required Vector3[] Translations { get; init; }

    public required Quaternion[] Rotations { get; init; }

    public required Vector3[] Scales { get; init; }
}

internal sealed class SkeletonRoot
{
    public required NodeObject Node { get; init; }

    public required SkeletonAssetData Asset { get; init; }

    public required Dictionary<NodeObject, string> JointPath { get; init; }

    public required HashSet<NodeObject> JointNodes { get; init; }
}

internal enum SkinnedRenderKind
{
    Skinned,
    BlendOnly,
    NotDrawn,
    BindPosesWithoutWeights,
}

internal sealed class SkeletonFilePlan
{
    public Dictionary<ISkinnedMeshRenderer, SkinnedRenderKind> Kinds { get; } = new(ReferenceEqualityComparer.Instance);

    public Dictionary<ISkinnedMeshRenderer, string[]> JointTables { get; } = new(ReferenceEqualityComparer.Instance);

    public Dictionary<NodeObject, SkeletonRoot> Roots { get; } = new(ReferenceEqualityComparer.Instance);

    public Dictionary<NodeObject, SkeletonRoot> Owners { get; } = new(ReferenceEqualityComparer.Instance);

    public bool IsPureBone(NodeObject node) => Owners.TryGetValue(node, out SkeletonRoot? root) && !root.JointNodes.Contains(node);

    public bool TryJointNode(NodeObject node, [NotNullWhen(true)] out SkeletonRoot? root, [NotNullWhen(true)] out string? path)
    {
        path = null;
        return Owners.TryGetValue(node, out root) && root.JointNodes.Contains(node) && root.JointPath.TryGetValue(node, out path);
    }
}

internal static class SkeletonPlans
{
    private static readonly object Gate = new();
    private static readonly Dictionary<NodeFile, SkeletonFilePlan> Plans = new(ReferenceEqualityComparer.Instance);
    private static readonly Dictionary<IUnityObjectBase, MeshSkin> MeshSkins = new(ReferenceEqualityComparer.Instance);
    private static readonly Dictionary<Guid, SkeletonAssetData> Assets = new();
    private static readonly HashSet<Guid> Written = new();
    private static Func<IReadOnlyList<(NodeFile File, string Where)>>? provider;
    private static bool built;
    private static int refusals;

    private sealed record MeshSkin(int BindPoses, bool HasWeights, int BlendChannels, BoneWeight4[]? Skin);

    private sealed record SkinnedUse(NodeObject Node, ISkinnedMeshRenderer Renderer, NodeObject Root, List<NodeObject> Bones, List<NodeObject?> Slots);

    public static void Configure(Func<IReadOnlyList<(NodeFile File, string Where)>> files)
    {
        lock (Gate)
        {
            provider = files;
        }
    }

    public static void Reset()
    {
        lock (Gate)
        {
            Plans.Clear();
            MeshSkins.Clear();
            Assets.Clear();
            Written.Clear();
            built = false;
            refusals = 0;
        }
    }

    public static SkeletonFilePlan PlanOf(NodeFile file)
    {
        EnsureBuilt();
        lock (Gate)
        {
            return Plans.TryGetValue(file, out SkeletonFilePlan? plan) ? plan : new SkeletonFilePlan();
        }
    }

    public static bool IsJointPath(string path)
    {
        EnsureBuilt();
        lock (Gate)
        {
            return Assets.Values.Any(asset => Array.IndexOf(asset.Paths, path) >= 0);
        }
    }

    public static bool TakeUnwritten(SkeletonAssetData asset)
    {
        lock (Gate)
        {
            return Written.Add(asset.Guid);
        }
    }

    public static int Report(GapReport gaps)
    {
        lock (Gate)
        {
            gaps.Add(GapCategories.SkeletonPlan, "skeleton roots", null, Plans.Values.Sum(static plan => plan.Roots.Count));
            gaps.Add(GapCategories.SkeletonPlan, "distinct skeleton assets", null, Assets.Count);
            gaps.Add(GapCategories.SkeletonPlan, "refused", null, refusals);
            return refusals;
        }
    }

    private static void EnsureBuilt()
    {
        lock (Gate)
        {
            if (built || provider is null)
            {
                return;
            }
            built = true;
            GapReport gaps = AzureNihilEngineSession.Gaps;
            foreach ((NodeFile file, string where) in provider())
            {
                Plans[file] = BuildFile(file, where, gaps);
            }
        }
    }

    private static void Refuse(GapReport gaps, string key, string sample)
    {
        refusals++;
        gaps.Add(GapCategories.SkeletonRefused, key, sample);
    }

    private static SkeletonFilePlan BuildFile(NodeFile file, string where, GapReport gaps)
    {
        SkeletonFilePlan plan = new();
        Dictionary<IUnityObjectBase, NodeObject> byTransform = new(ReferenceEqualityComparer.Instance);
        Dictionary<long, NodeObject> byKey = new();
        foreach (NodeObject node in file.Objects)
        {
            byTransform[node.Transform] = node;
            byKey[node.Key] = node;
        }
        List<SkinnedUse> uses = new();
        foreach (NodeObject node in file.Objects)
        {
            foreach (NodeComponent component in node.Components)
            {
                if (component.Component is ISkinnedMeshRenderer renderer && UseOf(node, renderer, byTransform, byKey, plan, gaps, where) is { } use)
                {
                    uses.Add(use);
                }
            }
        }
        if (uses.Count == 0)
        {
            return plan;
        }
        HashSet<NodeObject> roots = new(uses.Select(static use => use.Root), ReferenceEqualityComparer.Instance);
        foreach (SkinnedUse use in uses)
        {
            NodeObject? nearest = null;
            for (NodeObject? current = use.Node; current is not null; current = ParentOf(current, byKey))
            {
                if (roots.Contains(current))
                {
                    nearest = current;
                    break;
                }
            }
            if (!ReferenceEquals(nearest, use.Root))
            {
                Refuse(gaps, "skinned mesh renderer is not under the skeleton root of its own bones", $"{where}: {use.Node.Name} (root {use.Root.Name}, nearest {nearest?.Name ?? "none"})");
            }
        }
        foreach (IGrouping<NodeObject, SkinnedUse> group in uses.GroupBy(static use => use.Root, ReferenceEqualityComparer.Instance as IEqualityComparer<NodeObject>))
        {
            BuildRoot(file, group.Key, group.ToList(), plan, byKey, gaps, where);
        }
        return plan;
    }

    private static SkinnedUse? UseOf(NodeObject node, ISkinnedMeshRenderer renderer, Dictionary<IUnityObjectBase, NodeObject> byTransform, Dictionary<long, NodeObject> byKey, SkeletonFilePlan plan, GapReport gaps, string where)
    {
        string sample = $"{where}: {node.Name}";
        List<NodeObject> bones = new();
        List<NodeObject?> slots = new();
        foreach (ITransform? bone in renderer.BonesP)
        {
            if (bone is null)
            {
                slots.Add(null);
                continue;
            }
            if (!byTransform.TryGetValue(bone, out NodeObject? found))
            {
                Refuse(gaps, "skinned mesh renderer has a bone outside its own file", sample);
                return null;
            }
            bones.Add(found);
            slots.Add(found);
        }
        MeshSkin skin = SkinOf(renderer.MeshP);
        string detail = $"{sample} (mesh {renderer.MeshP?.GetBestName() ?? "none"}: {skin.BindPoses} bind poses, bone weights {(skin.HasWeights ? "yes" : "no")}, {skin.BlendChannels} blend shape channels, {slots.Count} bone slots, {bones.Count} assigned)";
        if (skin.BindPoses > 0 && (bones.Count == 0 || slots.Count < skin.BindPoses))
        {
            plan.Kinds[renderer] = SkinnedRenderKind.NotDrawn;
            gaps.Add(GapCategories.SkeletonPlan, "not drawn by Unity: bind poses but no resolvable bone slot or fewer slots than bind poses", detail);
            return null;
        }
        if (skin.BindPoses == 0)
        {
            plan.Kinds[renderer] = SkinnedRenderKind.BlendOnly;
            gaps.Add(GapCategories.SkeletonPlan, "no bind poses: no bone skinning, blend shapes only", detail);
            return null;
        }
        if (!skin.HasWeights)
        {
            plan.Kinds[renderer] = SkinnedRenderKind.BindPosesWithoutWeights;
            gaps.Add(GapCategories.SkeletonPlan, "bind poses without bone weights: renderer held back, not written", detail);
            return null;
        }
        plan.Kinds[renderer] = SkinnedRenderKind.Skinned;
        if (slots.Count != bones.Count)
        {
            gaps.Add(GapCategories.SkeletonPlan, "skinned renderer with empty bone slots (kept as empty joint names)", detail);
            CountWeightsOnEmptySlots(skin, slots, gaps, detail);
        }
        NodeObject? common = CommonAncestor(bones, byKey);
        if (common is null)
        {
            Refuse(gaps, "bones of a skinned mesh renderer have no common ancestor", sample);
            return null;
        }
        for (NodeObject? current = common; current is not null; current = ParentOf(current, byKey))
        {
            if (current.Components.Exists(static component => component.Component is IAnimator))
            {
                return new SkinnedUse(node, renderer, current, bones, slots);
            }
        }
        List<NodeObject> withRenderer = [.. bones, node];
        NodeObject? deepest = CommonAncestor(withRenderer, byKey);
        if (deepest is not null && bones.Contains(deepest))
        {
            deepest = ParentOf(deepest, byKey);
        }
        if (deepest is null)
        {
            Refuse(gaps, "skinned mesh renderer and its bones have no common ancestor above the bones", sample);
            return null;
        }
        return new SkinnedUse(node, renderer, deepest, bones, slots);
    }

    private static MeshSkin SkinOf(IMesh? mesh)
    {
        if (mesh is null)
        {
            return new MeshSkin(0, false, 0, null);
        }
        if (!MeshSkins.TryGetValue(mesh, out MeshSkin? skin))
        {
            bool readable = MeshData.TryMakeFromMesh(mesh, out MeshData data);
            skin = new MeshSkin(mesh.BindPose.Count, readable && data.HasSkin, mesh.Has_Shapes() ? mesh.Shapes.Channels.Count : 0, readable && data.HasSkin ? data.Skin : null);
            MeshSkins[mesh] = skin;
        }
        return skin;
    }

    private static void CountWeightsOnEmptySlots(MeshSkin skin, List<NodeObject?> slots, GapReport gaps, string detail)
    {
        if (skin.Skin is null)
        {
            return;
        }
        int weights = 0;
        foreach (BoneWeight4 vertex in skin.Skin)
        {
            for (int influence = 0; influence < BoneWeight4.Count; influence++)
            {
                int index = vertex.Indices[influence];
                if (vertex.Weights[influence] > 0f && (uint)index < (uint)slots.Count && slots[index] is null)
                {
                    weights++;
                }
            }
        }
        if (weights > 0)
        {
            gaps.Add(GapCategories.SkeletonPlan, "vertex weights that fall on empty bone slots", detail, weights);
        }
    }

    private static NodeObject? ParentOf(NodeObject node, Dictionary<long, NodeObject> byKey)
    {
        return node.ParentKey != 0 && byKey.TryGetValue(node.ParentKey, out NodeObject? parent) ? parent : null;
    }

    private static NodeObject? CommonAncestor(IReadOnlyList<NodeObject> nodes, Dictionary<long, NodeObject> byKey)
    {
        List<NodeObject>? common = null;
        foreach (NodeObject node in nodes)
        {
            List<NodeObject> chain = new();
            for (NodeObject? current = node; current is not null; current = ParentOf(current, byKey))
            {
                chain.Add(current);
            }
            chain.Reverse();
            if (common is null)
            {
                common = chain;
                continue;
            }
            int shared = 0;
            while (shared < common.Count && shared < chain.Count && ReferenceEquals(common[shared], chain[shared]))
            {
                shared++;
            }
            common.RemoveRange(shared, common.Count - shared);
        }
        return common is { Count: > 0 } ? common[^1] : null;
    }

    private static void BuildRoot(NodeFile file, NodeObject root, List<SkinnedUse> uses, SkeletonFilePlan plan, Dictionary<long, NodeObject> byKey, GapReport gaps, string where)
    {
        HashSet<NodeObject> joints = new(ReferenceEqualityComparer.Instance);
        bool rootIsJoint = false;
        foreach (SkinnedUse use in uses)
        {
            foreach (NodeObject bone in use.Bones)
            {
                NodeObject? current = bone;
                while (current is not null && !ReferenceEquals(current, root))
                {
                    joints.Add(current);
                    current = ParentOf(current, byKey);
                }
                if (current is null)
                {
                    Refuse(gaps, "bone is not under the skeleton root", $"{where}: {bone.Name} (root {root.Name})");
                    return;
                }
                rootIsJoint |= ReferenceEquals(bone, root);
            }
        }
        List<NodeObject> ordered = new();
        List<int> parents = new();
        Dictionary<NodeObject, string> paths = new(ReferenceEqualityComparer.Instance);
        if (rootIsJoint)
        {
            ordered.Add(root);
            parents.Add(-1);
            paths[root] = file.NameOf(root);
        }
        VisitChildren(root, rootIsJoint ? 0 : -1, string.Empty, joints, file, ordered, parents, paths);
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string path in paths.Values)
        {
            if (!seen.Add(path))
            {
                Refuse(gaps, "two joints of one skeleton have the same path", $"{where}: {root.Name}: {path}");
                return;
            }
        }
        foreach (NodeObject joint in ordered)
        {
            if (!ReferenceEquals(joint, root) && plan.Owners.ContainsKey(joint))
            {
                Refuse(gaps, "bone belongs to the joint tables of two skeleton roots", $"{where}: {joint.Name}");
                return;
            }
        }
        HashSet<NodeObject> jointNodes = new(ReferenceEqualityComparer.Instance);
        foreach (NodeObject joint in ordered)
        {
            if (ReferenceEquals(joint, root))
            {
                continue;
            }
            if (joint.Components.Count > 0 || joint.Children.Exists(child => !joints.Contains(child)))
            {
                for (NodeObject? current = joint; current is not null && !ReferenceEquals(current, root); current = ParentOf(current, byKey))
                {
                    jointNodes.Add(current);
                }
            }
        }
        SkeletonAssetData asset = AssetOf(root, ordered, parents, paths, file);
        SkeletonRoot skeleton = new() { Node = root, Asset = asset, JointPath = paths, JointNodes = jointNodes };
        plan.Roots[root] = skeleton;
        foreach (NodeObject joint in ordered)
        {
            if (!ReferenceEquals(joint, root))
            {
                plan.Owners[joint] = skeleton;
            }
        }
        foreach (SkinnedUse use in uses)
        {
            plan.JointTables[use.Renderer] = [.. use.Slots.Select(bone => bone is null ? string.Empty : paths[bone])];
        }
    }

    private static void VisitChildren(NodeObject parent, int parentIndex, string prefix, HashSet<NodeObject> joints, NodeFile file, List<NodeObject> ordered, List<int> parents, Dictionary<NodeObject, string> paths)
    {
        foreach (NodeObject child in parent.Children)
        {
            if (!joints.Contains(child))
            {
                continue;
            }
            string path = prefix.Length == 0 ? file.NameOf(child) : prefix + "/" + file.NameOf(child);
            int index = ordered.Count;
            ordered.Add(child);
            parents.Add(parentIndex);
            paths[child] = path;
            VisitChildren(child, index, path, joints, file, ordered, parents, paths);
        }
    }

    private static SkeletonAssetData AssetOf(NodeObject root, List<NodeObject> ordered, List<int> parents, Dictionary<NodeObject, string> paths, NodeFile file)
    {
        int count = ordered.Count;
        string[] jointPaths = new string[count];
        Vector3[] translations = new Vector3[count];
        Quaternion[] rotations = new Quaternion[count];
        Vector3[] scales = new Vector3[count];
        List<byte> content = new();
        for (int index = 0; index < count; index++)
        {
            NodeObject joint = ordered[index];
            jointPaths[index] = paths[joint];
            if (ReferenceEquals(joint, root))
            {
                rotations[index] = Quaternion.Identity;
                scales[index] = Vector3.One;
            }
            else
            {
                ITransform transform = joint.Transform;
                translations[index] = new Vector3(transform.LocalPosition_C4.X, transform.LocalPosition_C4.Y, transform.LocalPosition_C4.Z);
                rotations[index] = Quaternion.Normalize(new Quaternion(transform.LocalRotation_C4.X, transform.LocalRotation_C4.Y, transform.LocalRotation_C4.Z, transform.LocalRotation_C4.W));
                scales[index] = new Vector3((float)transform.LocalScale_C4.X, (float)transform.LocalScale_C4.Y, (float)transform.LocalScale_C4.Z);
            }
            content.AddRange(Encoding.UTF8.GetBytes(jointPaths[index]));
            content.AddRange(BitConverter.GetBytes(parents[index]));
            foreach (float value in (ReadOnlySpan<float>)[translations[index].X, translations[index].Y, translations[index].Z, rotations[index].X, rotations[index].Y, rotations[index].Z, rotations[index].W, scales[index].X, scales[index].Y, scales[index].Z])
            {
                content.AddRange(BitConverter.GetBytes(value));
            }
        }
        string identity = "skeleton|" + XxHash128.HashToUInt128(content.ToArray()).ToString("x32", CultureInfo.InvariantCulture);
        SkeletonAssetData asset = new()
        {
            Guid = ObjectGuid.Derive(ObjectDomain.DerivedProduct, Guid.Empty, identity),
            Name = file.NameOf(root),
            Paths = jointPaths,
            Parents = [.. parents],
            Translations = translations,
            Rotations = rotations,
            Scales = scales,
        };
        Assets.TryAdd(asset.Guid, asset);
        return asset;
    }
}
