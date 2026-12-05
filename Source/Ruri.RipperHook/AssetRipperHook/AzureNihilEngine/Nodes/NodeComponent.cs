using AssetRipper.SourceGenerated.Classes.ClassID_2;

namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed class NodeComponent
{
    public required IComponent Component { get; init; }

    public required string ClassName { get; init; }

    public RecordClass? Row { get; init; }

    public bool Bound { get; init; }

    public bool Dropped { get; init; }

    public long HostKey { get; set; }
}
