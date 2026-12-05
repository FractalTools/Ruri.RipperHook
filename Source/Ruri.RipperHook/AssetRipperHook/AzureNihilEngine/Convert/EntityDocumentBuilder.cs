using AssetRipper.Assets;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_43;

namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed class EntityDocumentBuilder(AzureNihilEngineMapping mapping, EngineTypes types, RecordTable records, GapReport gaps)
{
    private const string GraphicsSettingsClass = "GraphicsSettings";

    public ObjectValue? BuildComponents(IUnityObjectBase asset, ReferenceResolver references, string file, List<string> disabled)
    {
        ClassRow row = mapping.RowOf(asset.ClassName);
        return row.Kind switch
        {
            ClassKind.Scripted => BuildScripted(asset, references, file, disabled),
            ClassKind.Mapped => BuildMapped(asset, row, references, file),
            _ => null,
        };
    }

    private ObjectValue? BuildScripted(IUnityObjectBase asset, ReferenceResolver references, string file, List<string> disabled)
    {
        if (asset is not IMonoBehaviour behaviour)
        {
            return null;
        }
        bool reportedByReader = asset.Collection is UnityYamlAssetCollection;
        IMonoScript? script = behaviour.ScriptP;
        if (script is not null && mapping.ScriptDecoders.TryGetValue(script.Namespace.String.Length == 0 ? script.ClassName_R.String : script.Namespace.String + "." + script.ClassName_R.String, out string? decoder))
        {
            return behaviour.LoadStructure() is { } decoded
                ? ScriptDecoders.Run(decoder, behaviour.Name.String, WithoutBookkeeping(ValueTreeWalker.Walk(decoded, asset.Collection, references, file)), mapping, gaps, file)
                : null;
        }
        if (script is not null && records.TryFind(script, out RecordClass? record))
        {
            return BuildRecord(behaviour, script, record, references, file, disabled);
        }
        SerializableStructure? structure = behaviour.LoadStructure();
        if (structure is null || script is null)
        {
            if (!reportedByReader)
            {
                gaps.Add(GapCategories.UnresolvedScript, script?.ClassName_R.String ?? "(no script)", file);
            }
            return null;
        }
        if (!ScriptIdentity.TryResolve(types, script.Namespace.String, script.ClassName_R.String, out EngineClass? engineClass, out string reason))
        {
            if (!reportedByReader)
            {
                gaps.Add(GapCategories.UnresolvedClass, reason, file);
            }
            return null;
        }
        ObjectValue source = ValueTreeWalker.Walk(structure, asset.Collection, references, file);
        return new EntityConverter(mapping, types, gaps, file).ConvertScripted(source, engineClass);
    }

    private ObjectValue? BuildRecord(IMonoBehaviour behaviour, IMonoScript script, RecordClass record, ReferenceResolver references, string file, List<string> disabled)
    {
        string className = script.ClassName_R.String;
        if (record.TargetOnly)
        {
            gaps.Add(GapCategories.UnmappedClass, $"{className} (the record table names its component type only)", file);
            return null;
        }
        ObjectValue fields;
        if (behaviour.Collection is UnityYamlAssetCollection yaml && yaml.Bodies.TryGetValue(behaviour.PathID, out UnityYamlMapping? body))
        {
            fields = new YamlValues(yaml, mapping, records, gaps, file).Read(body);
        }
        else if (behaviour.LoadStructure() is { } structure)
        {
            fields = WithoutBookkeeping(ValueTreeWalker.Walk(structure, behaviour.Collection, references, file));
        }
        else
        {
            gaps.Add(GapCategories.UnresolvedScript, className, file);
            return null;
        }
        RecordEntry entry = new(className, behaviour.Enabled != 0, behaviour.Name.String, behaviour.Name.String, fields, references.Local(behaviour.PathID).Target, static () => [], static _ => null);
        return new RecordConverter(records, mapping, gaps, file).Convert(entry, record, disabled);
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

    private ObjectValue? BuildMapped(IUnityObjectBase asset, ClassRow row, ReferenceResolver references, string file)
    {
        string engineType = row.EngineType ?? string.Empty;
        if (!types.TryGet(engineType, out EngineClass? engineClass))
        {
            gaps.Add(GapCategories.NoEngineType, $"{asset.ClassName} -> {engineType}", file);
            return null;
        }
        ObjectValue? source = asset switch
        {
            IMaterial material => MaterialDecoder.Decode(material, references, gaps, file),
            IMesh mesh => MeshDecoder.Decode(mesh, gaps, file),
            _ when asset.ClassName == GraphicsSettingsClass => GraphicsSettingsDecoder.Decode(asset, references, gaps, file),
            _ => null,
        };
        if (source is null)
        {
            gaps.Add(GapCategories.UnmappedClass, $"{asset.ClassName} has no typed decoder", file);
            return null;
        }
        return new EntityConverter(mapping, types, gaps, file).ConvertMapped(source, engineClass.FullName, engineClass.Shape);
    }
}
