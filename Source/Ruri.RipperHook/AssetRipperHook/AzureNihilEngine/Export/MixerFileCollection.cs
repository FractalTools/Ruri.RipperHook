using System.Globalization;
using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.UnityProjects;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_1034;
using AssetRipper.SourceGenerated.Classes.ClassID_240;
using AssetRipper.SourceGenerated.Classes.ClassID_243;
using AssetRipper.SourceGenerated.Classes.ClassID_273;

namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed class MixerFileCollection : ExportCollection
{
    private const string EntitiesKey = "entities";
    private const string ComponentsKey = "components";
    private const string MixerAssetType = "Ruri.ComponentSpace.AudioMixerAssetComponent";
    private const string GroupAssetType = "Ruri.ComponentSpace.AudioMixerGroupAssetComponent";
    private const string GroupConstantType = "Ruri.ComponentSpace.AudioMixerGroupConstantComponent";
    private const string ExposedParameterType = "Ruri.ComponentSpace.AudioMixerExposedParameterComponent";
    private const uint KeyStride = 2;

    private readonly IAudioMixer mixer;
    private readonly List<IAudioMixerGroup> groups;
    private readonly IReadOnlyList<IUnityObjectBase> members;
    private readonly Dictionary<IUnityObjectBase, long> keys = new(ReferenceEqualityComparer.Instance);
    private readonly AzureNihilEngineMapping mapping;
    private readonly GapReport gaps;

    public MixerFileCollection(IAssetExporter exporter, IAudioMixer mixer, AzureNihilEngineMapping mapping, GapReport gaps)
    {
        AssetExporter = exporter;
        this.mixer = mixer;
        this.mapping = mapping;
        this.gaps = gaps;
        groups = AudioMixerDecoder.GroupsOf(mixer);
        List<IUnityObjectBase> all = [mixer];
        foreach (IAudioMixerGroup group in groups)
        {
            all.Add(group);
            if (group is IAudioMixerGroupController controller)
            {
                all.AddRange(controller.EffectsP);
            }
        }
        all.AddRange(mixer.Snapshots_C240P);
        members = all;
        uint next = 0;
        foreach (IUnityObjectBase member in all)
        {
            keys[member] = ExportIdHandler.GetMainExportID(member, next);
            next += KeyStride;
        }
        GUID = UnityGuid.Parse(EntityFileCollection.StableGuid(mixer).ToString("N", CultureInfo.InvariantCulture));
    }

    public override UnityGuid GUID { get; }

    public override IAssetExporter AssetExporter { get; }

    public override AssetCollection File => mixer.Collection;

    public override IEnumerable<IUnityObjectBase> Assets => members;

    public override string Name => mixer.GetBestName();

    public override bool Contains(IUnityObjectBase asset) => keys.ContainsKey(asset);

    public override long GetExportID(IExportContainer container, IUnityObjectBase asset) => keys[asset];

    public override MetaPtr CreateExportPointer(IExportContainer container, IUnityObjectBase asset, bool isLocal)
    {
        long exportId = GetExportID(container, asset);
        return isLocal ? new MetaPtr(exportId) : new MetaPtr(exportId, GUID, AssetExporter.ToExportType(asset));
    }

    protected override string GetExportExtension(IUnityObjectBase asset) => mapping.ExtensionOf(mixer.ClassName);

    public override bool Export(IExportContainer container, string projectDirectory, FileSystem fileSystem)
    {
        string description = $"{mixer.ClassName} {Name}";
        Guid fileGuid = Guid.Parse(GUID.ToString());
        long mainKey = keys[mixer];
        DecodedMixer decoded;
        try
        {
            decoded = AudioMixerDecoder.Decode(mixer, groups, gaps, description);
        }
        catch (InvalidDataException exception)
        {
            gaps.Add(GapCategories.UnreadableFile, $"{mixer.ClassName} could not be converted", exception.Message);
            return true;
        }
        ReferenceValue self = ReferenceValue.To(fileGuid, mainKey, true);
        ObjectValue entities = new();
        entities.Add(Key(mainKey), Entity(MixerComponents(decoded, self)));
        ReferenceLedger.Export(fileGuid, mainKey, true);
        for (int index = 0; index < groups.Count; index++)
        {
            long key = keys[groups[index]];
            entities.Add(Key(key), Entity(GroupComponents(decoded.Groups[index].Name, key, fileGuid, self)));
            ReferenceLedger.Export(fileGuid, key, false);
        }
        ObjectValue document = new();
        document.Add(EntitiesKey, entities);
        string path = NewPath(projectDirectory, fileSystem);
        fileSystem.File.WriteAllBytes(path, JsonValueWriter.Write(document, path));
        INativeFormatImporter importer = NativeFormatImporter.Create(container.File, container.ExportVersion);
        importer.MainObjectFileID = mainKey;
        ExportMeta(container, new Meta(GUID, importer), path, fileSystem);
        return true;
    }

    private static string Key(long key) => key.ToString(CultureInfo.InvariantCulture);

    private static ObjectValue Entity(ObjectValue components)
    {
        ObjectValue entity = new();
        entity.Add(ComponentsKey, components);
        return entity;
    }

    private static ObjectValue MixerComponents(DecodedMixer decoded, ReferenceValue self)
    {
        ObjectValue asset = new();
        asset.Add("self", self);
        asset.Add("name", ScalarValue.FromText(decoded.Name));
        ArrayValue constants = new();
        foreach (MixerGroupRow group in decoded.Groups)
        {
            ObjectValue row = new();
            row.Add("name", ScalarValue.FromText(group.Name));
            row.Add("parent", ScalarValue.FromInteger(group.Parent));
            row.Add("volumeDecibels", ScalarValue.FromSingle(group.VolumeDecibels));
            constants.Items.Add(row);
        }
        ObjectValue components = new();
        components.Add(MixerAssetType, asset);
        components.Add(GroupConstantType, constants);
        if (decoded.Parameters.Count > 0)
        {
            ArrayValue exposed = new();
            foreach (MixerParameterRow parameter in decoded.Parameters)
            {
                ObjectValue row = new();
                row.Add("nameHash", ScalarValue.FromUnsigned(parameter.NameHash));
                row.Add("group", ScalarValue.FromInteger(parameter.Group));
                exposed.Items.Add(row);
            }
            components.Add(ExposedParameterType, exposed);
        }
        return components;
    }

    private static ObjectValue GroupComponents(string name, long key, Guid fileGuid, ReferenceValue mixerReference)
    {
        ObjectValue asset = new();
        asset.Add("self", ReferenceValue.To(fileGuid, key, false));
        asset.Add("name", ScalarValue.FromText(name));
        asset.Add("audioMixer", mixerReference);
        ObjectValue components = new();
        components.Add(GroupAssetType, asset);
        return components;
    }

    private string NewPath(string projectDirectory, FileSystem fileSystem)
    {
        string directory = fileSystem.Path.Join(projectDirectory, FileSystem.FixInvalidPathCharacters(mixer.GetBestDirectory()));
        fileSystem.Directory.Create(directory);
        return fileSystem.Path.Join(directory, GetUniqueFileName(mixer, directory, fileSystem));
    }
}
