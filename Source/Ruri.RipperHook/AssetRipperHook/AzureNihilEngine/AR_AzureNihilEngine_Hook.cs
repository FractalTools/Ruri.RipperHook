using AssetRipper.Assets;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Configuration;
using AssetRipper.Processing.Textures;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.IO.Files;
using Mono.Cecil.Cil;
using MonoMod.Cil;

namespace Ruri.RipperHook.AzureNihilEngine;

[RipperFeature("AzureNihilEngine")]
public partial class AR_AzureNihilEngine_Hook : RipperHookCommon
{
    protected AR_AzureNihilEngine_Hook()
    {
    }

    protected override void InitAttributeHook()
    {
        AzureNihilEngineSession.Reset();
        HookManager.RegisterCleanup(AzureNihilEngineSession.Reset);
        base.InitAttributeHook();
    }

    [RetargetMethod(typeof(ProjectExporter), nameof(ProjectExporter.DoFinalOverrides), isBefore: false, isReturn: false)]
    public static void ProjectExporter_DoFinalOverrides(ProjectExporter exporter, FullConfiguration settings)
    {
        List<string> drifts = AzureNihilEngineSession.Records.CheckAgainstEngine(AzureNihilEngineSession.Types, AzureNihilEngineSession.Gaps);
        if (drifts.Count > 0)
        {
            throw new InvalidDataException($"[AzureNihilEngine] {drifts.Count} record plan fields no longer match the engine type package, regenerate the type package with Ruri.Tpk --azurenihilengine and fix the plans (first ones: {string.Join("; ", drifts.Take(12))})");
        }
        exporter.OverrideExporter<IUnityObjectBase>(
            new AzureNihilEngineExporter(AzureNihilEngineSession.Mapping, AzureNihilEngineSession.Types, AzureNihilEngineSession.Records, AzureNihilEngineSession.Gaps),
            allowInheritance: true);
        DdsTextureExporter textures = new(settings);
        exporter.OverrideExporter<ITexture2D>(textures);
        exporter.OverrideExporter<ISprite>(textures);
        exporter.OverrideExporter<SpriteInformationObject>(textures);
    }

    [RetargetMethodFunc(typeof(ProjectExporter), "CreateCollections")]
    public static bool ProjectExporter_CreateCollections(ILContext il)
    {
        ILCursor cursor = new(il);
        int injected = 0;
        while (cursor.TryGotoNext(MoveType.Before, static instruction => instruction.OpCode == OpCodes.Ret))
        {
            cursor.EmitDelegate<Func<List<IExportCollection>, List<IExportCollection>>>(CollectionGuids.Anchor);
            cursor.Index++;
            injected++;
        }
        return injected > 0;
    }

    [RetargetMethod(typeof(ExportCollection), "ExportMeta")]
    public static void ExportCollection_ExportMeta(IExportContainer container, Meta meta, string filePath, FileSystem fileSystem)
    {
        UnityYamlNode document = MetaJson.FromAssetRipper(meta.ExportYamlDocument(container).Root!);
        if (container is ProjectAssetContainer { CurrentCollection: DdsTextureCollection { NormalEncoding: { } encoding } }
            && document is UnityYamlMapping root
            && root.TryGet("TextureImporter", out UnityYamlNode? importer)
            && importer is UnityYamlMapping block)
        {
            block.Add("normalEncoding", new UnityYamlScalar(encoding, true));
        }
        fileSystem.File.WriteAllBytes(filePath + ".meta", MetaJson.Write(document, AzureNihilEngineSession.Mapping));
    }

    [RetargetMethod(typeof(CoreConfiguration), "get_ProjectRootPath")]
    public static string CoreConfiguration_ProjectRootPath(CoreConfiguration configuration)
    {
        return configuration.ExportRootPath;
    }

    [RetargetMethodFunc(typeof(ExportHandler), "GetPostExporters")]
    public static bool ExportHandler_GetPostExporters(ILContext il)
    {
        ILCursor cursor = new(il);
        int injected = 0;
        while (cursor.TryGotoNext(MoveType.Before, static instruction => instruction.OpCode == OpCodes.Ret))
        {
            cursor.Emit(OpCodes.Pop);
            cursor.EmitDelegate<Func<IEnumerable<IPostExporter>>>(PostExporters);
            cursor.Index++;
            injected++;
        }
        return injected > 0;
    }

    private static IEnumerable<IPostExporter> PostExporters()
    {
        return [new AzureNihilEnginePostExporter(AzureNihilEngineSession.Mapping, AzureNihilEngineSession.Gaps)];
    }
}
