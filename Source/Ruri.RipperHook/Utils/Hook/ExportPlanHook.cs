using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AssetRipper.Assets.Bundles;
using AssetRipper.Export.UnityProjects;

namespace Ruri.RipperHook.HookUtils.ExportPlanHook;

/// <summary>
/// What the export loop writes and in which order. The sequence is read lazily, so a plan may add collections to it
/// while an earlier one is being written.
/// </summary>
public interface IExportPlan
{
    IEnumerable<IExportCollection> Collections { get; }
}

public delegate IExportPlan ExportPlanFactory(GameBundle bundle, IReadOnlyList<IExportCollection> collections);

public static class ExportPlanHook
{
    public static IReadOnlyList<Regex> RootNames { get; set; } = [];

    private static readonly ConditionalWeakTable<ProjectExporter, ExportPlanFactory> Factories = new();

    /// <summary>The plan one export follows, stated by the feature that chose that export's exporters.</summary>
    public static void Register(ProjectExporter exporter, ExportPlanFactory registered)
    {
        ArgumentNullException.ThrowIfNull(registered);
        if (!Factories.TryAdd(exporter, registered))
        {
            throw new InvalidOperationException("The export loop follows one plan; a second feature registered another.");
        }
    }

    public static IExportPlan Create(ProjectExporter exporter, GameBundle bundle, IReadOnlyList<IExportCollection> collections)
    {
        return Factories.TryGetValue(exporter, out ExportPlanFactory? factory) ? factory(bundle, collections) : new HostOrder(collections);
    }

    private sealed class HostOrder(IReadOnlyList<IExportCollection> collections) : IExportPlan
    {
        public IEnumerable<IExportCollection> Collections => collections;
    }
}
