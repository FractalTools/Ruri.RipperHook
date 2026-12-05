using System.Collections.Concurrent;
using AssetRipper.Import.Logging;

namespace Ruri.RipperHook.AzureNihilEngine;

internal static class ReferenceLedger
{
    [ThreadStatic]
    private static string? writing;

    private static readonly ConcurrentDictionary<Guid, (int Count, string Sample, string Detail)> Produced = new();
    private static readonly ConcurrentDictionary<Guid, byte> Exported = new();

    public static string? Writing
    {
        get => writing;
        set => writing = value;
    }

    public static void Produce(ReferenceValue reference)
    {
        string where = reference.Origin.Length > 0 ? reference.Origin : writing ?? string.Empty;
        Produced.AddOrUpdate(reference.Target, (1, where, reference.Detail), static (_, old) => (old.Count + 1, old.Sample, old.Detail));
    }

    public static void Export(Guid target) => Exported.TryAdd(target, 0);

    public static void Export(Guid fileGuid, long key, bool isMain) => Export(ObjectGuid.OfUnityObject(fileGuid, key, isMain));

    public static void Reset()
    {
        Produced.Clear();
        Exported.Clear();
    }

    public static int Report(GapReport gaps)
    {
        int total = 0;
        int unresolved = 0;
        int unresolvedDistinct = 0;
        foreach (KeyValuePair<Guid, (int Count, string Sample, string Detail)> pair in Produced)
        {
            total += pair.Value.Count;
            if (Exported.ContainsKey(pair.Key))
            {
                continue;
            }
            unresolved += pair.Value.Count;
            unresolvedDistinct++;
            gaps.Add(GapCategories.UnresolvedReference, pair.Value.Detail.Length > 0 ? pair.Value.Detail : pair.Key.ToString("N"), pair.Value.Sample, pair.Value.Count);
        }
        Logger.Info(LogCategory.Export, $"[AzureNihilEngine] references: produced {total} ({Produced.Count} distinct), unresolved {unresolved} ({unresolvedDistinct} distinct)");
        return unresolved;
    }
}
