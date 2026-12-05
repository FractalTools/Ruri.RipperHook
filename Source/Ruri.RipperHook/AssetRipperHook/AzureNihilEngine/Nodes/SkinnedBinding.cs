namespace Ruri.RipperHook.AzureNihilEngine;

internal static class SkinnedBinding
{
    private const string SourceType = "Ruri.ComponentSpace.SkinnedMeshSourceComponent";
    private const string MaterialType = "Ruri.ComponentSpace.SkinnedMeshMaterialSource";
    private const string JointType = "Ruri.ComponentSpace.SkinnedMeshJointComponent";
    private const string BlendWeightType = "Ruri.ComponentSpace.BlendShapeWeight";
    private const string MeshKey = "m_Mesh";
    private const string MaterialsKey = "m_Materials";
    private const string EnabledKey = "m_Enabled";
    private const string BlendWeightsKey = "m_BlendShapeWeights";
    private const string BonesKey = "m_Bones";
    private const string RootBoneKey = "m_RootBone";

    public static readonly string[] Claimed = [MeshKey, MaterialsKey, EnabledKey, BlendWeightsKey, BonesKey, RootBoneKey, "m_CastShadows"];

    public static void Write(ObjectValue components, ObjectValue renderer, SkinnedRenderKind kind, string[]? joints, GapReport gaps, string where)
    {
        if (kind is SkinnedRenderKind.NotDrawn or SkinnedRenderKind.BindPosesWithoutWeights)
        {
            return;
        }
        if (!renderer.TryGet(MeshKey, out Value? meshValue) || meshValue is not ReferenceValue { IsNull: false } mesh)
        {
            gaps.Add(GapCategories.UnreadableFile, "skinned mesh renderer without a mesh", where);
            return;
        }
        ObjectValue source = new();
        source.Add("mesh", mesh);
        source.Add("renderFlags", ScalarValue.FromInteger(RendererBinding.FlagsOf(renderer, where)));
        components.Add(SourceType, source);
        ArrayValue materials = new();
        if (renderer.TryGet(MaterialsKey, out Value? list) && list is ArrayValue slots)
        {
            foreach (Value slot in slots.Items)
            {
                ObjectValue row = new();
                row.Add("material", slot is ReferenceValue { IsNull: false } ? slot : NullValue.Instance);
                materials.Items.Add(row);
            }
        }
        if (materials.Items.Count > 0)
        {
            components.Add(MaterialType, materials);
        }
        if (renderer.TryGet(EnabledKey, out Value? enabled) && enabled is ScalarValue { IsIntegral: true, Signed: 0 })
        {
            gaps.Add(GapCategories.UnsupportedLayout, "disabled skinned mesh renderer: the engine skinned mesh source is not enableable", where);
        }
        if (renderer.TryGet(BlendWeightsKey, out Value? weights) && weights is ArrayValue { Items.Count: > 0 } values)
        {
            ArrayValue rows = new();
            foreach (Value item in values.Items)
            {
                ObjectValue row = new();
                row.Add("value", ScalarValue.FromSingle(item is ScalarValue { IsNumber: true } number ? (float)number.AsDouble : 0f));
                rows.Items.Add(row);
            }
            components.Add(BlendWeightType, rows);
        }
        if (kind == SkinnedRenderKind.Skinned && joints is not null)
        {
            ArrayValue rows = new();
            foreach (string joint in joints)
            {
                ObjectValue row = new();
                row.Add("joint", ScalarValue.FromText(joint));
                rows.Items.Add(row);
            }
            components.Add(JointType, rows);
        }
    }
}
