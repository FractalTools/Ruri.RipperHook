using AssetRipper.Assets;

namespace Ruri.RipperHook.AzureNihilEngine;

internal static class GraphicsSettingsDecoder
{
    private const string CustomPipeline = "m_CustomRenderPipeline";
    private const string GlobalSettingsMap = "m_RenderPipelineGlobalSettingsMap";

    public static ObjectValue Decode(IUnityObjectBase asset, ReferenceResolver references, GapReport gaps, string file)
    {
        ObjectValue fields = ValueTreeWalker.Walk(asset, asset.Collection, references, file);
        ObjectValue settings = new();
        if (fields.TryGet(CustomPipeline, out Value? pipeline) && pipeline is ReferenceValue { IsNull: false })
        {
            settings.Add("DefaultRenderPipeline", pipeline);
        }
        if (fields.TryGet(GlobalSettingsMap, out Value? map) && map is ArrayValue { Items.Count: > 0 } pairs)
        {
            if (pairs.Items.Count > 1)
            {
                gaps.Add(GapCategories.UnsupportedLayout, $"{GlobalSettingsMap} names {pairs.Items.Count} render pipelines, the engine has one fixed global settings reference", file);
            }
            else if (pairs.Items[0] is ObjectValue pair && pair.TryGet("second", out Value? settingsReference) && settingsReference is ReferenceValue { IsNull: false })
            {
                settings.Add("GlobalSettings", settingsReference);
            }
        }
        return settings;
    }
}
