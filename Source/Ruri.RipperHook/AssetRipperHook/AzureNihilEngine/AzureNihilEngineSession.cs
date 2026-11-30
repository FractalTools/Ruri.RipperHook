namespace Ruri.RipperHook.AzureNihilEngine;

public static class AzureNihilEngineSession
{
    private static readonly object Gate = new();

    private static string? mappingPath;
    private static string? typesPath;
    private static string? gapReportPath;
    private static string? packageCachePath;
    private static string? recordsPath;
    private static Lazy<AzureNihilEngineMapping> mapping = NewMapping();
    private static Lazy<RecordTable> records = NewRecords();
    private static Lazy<EngineTypes> types = NewTypes();
    private static GapReport gaps = new();

    internal static AzureNihilEngineMapping Mapping => mapping.Value;

    internal static EngineTypes Types => types.Value;

    internal static RecordTable Records => records.Value;

    internal static GapReport Gaps => gaps;

    internal static string? GapReportPath => gapReportPath;

    internal static string? PackageCachePath => packageCachePath;

    public static void Configure(string? mappingOverride, string? gapReportOverride, string? typesOverride, string? packageCacheOverride, string? recordsOverride)
    {
        lock (Gate)
        {
            mappingPath = mappingOverride;
            gapReportPath = gapReportOverride;
            typesPath = typesOverride;
            packageCachePath = packageCacheOverride;
            recordsPath = recordsOverride;
            Reset();
        }
    }

    public static void Reset()
    {
        lock (Gate)
        {
            mapping = NewMapping();
            types = NewTypes();
            records = NewRecords();
            gaps = new GapReport();
        }
    }

    private static Lazy<AzureNihilEngineMapping> NewMapping() => new(() => AzureNihilEngineMapping.Load(mappingPath));

    private static Lazy<EngineTypes> NewTypes() => new(() => EngineTypes.Load(typesPath));

    private static Lazy<RecordTable> NewRecords() => new(() => RecordTable.Load(recordsPath));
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
