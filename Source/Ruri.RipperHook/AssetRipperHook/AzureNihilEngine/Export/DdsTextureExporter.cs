using AssetRipper.Assets;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.Project;
using AssetRipper.Export.UnityProjects.Textures;
using AssetRipper.IO.Files;
using AssetRipper.Processing.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;

namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed class DdsTextureExporter(FullConfiguration configuration) : TextureAssetExporter(configuration)
{
    private readonly bool exportSprites = configuration.ExportSettings.SpriteExportMode is not SpriteExportMode.Yaml;

    public override bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out IExportCollection? exportCollection)
    {
        if (asset.MainAsset is SpriteInformationObject information && (exportSprites || asset is not ISprite))
        {
            exportCollection = new DdsTextureCollection(this, information, exportSprites);
            return true;
        }
        exportCollection = null;
        return false;
    }
}

internal sealed class DdsTextureCollection(DdsTextureExporter exporter, SpriteInformationObject information, bool exportSprites) : TextureExportCollection(exporter, information, exportSprites)
{
    public string? NormalEncoding => !Asset.LightmapFormat_C28E.IsNormalmap() ? null : Asset.Format_C28E == TextureFormat.BC5 ? "BC5" : Asset.LightmapFormat_C28E == TextureUsageMode.NormalmapDXT5nm ? "DXT5nm" : "RGB";

    protected override string GetExportExtension(IUnityObjectBase asset) => DdsTexture.Passes(Asset) ? "dds" : base.GetExportExtension(asset);

    protected override bool ExportInner(IExportContainer container, string filePath, string dirPath, FileSystem fileSystem)
    {
        return DdsTexture.Passes(Asset) && DdsTexture.Write(Asset, filePath, fileSystem) || base.ExportInner(container, filePath, dirPath, fileSystem);
    }
}
