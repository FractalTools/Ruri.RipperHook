using System;
using System.Collections.Generic;
using AssetRipper.Assets.Bundles;
using AssetRipper.Export.UnityProjects;
using Ruri.Hook.Core;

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
    private static ExportPlanFactory? factory;

    public static void Register(ExportPlanFactory registered)
    {
        ArgumentNullException.ThrowIfNull(registered);
        if (factory is not null)
        {
            throw new InvalidOperationException("The export loop follows one plan; a second feature registered another.");
        }
        factory = registered;
        HookManager.RegisterCleanup(() => factory = null);
    }

    public static IExportPlan Create(GameBundle bundle, IReadOnlyList<IExportCollection> collections)
    {
        return factory?.Invoke(bundle, collections) ?? new HostOrder(collections);
    }

    private sealed class HostOrder(IReadOnlyList<IExportCollection> collections) : IExportPlan
    {
        public IEnumerable<IExportCollection> Collections => collections;
    }
}
