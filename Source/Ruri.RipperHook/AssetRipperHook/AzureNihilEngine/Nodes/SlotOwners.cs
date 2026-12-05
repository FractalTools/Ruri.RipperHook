namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed class SlotOwners
{
    private readonly Dictionary<(long Host, string Slot), string> owners = new();
    private readonly Dictionary<string, List<(long Host, int Rows)>> carriers = new(StringComparer.Ordinal);
    private readonly List<string> collisions = [];

    public void Add(NodeComponent component, List<string> slots)
    {
        if (slots.Count == 0)
        {
            return;
        }
        if (!carriers.TryGetValue(component.ClassName, out List<(long Host, int Rows)>? list))
        {
            carriers[component.ClassName] = list = [];
        }
        list.Add((component.HostKey, slots.Count));
        foreach (string slot in slots)
        {
            if (owners.TryGetValue((component.HostKey, slot), out string? other) && other != component.ClassName)
            {
                collisions.Add($"{slot}: {component.ClassName} and {other}");
            }
            owners[(component.HostKey, slot)] = component.ClassName;
        }
    }

    public void Report(GapReport gaps, string where)
    {
        foreach (KeyValuePair<string, List<(long Host, int Rows)>> pair in carriers)
        {
            if (pair.Value.Count < 2)
            {
                continue;
            }
            bool sameEntity = pair.Value.GroupBy(static item => item.Host).Any(static group => group.Count() > 1);
            gaps.Add(GapCategories.DuplicateEventOwner, $"{pair.Key} x{pair.Value.Count} ({(sameEntity ? "same entity" : "hosted separately")})", where);
        }
        foreach (string collision in collisions)
        {
            gaps.Add(GapCategories.DuplicateEventOwner, "slot shared by two classes", $"{where}: {collision}");
        }
    }
}
