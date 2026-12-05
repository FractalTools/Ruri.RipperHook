using Ruri.RipperHook.BlenderBridge.Data;

namespace Ruri.RipperHook.AzureNihilEngine;

public static class AzureNihilEngineSession
{
    public const string RecordsOption = "azurenihil.records";

    private static readonly object Gate = new();

    private static string? mappingPath;
    private static string? typesPath;
    private static string? gapReportPath;
    private static string? packageCachePath;
    private static string? recordsLoadedFrom;
    private static RecordTable? records;
    private static Lazy<AzureNihilEngineMapping> mapping = NewMapping();
    private static Lazy<EngineTypes> types = NewTypes();
    private static GapReport gaps = new();

    internal static AzureNihilEngineMapping Mapping => mapping.Value;

    internal static EngineTypes Types => types.Value;

    internal static RecordTable Records
    {
        get
        {
            lock (Gate)
            {
                string path = Session.Option(RecordsOption);
                if (records is null || !string.Equals(recordsLoadedFrom, path, StringComparison.Ordinal))
                {
                    records = RecordTable.Load(path);
                    recordsLoadedFrom = path;
                }
                return records;
            }
        }
    }

    internal static GapReport Gaps => gaps;

    internal static string? GapReportPath => gapReportPath;

    internal static string? PackageCachePath => packageCachePath;

    public static void Configure(string? mappingOverride, string? gapReportOverride, string? typesOverride, string? packageCacheOverride)
    {
        lock (Gate)
        {
            mappingPath = mappingOverride;
            gapReportPath = gapReportOverride;
            typesPath = typesOverride;
            packageCachePath = packageCacheOverride;
            Reset();
        }
    }

    public static void Reset()
    {
        lock (Gate)
        {
            mapping = NewMapping();
            types = NewTypes();
            records = null;
            gaps = new GapReport();
            ReferenceLedger.Reset();
            NameCaseGuard.Reset();
            SkeletonPlans.Reset();
            ClipAvatars.Reset();
        }
    }

    private static Lazy<AzureNihilEngineMapping> NewMapping() => new(() => AzureNihilEngineMapping.Load(mappingPath));

    private static Lazy<EngineTypes> NewTypes() => new(() => EngineTypes.Load(typesPath));
}

public static class UnityProjectLayout
{
    private const string AssetsDirectoryName = "Assets";
    private const string ProjectSettingsDirectoryName = "ProjectSettings";

    public static bool IsProjectRoot(string path)
    {
        return Directory.Exists(Path.Combine(path, AssetsDirectoryName))
            && Directory.Exists(Path.Combine(path, ProjectSettingsDirectoryName));
    }
}
