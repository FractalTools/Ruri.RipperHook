using System.Collections.Concurrent;
using System.Globalization;
using AssetRipper.IO.Files;

namespace Ruri.RipperHook.AzureNihilEngine;

internal static class GapCategories
{
    public const string UnmappedClass = "unmappedClasses";
    public const string UnmappedAction = "unmappedActions";
    public const string UnmappedEventSlot = "unmappedEventSlots";
    public const string DuplicateEventOwner = "duplicateEventOwners";
    public const string CaseCollidingName = "caseCollidingNames";
    public const string NameValues = "distinctNameValues";
    public const string RecordPlanDrift = "recordPlanDrift";
    public const string IgnoredAssetReference = "ignoredAssetReferences";
    public const string IgnoredValue = "ignoredFieldValues";
    public const string ListedReference = "listedIgnoreReferences";
    public const string ClipPlan = "clipPlan";
    public const string ClipRefused = "clipRefused";
    public const string SkeletonPlan = "skeletonPlan";
    public const string SkeletonRefused = "skeletonRefused";
    public const string NoEngineType = "noEngineType";
    public const string UnresolvedClass = "unresolvedClasses";
    public const string UnresolvedScript = "unresolvedScripts";
    public const string IgnoredField = "ignoredFields";
    public const string ShapeMismatch = "shapeMismatches";
    public const string DanglingReference = "danglingReferences";
    public const string UnconvertedReference = "referencesToUnconvertedAssets";
    public const string UnresolvedReference = "unresolvedReferences";
    public const string DuplicateComponent = "duplicateComponents";
    public const string UnmappedImporter = "unmappedImporters";
    public const string UnreadableFile = "unreadableFiles";
    public const string OrphanMeta = "orphanMetas";
    public const string UnsupportedLayout = "unsupportedLayouts";
    public const string PackageReferenceBlanked = "packageReferencesBlanked";
    public const string PackageReferenceRedirected = "packageReferencesRedirected";
}

internal sealed class GapReport
{
    public const string FileName = "AzureNihilEngineGapReport.json";

    private const int SampleLimit = 25;
    private const int MaximumShown = 160;

    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, int>> counts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, ConcurrentQueue<string>>> samples = new(StringComparer.Ordinal);

    public string ProjectName { get; set; } = string.Empty;

    public string ProjectVersion { get; set; } = string.Empty;

    public void Add(string category, string key, string? sample = null, int count = 1)
    {
        ConcurrentDictionary<string, int> bucket = counts.GetOrAdd(category, static _ => new ConcurrentDictionary<string, int>(StringComparer.Ordinal));
        bucket.AddOrUpdate(key, count, (_, existing) => existing + count);
        if (sample is null)
        {
            return;
        }
        ConcurrentQueue<string> queue = samples.GetOrAdd(category, static _ => new ConcurrentDictionary<string, ConcurrentQueue<string>>(StringComparer.Ordinal)).GetOrAdd(key, static _ => new ConcurrentQueue<string>());
        if (queue.Count < (category is GapCategories.SkeletonRefused or GapCategories.SkeletonPlan or GapCategories.ClipPlan or GapCategories.ClipRefused ? int.MaxValue : SampleLimit))
        {
            queue.Enqueue(sample);
        }
    }

    public void AddUnclaimed(AzureNihilEngineMapping mapping, string className, string field, Value value, string where)
    {
        if (mapping.IsIgnoredField(className, field))
        {
            AuditListed($"{className}.{field}", value, where);
            return;
        }
        string key = $"{className}.{field}";
        Add(GapCategories.IgnoredField, key, where);
        if (HoldsReference(value))
        {
            Add(GapCategories.IgnoredAssetReference, key, where);
        }
        Add(GapCategories.IgnoredValue, $"{key} = {ShownOf(value)}");
    }

