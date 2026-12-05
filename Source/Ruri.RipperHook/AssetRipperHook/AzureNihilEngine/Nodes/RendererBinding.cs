namespace Ruri.RipperHook.AzureNihilEngine;

internal static class RendererBinding
{
    private const string RendererInfoType = "Ruri.ComponentSpace.RendererInfo";
    private const string PropertyType = "Ruri.ComponentSpace.EntityPropertyAssetData";
    private const string MeshKey = "m_Mesh";
    private const string MaterialsKey = "m_Materials";
    private const string ShadowsKey = "m_CastShadows";
    private const long ShadowOff = 0;
    private const long ShadowOn = 1;
    private const long ShadowTwoSided = 2;
    private const long ShadowOnly = 3;
    private const long CastShadowFlag = 524288;
    private const long TwoSidedFlag = 2;
    private const long ShadowOnlyFlag = 1024;
    private const int EntityOwnedComponent = 255;
    private const int MeshProperty = 0;
    private const int MaterialProperty = 1;
    private const int MeshAsset = 2;
    private const int MaterialAsset = 1;

    public static readonly string[] Claimed = [MeshKey, MaterialsKey, ShadowsKey];

    public static long FlagsOf(ObjectValue renderer, string file)
    {
        long shadows = renderer.TryGet(ShadowsKey, out Value? mode) && mode is ScalarValue { IsIntegral: true } integer ? integer.Signed : ShadowOn;
        return shadows switch
        {
            ShadowOff => 0,
            ShadowOn => CastShadowFlag,
            ShadowTwoSided => CastShadowFlag | TwoSidedFlag,
            ShadowOnly => CastShadowFlag | ShadowOnlyFlag,
            _ => throw new InvalidDataException($"{file}: m_CastShadows {shadows} is not a shadow casting mode"),
        };
    }

    public static void Write(ObjectValue components, List<string> disabled, ObjectValue renderer, ObjectValue filter, bool enabled, GapReport gaps, string file)
    {
        long flags = FlagsOf(renderer, file);
        ReferenceValue? mesh = filter.TryGet(MeshKey, out Value? meshValue) ? meshValue as ReferenceValue : null;
        ArrayValue infos = new();
        ArrayValue properties = new();
        if (renderer.TryGet(MaterialsKey, out Value? list) && list is ArrayValue materials)
        {
            for (int slot = 0; slot < materials.Items.Count; slot++)
            {
                ObjectValue info = new();
                info.Add("meshSubIndex", ScalarValue.FromInteger(slot));
                info.Add("renderFlags", ScalarValue.FromInteger(flags));
                infos.Items.Add(info);
                if (mesh is { IsNull: false })
                {
                    properties.Items.Add(Property(slot, MeshProperty, mesh, MeshAsset));
                }
                if (materials.Items[slot] is ReferenceValue { IsNull: false } material)
                {
                    properties.Items.Add(Property(slot, MaterialProperty, material, MaterialAsset));
                }
            }
        }
        if (infos.Items.Count == 0)
        {
            gaps.Add(GapCategories.UnreadableFile, "renderer without material slots", file);
            return;
        }
        components.Add(RendererInfoType, infos);
        components.Add(PropertyType, properties);
        if (!enabled)
        {
            disabled.Add(RendererInfoType);
        }
    }

    private static ObjectValue Property(int slot, int propertyId, ReferenceValue asset, int assetType)
    {
        ObjectValue index = new();
        index.Add("subPropertyIndex", ScalarValue.FromInteger(slot));
        index.Add("propertyId", ScalarValue.FromInteger(propertyId));
        index.Add("componentIndex", ScalarValue.FromInteger(EntityOwnedComponent));
        ObjectValue value = new();
        value.Add("asset", asset);
        value.Add("assetType", ScalarValue.FromInteger(assetType));
        ObjectValue property = new();
        property.Add("index", index);
        property.Add("value", value);
        return property;
    }
}
