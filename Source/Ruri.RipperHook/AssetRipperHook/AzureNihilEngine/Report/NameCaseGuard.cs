using System.Collections.Concurrent;
using AssetRipper.Import.Logging;

namespace Ruri.RipperHook.AzureNihilEngine;

internal static class NameCaseGuard
{
    private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, ConcurrentDictionary<string, byte>>> Groups = new(StringComparer.Ordinal);

    public static void Observe(string group, string text)
    {
        Groups.GetOrAdd(group, static _ => new ConcurrentDictionary<string, ConcurrentDictionary<string, byte>>(StringComparer.Ordinal))
            .GetOrAdd(text.ToLowerInvariant(), static _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal))
            .TryAdd(text, 0);
    }

    public static void Reset() => Groups.Clear();

    public static int Report(GapReport gaps)
    {
        int pairs = 0;
        foreach (KeyValuePair<string, ConcurrentDictionary<string, ConcurrentDictionary<string, byte>>> group in Groups)
        {
            int distinct = 0;
            foreach (KeyValuePair<string, ConcurrentDictionary<string, byte>> folded in group.Value)
            {
                distinct += folded.Value.Count;
                int variants = folded.Value.Count;
                if (variants > 1)
                {
                    pairs += variants * (variants - 1) / 2;
                    gaps.Add(GapCategories.CaseCollidingName, group.Key, string.Join(" | ", folded.Value.Keys.Order(StringComparer.Ordinal)));
                }
            }
            gaps.Add(GapCategories.NameValues, group.Key, null, distinct);
        }
        Logger.Info(LogCategory.Export, $"[AzureNihilEngine] names that differ only by case: {pairs} pairs");
        return pairs;
    }
}
