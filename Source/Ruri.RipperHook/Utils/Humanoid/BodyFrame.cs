using System.Numerics;

namespace Ruri.RipperHook.Humanoid;

/// <summary>One frame of the body: the hips' local pose, the root's motion, and the root transform seen from that motion in animator space.</summary>
public readonly record struct BodyFrame(Vector3 Position, Quaternion Rotation, (Vector3 Position, Quaternion Rotation) Motion, Vector3 RootPosition, Quaternion RootRotation);
