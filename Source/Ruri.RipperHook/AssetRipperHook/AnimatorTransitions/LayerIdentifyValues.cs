using System.Runtime.CompilerServices;

namespace Ruri.RipperHook.AR;

public static class LayerIdentifyValues
{
    private static readonly ConditionalWeakTable<object, bool[]> _values = new();

    public static void Set(object controller, bool[] values)
    {
        _values.AddOrUpdate(controller, values);
    }

    public static bool IsEnabled(object controller, int layerIndex)
    {
        return _values.TryGetValue(controller, out bool[]? values)
            && layerIndex >= 0
            && layerIndex < values.Length
            && values[layerIndex];
    }
}
