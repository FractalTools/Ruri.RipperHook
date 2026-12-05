using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_4;

namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed class NodeObject
{
    public required long Key { get; init; }

    public required IGameObject GameObject { get; init; }

    public required ITransform Transform { get; init; }

    public required string Name { get; init; }

    public required bool Active { get; init; }

    public long ParentKey { get; set; }

    public List<NodeComponent> Components { get; } = new();

    public List<NodeObject> Children { get; } = new();
}
