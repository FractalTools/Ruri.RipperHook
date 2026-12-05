using System.Globalization;
using AssetRipper.SourceGenerated.Classes.ClassID_205;
using AssetRipper.SourceGenerated.Classes.ClassID_215;
using AssetRipper.SourceGenerated.Classes.ClassID_2;

namespace Ruri.RipperHook.AzureNihilEngine;

internal static class DroppedNotes
{
    public static void Report(IComponent component, GapReport gaps, string where)
    {
        switch (component)
        {
            case ILODGroup group:
                gaps.Add(GapCategories.UnsupportedLayout, "LODGroup is not written: the engine has no switching data (renderer target item 106)", $"{where}: {Describe(group)}");
                break;
            case IReflectionProbe probe:
                gaps.Add(GapCategories.UnsupportedLayout, "ReflectionProbe is not written: the engine component has no influence volume (renderer target item 107)", $"{where}: box {probe.BoxSize.X.ToString(CultureInfo.InvariantCulture)}x{probe.BoxSize.Y.ToString(CultureInfo.InvariantCulture)}x{probe.BoxSize.Z.ToString(CultureInfo.InvariantCulture)} offset {probe.BoxOffset.X.ToString(CultureInfo.InvariantCulture)},{probe.BoxOffset.Y.ToString(CultureInfo.InvariantCulture)},{probe.BoxOffset.Z.ToString(CultureInfo.InvariantCulture)} blend {probe.BlendDistance.ToString(CultureInfo.InvariantCulture)} importance {probe.Importance_Int32.ToString(CultureInfo.InvariantCulture)}");
                break;
        }
    }

    private static string Describe(ILODGroup group)
    {
        List<string> levels = new();
        foreach (var level in group.LODs)
        {
            levels.Add($"{level.ScreenRelativeHeight.ToString(CultureInfo.InvariantCulture)}/{level.FadeTransitionWidth.ToString(CultureInfo.InvariantCulture)}");
        }
        return $"{levels.Count} levels height/fade {string.Join(" ", levels)} size {group.Size.ToString(CultureInfo.InvariantCulture)}";
    }
}
