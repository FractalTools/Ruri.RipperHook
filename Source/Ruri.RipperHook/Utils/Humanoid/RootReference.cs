using System.Numerics;

namespace Ruri.RipperHook.Humanoid;

/// <summary>What a humanoid clip measures its root transform against (mecanim::animation::ClipMuscleConstant): the root transform at the clip's start,
/// the Keep Original flags that move the start onto the origin and the Level offset in height.</summary>
public readonly record struct RootReference(Vector3 StartT, Quaternion StartQ, bool KeepPositionXz, bool KeepPositionY, bool KeepOrientation, float Level)
{
    public static RootReference Origin { get; } = new(Vector3.Zero, Quaternion.Identity, true, true, true, 0f);
}
