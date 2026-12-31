using System.Runtime.CompilerServices;

namespace Ruri.RipperHook.AR;

public static class BlendDirectPoseTimes
{
    private static readonly ConditionalWeakTable<object, uint[]> _eventIds = new();
    private static readonly ConditionalWeakTable<object, string[]> _parameters = new();

    public static void SetEventIds(object directData, uint[] eventIds)
    {
        _eventIds.AddOrUpdate(directData, eventIds);
    }

    public static bool TryGetEventIds(object directData, out uint[] eventIds)
    {
        if (_eventIds.TryGetValue(directData, out uint[]? found))
        {
            eventIds = found;
            return true;
        }
        eventIds = null!;
        return false;
    }

    public static void Set(object blendTree, string[] parameters)
    {
        _parameters.AddOrUpdate(blendTree, parameters);
    }

    public static bool TryGet(object blendTree, out string[] parameters)
    {
        if (_parameters.TryGetValue(blendTree, out string[]? found))
        {
            parameters = found;
            return true;
        }
        parameters = null!;
        return false;
    }
}
