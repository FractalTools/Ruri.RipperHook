using System.Globalization;
using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.UnityProjects;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_1034;
using AssetRipper.SourceGenerated.Classes.ClassID_74;

namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed class ClipFileCollection : ExportCollection
{
    private const string ClipType = "Ruri.SystemSpace.AnimationClip";

    private readonly IAnimationClip clip;
    private readonly AzureNihilEngineMapping mapping;
    private readonly RecordTable records;
    private readonly GapReport gaps;

    public ClipFileCollection(IAssetExporter exporter, IAnimationClip clip, AzureNihilEngineMapping mapping, RecordTable records, GapReport gaps)
    {
        AssetExporter = exporter;
        this.clip = clip;
        this.mapping = mapping;
        this.records = records;
        this.gaps = gaps;
        GUID = UnityGuid.Parse(EntityFileCollection.StableGuid(clip).ToString("N", CultureInfo.InvariantCulture));
    }

    public override UnityGuid GUID { get; }

    public override IAssetExporter AssetExporter { get; }

    public override AssetCollection File => clip.Collection;

    public override IEnumerable<IUnityObjectBase> Assets => [clip];

    public override string Name => clip.GetBestName();

    public override bool Contains(IUnityObjectBase asset) => ReferenceEquals(asset, clip);

    public override long GetExportID(IExportContainer container, IUnityObjectBase asset) => ExportIdHandler.GetMainExportID(clip);

    public override MetaPtr CreateExportPointer(IExportContainer container, IUnityObjectBase asset, bool isLocal)
    {
        long exportId = GetExportID(container, asset);
        return isLocal ? new MetaPtr(exportId) : new MetaPtr(exportId, GUID, AssetExporter.ToExportType(asset));
    }

    protected override string GetExportExtension(IUnityObjectBase asset) => mapping.ExtensionOf(clip.ClassName);

    public override bool Export(IExportContainer container, string projectDirectory, FileSystem fileSystem)
    {
        Guid fileGuid = Guid.Parse(GUID.ToString());
        ReferenceResolver references = new(container, mapping, records, gaps, fileGuid, null);
        ObjectValue? decoded = ClipDecoder.Decode(clip, references, mapping, gaps, $"{clip.ClassName} {Name}");
        if (decoded is null)
        {
            return true;
        }
        long key = GetExportID(container, clip);
        ObjectValue components = new();
        components.Add(ClipType, decoded);
        ObjectValue entity = new();
        entity.Add("components", components);
        ObjectValue entities = new();
        entities.Add(key.ToString(CultureInfo.InvariantCulture), entity);
        ObjectValue document = new();
        document.Add("entities", entities);
        string directory = fileSystem.Path.Join(projectDirectory, FileSystem.FixInvalidPathCharacters(clip.GetBestDirectory()));
        fileSystem.Directory.Create(directory);
        string path = fileSystem.Path.Join(directory, GetUniqueFileName(clip, directory, fileSystem));
        fileSystem.File.WriteAllBytes(path, JsonValueWriter.Write(document, path));
        ReferenceLedger.Export(fileGuid, key, true);
        INativeFormatImporter importer = NativeFormatImporter.Create(container.File, container.ExportVersion);
        importer.MainObjectFileID = key;
        ExportMeta(container, new Meta(GUID, importer), path, fileSystem);
        return true;
    }
}