    public void AuditListed(string key, Value value, string where)
    {
        if (FirstReference(value) is { } reference)
        {
            Add(GapCategories.ListedReference, key, $"{where} -> {reference.ComponentType} {reference.Target}");
        }
    }

    private static ReferenceValue? FirstReference(Value value) => value switch
    {
        ReferenceValue { IsNull: false, IsLocal: false } reference => reference,
        ArrayValue array => array.Items.Select(FirstReference).FirstOrDefault(static found => found is not null),
        ObjectValue entity => entity.Fields.Select(static field => FirstReference(field.Value)).FirstOrDefault(static found => found is not null),
        _ => null,
    };

    private static string ShownOf(Value value)
    {
        string text = value switch
        {
            ScalarValue { Kind: ScalarKind.Text } scalar => scalar.Text,
            ScalarValue { Kind: ScalarKind.Bytes } scalar => $"{scalar.Bytes.Length} bytes",
            ScalarValue { Kind: ScalarKind.Single or ScalarKind.Double } scalar => scalar.Floating.ToString("R", CultureInfo.InvariantCulture),
            ScalarValue { Kind: ScalarKind.Unsigned } scalar => scalar.Unsigned.ToString(CultureInfo.InvariantCulture),
            ScalarValue scalar => scalar.Signed.ToString(CultureInfo.InvariantCulture),
            ReferenceValue { IsNull: true } => "null",
            ReferenceValue => "reference",
            ArrayValue array => $"[{string.Join(",", array.Items.Select(ShownOf))}]",
            ObjectValue entity => $"{{{string.Join(",", entity.Fields.Select(static field => $"{field.Key}:{ShownOf(field.Value)}"))}}}",
            _ => string.Empty,
        };
        return text.Length > MaximumShown ? text[..MaximumShown] + "..." : text;
    }

    private static bool HoldsReference(Value value) => value switch
    {
        ReferenceValue reference => !reference.IsNull,
        ArrayValue array => array.Items.Exists(HoldsReference),
        ObjectValue entity => entity.Fields.Any(static field => HoldsReference(field.Value)),
        _ => false,
    };

    public int CountOf(string category)
    {
        return counts.TryGetValue(category, out ConcurrentDictionary<string, int>? bucket) ? bucket.Values.Sum() : 0;
    }

    public ObjectValue ToValue()
    {
        ObjectValue root = new();
        if (ProjectName.Length > 0 || ProjectVersion.Length > 0)
        {
            ObjectValue project = new();
            project.Add("name", ScalarValue.FromText(ProjectName));
            project.Add("unityVersion", ScalarValue.FromText(ProjectVersion));
            root.Add("project", project);
        }
        foreach (string category in counts.Keys.Order(StringComparer.Ordinal))
        {
            ObjectValue bucket = new();
            long total = 0;
            foreach (KeyValuePair<string, int> entry in counts[category].OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            {
                bucket.Add(entry.Key, ScalarValue.FromInteger(entry.Value));
                total += entry.Value;
            }
            ObjectValue section = new();
            section.Add("total", ScalarValue.FromInteger(total));
            section.Add("distinct", ScalarValue.FromInteger(bucket.Count));
            section.Add("counts", bucket);
            if (samples.TryGetValue(category, out ConcurrentDictionary<string, ConcurrentQueue<string>>? byKey))
            {
                ObjectValue examples = new();
                foreach (KeyValuePair<string, ConcurrentQueue<string>> entry in byKey.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
                {
                    ArrayValue list = new();
                    foreach (string sample in entry.Value)
                    {
                        list.Items.Add(ScalarValue.FromText(sample));
                    }
                    examples.Add(entry.Key, list);
                }
                section.Add("samples", examples);
            }
            root.Add(category, section);
        }
        return root;
    }

    public void Write(FileSystem fileSystem, string path)
    {
        string? directory = fileSystem.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            fileSystem.Directory.Create(directory);
        }
        fileSystem.File.WriteAllBytes(path, JsonValueWriter.Write(ToValue()));
    }
}
