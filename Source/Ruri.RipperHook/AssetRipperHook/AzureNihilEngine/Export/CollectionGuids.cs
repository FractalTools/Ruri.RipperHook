using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using AssetRipper.Assets;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Primitives;

namespace Ruri.RipperHook.AzureNihilEngine;

internal static class CollectionGuids
{
    private const string BackingField = "<GUID>k__BackingField";
    private const string AssetProperty = "Asset";

    private static readonly ConcurrentDictionary<Type, (FieldInfo Guid, PropertyInfo Asset)?> Layouts = new();

    public static List<IExportCollection> Anchor(List<IExportCollection> collections)
    {
        foreach (IExportCollection collection in collections)
        {
            if (Layouts.GetOrAdd(collection.GetType(), LayoutOf) is { } layout)
            {
                IUnityObjectBase asset = (IUnityObjectBase)layout.Asset.GetValue(collection)!;
                layout.Guid.SetValue(collection, UnityGuid.Parse(EntityFileCollection.StableGuid(asset).ToString("N", CultureInfo.InvariantCulture)));
            }
            if (collection.Exportable && collection is ExportCollection exportable)
            {
                ReferenceLedger.Export(Guid.Parse(exportable.GUID.ToString()));
            }
        }
        return collections;
    }

    private static (FieldInfo Guid, PropertyInfo Asset)? LayoutOf(Type type)
    {
        for (Type? current = type; current is not null; current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(AssetExportCollection<>))
            {
                return (current.GetField(BackingField, BindingFlags.Instance | BindingFlags.NonPublic)!, current.GetProperty(AssetProperty)!);
            }
        }
        return null;
    }
}
