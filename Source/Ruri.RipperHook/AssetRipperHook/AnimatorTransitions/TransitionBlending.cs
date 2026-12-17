using System.Runtime.CompilerServices;

namespace Ruri.RipperHook.AR;

/// <summary>A game's own transition fields the stock transition constant has no slot for: how the transition shapes its blend weight
/// and whether it blends root motion, filled by the game hook that reads them and read by an exporter that writes them out.</summary>
public static class TransitionBlending
{
    private static readonly ConditionalWeakTable<object, TransitionBlend> Blends = new();

    public static void Set(object transition, TransitionBlend blend)
    {
        Blends.AddOrUpdate(transition, blend);
    }

    public static bool TryGet(object transition, out TransitionBlend blend)
    {
        if (Blends.TryGetValue(transition, out TransitionBlend? found))
        {
            blend = found;
            return true;
        }
        blend = null!;
        return false;
    }
}
