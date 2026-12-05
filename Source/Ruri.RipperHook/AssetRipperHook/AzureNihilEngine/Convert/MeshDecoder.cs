using System.Numerics;
using AssetRipper.Numerics;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;

namespace Ruri.RipperHook.AzureNihilEngine;

internal static class MeshDecoder
{
    private const string VertexInterpolation = "vertex";
    private const string NoSubdivision = "none";
    private const string MaterialBindFamily = "materialBind";
    private const int MatrixSize = 16;

    public static ObjectValue? Decode(IMesh mesh, GapReport gaps, string file)
    {
        if (!MeshData.TryMakeFromMesh(mesh, out MeshData data) || data.Vertices.Length == 0)
        {
            gaps.Add(GapCategories.UnreadableFile, $"mesh {mesh.Name.String} has no readable vertices", file);
            return null;
        }
        ObjectValue result = new();
        result.Add("extent", Extent(data.Vertices));
        result.Add("points", Mirrored(data.Vertices));
        if (data.HasNormals)
        {
            result.Add("normals", Mirrored(data.Normals));
        }
        if (data.HasTangents)
        {
            gaps.Add(GapCategories.UnsupportedLayout, "mesh: vertex tangents have no UsdGeom attribute and are regenerated from st and normals on import", file);
        }
        result.Add("subdivisionScheme", ScalarValue.FromText(NoSubdivision));
        AddFaces(result, data, gaps, file);
        AddColors(result, data);
        AddTextureCoordinates(result, data);
        AddSkin(result, mesh, data);
        AddBlendShapes(result, mesh, gaps, file);
        return result;
    }

    private static ArrayValue Extent(Vector3[] vertices)
    {
        Vector3 minimum = new(float.MaxValue);
        Vector3 maximum = new(float.MinValue);
        foreach (Vector3 vertex in vertices)
        {
            minimum = Vector3.Min(minimum, vertex);
            maximum = Vector3.Max(maximum, vertex);
        }
        ArrayValue range = new();
        range.Items.Add(EngineValues.Vector3(-maximum.X, minimum.Y, minimum.Z));
        range.Items.Add(EngineValues.Vector3(-minimum.X, maximum.Y, maximum.Z));
        return range;
    }

    private static ArrayValue Mirrored(Vector3[] vectors)
    {
        ArrayValue array = new();
        foreach (Vector3 vector in vectors)
        {
            array.Items.Add(EngineValues.Vector3(-vector.X, vector.Y, vector.Z));
        }
        return array;
    }

    private static void AddFaces(ObjectValue result, MeshData data, GapReport gaps, string file)
    {
        List<int> counts = new();
        List<int> corners = new();
        List<int[]> subsets = new();
        foreach (SubMeshData subMesh in data.SubMeshes)
        {
            int cornerCount = subMesh.Topology switch
            {
                MeshTopology.Triangles => 3,
                MeshTopology.Quads => 4,
                _ => 0,
            };
            if (cornerCount == 0 || subMesh.IndexCount % cornerCount != 0)
            {
                gaps.Add(GapCategories.UnsupportedLayout, $"mesh: sub-mesh topology {subMesh.Topology} with {subMesh.IndexCount} indices has no UsdGeomMesh faces", file);
                subsets.Add([]);
                continue;
            }
            int firstFace = counts.Count;
            int faceCount = subMesh.IndexCount / cornerCount;
            for (int face = 0; face < faceCount; face++)
            {
                counts.Add(cornerCount);
                for (int corner = 0; corner < cornerCount; corner++)
                {
                    long index = data.ProcessedIndexBuffer[subMesh.FirstIndex + face * cornerCount + corner] + (long)subMesh.BaseVertex;
                    if ((ulong)index >= (ulong)data.Vertices.Length)
                    {
                        throw new InvalidDataException($"{file}: vertex index {index} is outside the {data.Vertices.Length} vertices");
                    }
                    corners.Add((int)index);
                }
            }
            subsets.Add([.. Enumerable.Range(firstFace, faceCount)]);
        }
        result.Add("faceVertexCounts", EngineValues.Integers(counts));
        result.Add("faceVertexIndices", EngineValues.Integers(corners));
        if (subsets.Count <= 1)
        {
            return;
        }
        ArrayValue array = new();
        foreach (int[] faces in subsets)
        {
            ObjectValue subset = new();
            subset.Add("indices", EngineValues.Integers(faces));
            subset.Add("familyName", ScalarValue.FromText(MaterialBindFamily));
            array.Items.Add(subset);
        }
        result.Add("subsets", array);
    }

    private static void AddColors(ObjectValue result, MeshData data)
    {
        if (!data.HasColors)
        {
            return;
        }
        ArrayValue color = new();
        ArrayValue opacity = new();
        foreach (ColorFloat value in data.Colors)
        {
            color.Items.Add(EngineValues.Vector3(value.R, value.G, value.B));
            opacity.Items.Add(ScalarValue.FromSingle(value.A));
        }
        result.Add("displayColor", EngineValues.Primvar(color, VertexInterpolation));
        result.Add("displayOpacity", EngineValues.Primvar(opacity, VertexInterpolation));
    }

