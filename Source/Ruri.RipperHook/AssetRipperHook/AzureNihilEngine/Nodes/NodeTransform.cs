using System.Numerics;
using AssetRipper.SourceGenerated.Classes.ClassID_4;

namespace Ruri.RipperHook.AzureNihilEngine;

internal readonly record struct NodePose(Vector3 Position, Quaternion Rotation, float Scale, Matrix4x4? PostTransform);

internal static class NodeTransform
{
    private const double Tolerance = 1.0e-5;

    public static NodePose Of(ITransform transform)
    {
        Vector3 position = new(transform.LocalPosition_C4.X, transform.LocalPosition_C4.Y, transform.LocalPosition_C4.Z);
        Quaternion rotation = Quaternion.Normalize(new Quaternion(transform.LocalRotation_C4.X, transform.LocalRotation_C4.Y, transform.LocalRotation_C4.Z, transform.LocalRotation_C4.W));
        double scaleX = transform.LocalScale_C4.X;
        double scaleY = transform.LocalScale_C4.Y;
        double scaleZ = transform.LocalScale_C4.Z;
        if (scaleX > 0.0 && Math.Abs(scaleY - scaleX) <= Tolerance * scaleX && Math.Abs(scaleZ - scaleX) <= Tolerance * scaleX)
        {
            return new NodePose(position, rotation, (float)scaleX, null);
        }
        Matrix4x4 basis = Matrix4x4.CreateScale(new Vector3((float)scaleX, (float)scaleY, (float)scaleZ)) * Matrix4x4.CreateFromQuaternion(rotation);
        Vector3 row0 = new(basis.M11, basis.M12, basis.M13);
        Vector3 row1 = new(basis.M21, basis.M22, basis.M23);
        Vector3 row2 = new(basis.M31, basis.M32, basis.M33);
        float scale = row0.Length();
        bool orthogonal = scale > 0f
            && Math.Abs(row1.Length() - scale) <= Tolerance * scale
            && Math.Abs(row2.Length() - scale) <= Tolerance * scale
            && Math.Abs(Vector3.Dot(row0, row1)) <= Tolerance * scale * scale
            && Math.Abs(Vector3.Dot(row0, row2)) <= Tolerance * scale * scale
            && Math.Abs(Vector3.Dot(row1, row2)) <= Tolerance * scale * scale;
        if (orthogonal && Vector3.Dot(Vector3.Cross(row0, row1), row2) > 0f)
        {
            Matrix4x4 unit = new(row0.X / scale, row0.Y / scale, row0.Z / scale, 0f, row1.X / scale, row1.Y / scale, row1.Z / scale, 0f, row2.X / scale, row2.Y / scale, row2.Z / scale, 0f, 0f, 0f, 0f, 1f);
            return new NodePose(position, Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(unit)), scale, null);
        }
        Matrix4x4 post = new(row0.X, row0.Y, row0.Z, 0f, row1.X, row1.Y, row1.Z, 0f, row2.X, row2.Y, row2.Z, 0f, 0f, 0f, 0f, 1f);
        return new NodePose(position, Quaternion.Identity, 1f, post);
    }
}
