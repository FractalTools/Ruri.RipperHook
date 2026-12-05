using System.Globalization;
using System.Numerics;
using AssetRipper.Assets;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_33;
using Ruri.RipperHook.BlenderBridge.Data;
using Ruri.RipperHook.BlenderBridge.Install;

namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed class NodeEntityWriter(NodeFile nodes, Guid fileGuid, string sceneName, ReferenceResolver references, AzureNihilEngineMapping mapping, RecordTable records, GapReport gaps, string file)
{
    private const string ComponentsKey = "components";
    private const string DisabledKey = "disabled";
    private const string SceneRootClass = "DefaultAsset";
    private const string GameObjectClass = "GameObject";
    private const string EnabledKey = "m_Enabled";
    private const string UntaggedName = "Untagged";
    private const int FirstCustomTag = 20000;
    private const string NameComponent = "Ruri.ComponentSpace.NameComponent";
    private const string ChildOfComponent = "Ruri.ComponentSpace.ChildOfComponent";
    private const string DisabledComponent = "Ruri.ComponentSpace.DisabledComponent";
    private const string LocalTransformComponent = "Ruri.Transform.LocalTransformComponent";
    private const string PostTransformComponent = "Ruri.Transform.PostTransformMatrixComponent";
    private const string JointNodeComponent = "Ruri.ComponentSpace.JointNodeComponent";
    private const string SkeletonAssetComponent = "Ruri.ComponentSpace.SkeletonAssetComponent";

    private readonly Dictionary<long, IReadOnlyList<IReadOnlyList<ChildRecord>>> childRecords = new();

    private readonly Dictionary<long, NodeObject> byKey = nodes.Objects.ToDictionary(static node => node.Key);

    private readonly Dictionary<long, bool> activeInHierarchy = new();

    public ObjectValue Write()
    {
        RecordConverter converter = new(records, mapping, gaps, file);
        SkeletonFilePlan skeletons = SkeletonPlans.PlanOf(nodes);
        ObjectValue entities = new();
        if (nodes.IsScene)
        {
            entities.Add(Key(nodes.RootKey), Entity(SceneRoot()));
        }
        foreach (NodeObject node in nodes.Objects)
        {
            if (skeletons.IsPureBone(node))
            {
                continue;
            }
            bool joint = skeletons.TryJointNode(node, out SkeletonRoot? owner, out string? jointPath);
            ObjectValue components = Structure(node, joint);
            List<string> disabled = new();
            List<NodeComponent> separate = new();
            SlotOwners owners = new();
            foreach (NodeComponent component in node.Components)
            {
                if (component.Dropped)
                {
                    DroppedNotes.Report(component.Component, gaps, $"{file}: {node.Name}");
                    continue;
                }
                if (component.Row is null)
                {
                    continue;
                }
                if (component.HostKey != node.Key)
                {
                    separate.Add(component);
                    continue;
                }
                Merge(components, Convert(node, component, converter, disabled, owners));
            }
            BindRenderer(node, components, disabled);
            BindSkinned(node, components, skeletons);
            if (joint)
            {
                ObjectValue binding = new();
                binding.Add("joint", ScalarValue.FromText(jointPath!));
                components.Add(JointNodeComponent, binding);
            }
            if (skeletons.Roots.TryGetValue(node, out SkeletonRoot? root))
            {
                ObjectValue skeleton = new();
                skeleton.Add("skeleton", ReferenceValue.To(root.Asset.Guid, SkeletonAssetFile.MainKey, true));
                components.Add(SkeletonAssetComponent, skeleton);
            }
            entities.Add(Key(node.Key), Entity(components, disabled));
            foreach (NodeComponent component in separate)
            {
                ObjectValue hosted = new();
                List<string> hostedDisabled = new();
                hosted.Add(ChildOfComponent, ParentOf(node.Key));
                Merge(hosted, Convert(node, component, converter, hostedDisabled, owners));
                entities.Add(Key(component.HostKey), Entity(hosted, hostedDisabled));
            }
            owners.Report(gaps, $"{file}: {node.Name}");
        }
        return entities;
    }

    private static string Key(long key) => key.ToString(CultureInfo.InvariantCulture);

    private static ObjectValue Entity(ObjectValue components, List<string>? disabled = null)
    {
        ObjectValue entity = new();
        entity.Add(ComponentsKey, components);
        if (disabled is { Count: > 0 })
        {
            entity.Add(DisabledKey, EngineValues.Texts(disabled));
        }
        return entity;
    }

    private ObjectValue ParentOf(long parentKey)
    {
        ObjectValue parent = new();
        parent.Add("parent", nodes.Reference(fileGuid, parentKey));
        return parent;
    }

    private ObjectValue SceneRoot()
    {
        ObjectValue components = new();
        ObjectValue identity = new();
        identity.Add("hash", ScalarValue.FromText(sceneName));
        components.Add(NameComponent, identity);
        AddPose(components, new NodePose(Vector3.Zero, Quaternion.Identity, 1f, null));
        components.Add(mapping.RowOf(SceneRootClass).EngineType ?? throw new InvalidOperationException($"class row {SceneRootClass} has no engineType"), new ObjectValue());
        return components;
    }

    private ObjectValue Structure(NodeObject node, bool withoutPose)
    {
        ObjectValue components = new();
        long parentKey = nodes.ParentOf(node);
        if (node.Name.Length > 0)
        {
            ObjectValue identity = new();
            identity.Add("hash", ScalarValue.FromText(nodes.NameOf(node)));
            if (parentKey != 0)
            {
                identity.Add("scope", nodes.Reference(fileGuid, parentKey));
            }
            components.Add(NameComponent, identity);
        }
        if (parentKey != 0)
        {
            components.Add(ChildOfComponent, ParentOf(parentKey));
        }
        if (!withoutPose)
        {
            AddPose(components, NodeTransform.Of(node.Transform));
        }
        if (!ActiveInHierarchy(node))
        {
            components.Add(DisabledComponent, new ObjectValue());
        }
        AddTag(components, TagOf(node.GameObject));
        return components;
    }

    private bool ActiveInHierarchy(NodeObject node)
    {
        if (!activeInHierarchy.TryGetValue(node.Key, out bool active))
        {
            active = node.Active && (node.ParentKey == 0 || ActiveInHierarchy(byKey[node.ParentKey]));
            activeInHierarchy[node.Key] = active;
        }
        return active;
    }

    private static string TagOf(IGameObject gameObject)
    {
        return gameObject.Tag >= FirstCustomTag ? UnityTagManager.NameOf(Session.GameRoot, gameObject.Tag) : gameObject.TagString;
    }

    private static void AddPose(ObjectValue components, NodePose pose)
    {
        ObjectValue transform = new();
        transform.Add("position", Fields(("X", pose.Position.X), ("Y", pose.Position.Y), ("Z", pose.Position.Z)));
        transform.Add("scale", ScalarValue.FromSingle(pose.Scale));
        transform.Add("rotation", Fields(("X", pose.Rotation.X), ("Y", pose.Rotation.Y), ("Z", pose.Rotation.Z), ("W", pose.Rotation.W)));
        components.Add(LocalTransformComponent, transform);
        if (pose.PostTransform is { } matrix)
        {
            ObjectValue post = new();
            post.Add("value", Fields(
                ("M11", matrix.M11), ("M12", matrix.M12), ("M13", matrix.M13), ("M14", matrix.M14),
                ("M21", matrix.M21), ("M22", matrix.M22), ("M23", matrix.M23), ("M24", matrix.M24),
                ("M31", matrix.M31), ("M32", matrix.M32), ("M33", matrix.M33), ("M34", matrix.M34),
                ("M41", matrix.M41), ("M42", matrix.M42), ("M43", matrix.M43), ("M44", matrix.M44)));
            components.Add(PostTransformComponent, post);
        }
    }

    private static ObjectValue Fields(params (string Name, float Value)[] items)
    {
        ObjectValue result = new();
        foreach ((string name, float value) in items)
        {
            result.Add(name, ScalarValue.FromSingle(value));
        }
        return result;
    }

    private void AddTag(ObjectValue components, string tag)
    {
        if (tag == UntaggedName || Array.IndexOf(records.IgnoredTags, tag) >= 0)
        {
            return;
        }
        if (records.Tags.TryGetValue(tag, out string? marker))
        {
            components.Add(marker, new ObjectValue());
            return;
        }
        gaps.Add(GapCategories.UnmappedClass, $"tag {tag}", file);
    }

    private IReadOnlyList<IReadOnlyList<ChildRecord>> ChildrenOf(NodeObject node)
    {
        if (!childRecords.TryGetValue(node.Key, out IReadOnlyList<IReadOnlyList<ChildRecord>>? found))
        {
            List<IReadOnlyList<ChildRecord>> children = new();
            foreach (NodeObject child in node.Children)
            {
                children.Add(child.Components
                    .Where(static component => component.Row is not null)
                    .Select(component => new ChildRecord(component.Row!, FieldsOf(component.Component), nodes.Reference(fileGuid, nodes.KeyOf(component.Component))))
                    .ToList());
            }
            childRecords[node.Key] = found = children;
        }
        return found;
    }

    private ObjectValue Convert(NodeObject node, NodeComponent component, RecordConverter converter, List<string> disabled, SlotOwners owners)
    {
        try
        {
            ObjectValue fields = FieldsOf(component.Component);
            bool enabled = component.Component is IMonoBehaviour behaviour ? behaviour.Enabled != 0 : !fields.TryGet(EnabledKey, out Value? flag) || flag is not ScalarValue { IsIntegral: true } integer || integer.Signed != 0;
            string name = component.Component is IMonoBehaviour named ? named.Name.String : string.Empty;
            RecordEntry entry = new(component.ClassName, enabled, name, node.Name, WithoutBookkeeping(fields), nodes.Reference(fileGuid, nodes.KeyOf(component.Component)).Target, () => ChildrenOf(node), className => SiblingOf(node, className));
            List<string> slots = new();
            ObjectValue converted = converter.Convert(entry, component.Row!, disabled, slots);
            owners.Add(component, slots);
            return converted;
        }
        catch (Exception exception)
        {
            gaps.Add(GapCategories.UnreadableFile, $"{component.ClassName} could not be converted", $"{file}: {exception.GetType().Name}: {exception.Message}");
            return new ObjectValue();
        }
    }

    private void BindRenderer(NodeObject node, ObjectValue components, List<string> disabled)
    {
        NodeComponent? renderer = node.Components.Find(static component => component.Component is IMeshRenderer);
        NodeComponent? filter = node.Components.Find(static component => component.Component is IMeshFilter);
        if (renderer is null && filter is null)
        {
            return;
        }
        if (renderer is null || filter is null)
        {
            gaps.Add(GapCategories.UnreadableFile, renderer is null ? "mesh filter without a renderer" : "mesh renderer without a mesh filter", file);
            return;
        }
        ObjectValue rendererFields = FieldsOf(renderer.Component);
        ObjectValue filterFields = FieldsOf(filter.Component);
        bool enabled = !rendererFields.TryGet(EnabledKey, out Value? flag) || flag is not ScalarValue { IsIntegral: true, Signed: 0 };
        RendererBinding.Write(components, disabled, rendererFields, filterFields, enabled, gaps, file);
        ReportUnclaimed(renderer.ClassName, rendererFields, RendererBinding.Claimed);
        ReportUnclaimed(filter.ClassName, filterFields, ["m_Mesh"]);
    }

    private void BindSkinned(NodeObject node, ObjectValue components, SkeletonFilePlan skeletons)
    {
        NodeComponent? renderer = node.Components.Find(static component => component.Component is ISkinnedMeshRenderer);
        if (renderer is null)
        {
            return;
        }
        ISkinnedMeshRenderer typed = (ISkinnedMeshRenderer)renderer.Component;
        ObjectValue fields = FieldsOf(renderer.Component);
        SkinnedBinding.Write(components, fields, skeletons.Kinds.GetValueOrDefault(typed, SkinnedRenderKind.NotDrawn), skeletons.JointTables.GetValueOrDefault(typed), gaps, $"{file}: {node.Name}");
        ReportUnclaimed(renderer.ClassName, fields, SkinnedBinding.Claimed);
    }

    private void ReportUnclaimed(string className, ObjectValue fields, string[] claimed)
    {
        foreach (KeyValuePair<string, Value> field in fields.Fields)
        {
            if (!mapping.IsBookkeeping(field.Key) && Array.IndexOf(claimed, field.Key) < 0)
            {
                gaps.Add(GapCategories.IgnoredField, $"{className}.{field.Key}", file);
            }
        }
    }

    private ObjectValue FieldsOf(IComponent component)
    {
        IUnityAssetBase? source = component is IMonoBehaviour behaviour ? behaviour.LoadStructure() : component;
        return source is null ? new ObjectValue() : ValueTreeWalker.Walk(source, component.Collection, references, file);
    }

    private ObjectValue WithoutBookkeeping(ObjectValue source)
    {
        ObjectValue result = new();
        foreach (KeyValuePair<string, Value> field in source.Fields)
        {
            if (!mapping.IsBookkeeping(field.Key))
            {
                result.Add(field.Key, field.Value);
            }
        }
        return result;
    }

    private ObjectValue? SiblingOf(NodeObject node, string className)
    {
        if (className == GameObjectClass)
        {
            ObjectValue holder = new();
            holder.Add("m_Layer", ScalarValue.FromInteger(node.GameObject.Layer));
            holder.Add("m_IsActive", ScalarValue.FromInteger(node.Active ? 1 : 0));
            holder.Add("m_TagString", ScalarValue.FromText(TagOf(node.GameObject)));
            return holder;
        }
        foreach (NodeComponent sibling in node.Components)
        {
            if (sibling.ClassName == className)
            {
                return FieldsOf(sibling.Component);
            }
        }
        return null;
    }

    private void Merge(ObjectValue target, ObjectValue source)
    {
        foreach (KeyValuePair<string, Value> entry in source.Fields)
        {
            if (!target.TryGet(entry.Key, out Value? existing))
            {
                target.Add(entry.Key, entry.Value);
            }
            else if (existing is ArrayValue list && entry.Value is ArrayValue more)
            {
                list.Items.AddRange(more.Items);
            }
            else
            {
                gaps.Add(GapCategories.DuplicateComponent, entry.Key, file);
            }
        }
    }
}
