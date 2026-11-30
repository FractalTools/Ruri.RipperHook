using AssetRipper.SourceGenerated.Classes.ClassID_43;
using System.Runtime.CompilerServices;

namespace Ruri.RipperHook.AR;

/// <summary>The combined mesh and the comma-joined sub mesh indices a separated mesh was cut from, which is its identity because it lives in no archive.</summary>
public sealed class SeparatedMeshOrigin
{
    private static readonly ConditionalWeakTable<IMesh, SeparatedMeshOrigin> _origins = new();

    public SeparatedMeshOrigin(IMesh combinedMesh, string subMeshes)
    {
        CombinedMesh = combinedMesh;
        SubMeshes = subMeshes;
    }

    public IMesh CombinedMesh { get; }

    public string SubMeshes { get; }

    public static void Record(IMesh separatedMesh, SeparatedMeshOrigin origin)
    {
        _origins.Add(separatedMesh, origin);
    }

    public static bool TryGet(IMesh mesh, [NotNullWhen(true)] out SeparatedMeshOrigin? origin)
    {
        return _origins.TryGetValue(mesh, out origin);
    }
}
