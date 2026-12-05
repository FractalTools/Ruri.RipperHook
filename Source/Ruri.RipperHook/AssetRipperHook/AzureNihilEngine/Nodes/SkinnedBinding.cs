namespace Ruri.RipperHook.AzureNihilEngine;

internal static class SkinnedBinding
{
    private const string SourceType = "Ruri.ComponentSpace.SkinnedMeshSourceComponent";
    private const string MaterialType = "Ruri.ComponentSpace.SkinnedMeshMaterialSource";
    private const string MeshKey = "m_Mesh";
    private const string MaterialsKey = "m_Materials";
    private const string EnabledKey = "m_Enabled";
    private const string BlendWeightsKey = "m_BlendShapeWeights";

    public static readonly string[] Claimed = [MeshKey, MaterialsKey, EnabledKey, BlendWeightsKey, "m_CastShadows"];

    public static void Write(ObjectValue components, ObjectValue renderer, GapReport gaps, string where)
    {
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
        if (renderer.TryGet(BlendWeightsKey, out Value? weights) && weights is ArrayValue { Items.Count: > 0 } values && values.Items.Exists(static item => item is ScalarValue { IsNumber: true } number && number.AsDouble != 0.0))
        {
            gaps.Add(GapCategories.UnsupportedLayout, "skinned mesh renderer with nonzero blend shape weights: the engine starts every blend shape at zero", where);
        }
    }
}