    private static void AddTextureCoordinates(ObjectValue result, MeshData data)
    {
        Vector2[]?[] sets = [data.UV0, data.UV1, data.UV2, data.UV3, data.UV4, data.UV5, data.UV6, data.UV7];
        for (int set = 0; set < sets.Length; set++)
        {
            if (sets[set] is not { } coordinates || coordinates.Length != data.Vertices.Length)
            {
                continue;
            }
            ArrayValue values = new();
            foreach (Vector2 coordinate in coordinates)
            {
                values.Items.Add(EngineValues.Vector2(coordinate.X, coordinate.Y));
            }
            result.Add(set == 0 ? "st" : "st" + set, EngineValues.Primvar(values, VertexInterpolation));
        }
    }

    private static void AddSkin(ObjectValue result, IMesh mesh, MeshData data)
    {
        if (mesh.Has_BoneNameHashes() && mesh.BoneNameHashes.Count > 0)
        {
            ArrayValue hashes = new();
            foreach (uint hash in mesh.BoneNameHashes)
            {
                hashes.Items.Add(ScalarValue.FromInteger(hash));
            }
            result.Add("boneNameHashes", hashes);
        }
        if (mesh.Has_RootBoneNameHash() && mesh.RootBoneNameHash != 0)
        {
            result.Add("rootBoneNameHash", ScalarValue.FromInteger(mesh.RootBoneNameHash));
        }
        if (mesh.BindPose.Count > 0)
        {
            ArrayValue transforms = new();
            foreach (var matrix in mesh.BindPose)
            {
                double[] bindPose =
                [
                    matrix.E00, matrix.E01, matrix.E02, matrix.E03,
                    matrix.E10, matrix.E11, matrix.E12, matrix.E13,
                    matrix.E20, matrix.E21, matrix.E22, matrix.E23,
                    matrix.E30, matrix.E31, matrix.E32, matrix.E33,
                ];
                transforms.Items.Add(UsdMatrices.ToValue(UsdMatrices.ReflectX(UsdMatrices.Transpose(UsdMatrices.Invert(bindPose)))));
            }
            result.Add("bindTransforms", transforms);
        }
        if (!data.HasSkin)
        {
            return;
        }
        List<float> weights = new(data.Skin!.Length * BoneWeight4.Count);
        List<int> indices = new(data.Skin.Length * BoneWeight4.Count);
        foreach (BoneWeight4 skin in data.Skin)
        {
            for (int influence = 0; influence < BoneWeight4.Count; influence++)
            {
                weights.Add(skin.Weights[influence]);
                indices.Add(skin.Indices[influence]);
            }
        }
        result.Add("jointWeights", EngineValues.Primvar(EngineValues.Singles(weights), VertexInterpolation, BoneWeight4.Count));
        result.Add("jointIndices", EngineValues.Primvar(EngineValues.Integers(indices), VertexInterpolation, BoneWeight4.Count));
    }

    private static void AddBlendShapes(ObjectValue result, IMesh mesh, GapReport gaps, string file)
    {
        if (!mesh.Has_Shapes() || mesh.Shapes.Channels.Count == 0)
        {
            return;
        }
        var vertices = mesh.Shapes.Vertices;
        var frames = mesh.Shapes.Shapes;
        var fullWeights = mesh.Shapes.FullWeights;
        ArrayValue shapes = new();
        foreach (var channel in mesh.Shapes.Channels)
        {
            for (int frameIndex = channel.FrameIndex; frameIndex < channel.FrameIndex + channel.FrameCount; frameIndex++)
            {
                if ((uint)frameIndex >= (uint)frames.Count || (uint)frameIndex >= (uint)fullWeights.Count)
                {
                    throw new InvalidDataException($"{file}: blend shape frame {frameIndex} of {channel.Name_R.String} is outside the shape and weight tables");
                }
                var frame = frames[frameIndex];
                if (frame.HasTangents)
                {
                    gaps.Add(GapCategories.UnsupportedLayout, "mesh: blend shape tangent deltas have no usdSkel BlendShape attribute", file);
                }
                ArrayValue offsets = new();
                ArrayValue normalOffsets = new();
                ArrayValue pointIndices = new();
                for (long vertexIndex = frame.FirstVertex; vertexIndex < frame.FirstVertex + frame.VertexCount; vertexIndex++)
                {
                    var vertex = vertices[(int)vertexIndex];
                    pointIndices.Items.Add(ScalarValue.FromInteger(vertex.Index));
                    offsets.Items.Add(EngineValues.Vector3(-vertex.Vertex.X, vertex.Vertex.Y, vertex.Vertex.Z));
                    if (frame.HasNormals)
                    {
                        normalOffsets.Items.Add(EngineValues.Vector3(-vertex.Normal.X, vertex.Normal.Y, vertex.Normal.Z));
                    }
                }
                ObjectValue shape = new();
                shape.Add("sourceName", ScalarValue.FromText(channel.Name_R.String));
                shape.Add("frameWeight", ScalarValue.FromSingle(fullWeights[frameIndex]));
                shape.Add("offsets", offsets);
                if (frame.HasNormals)
                {
                    shape.Add("normalOffsets", normalOffsets);
                }
                shape.Add("pointIndices", pointIndices);
                shapes.Items.Add(shape);
            }
        }
        result.Add("blendShapes", shapes);
    }
}
