using System.Numerics;
using System.Reflection;
using AssetRipper.Import.Logging;
using CUE4Parse.UE4.Assets.Exports.Animation;
using CUE4Parse.UE4.Assets.Exports.Animation.ACL;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Objects.Engine;
using CUE4Parse.UE4.Objects.Engine.Animation;
using CUE4Parse.Utils;
using CUE4Parse_Conversion.Animations;
using CUE4Parse_Conversion.Writers.ActorX.Structs.Animations;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using Ruri.ACL;
using Ruri.Hook.Attributes;

namespace Ruri.FModelHook.BlenderBridge;

/// <summary>
/// Pure-managed fallback for CUE4Parse's ACL bone and curve decompression via <see cref="Ruri.ACL"/>
/// whenever the optional native <c>CUE4Parse-Natives</c> library is not present.
///
/// CUE4Parse calls <c>AnimCurveCompressionCodec_ACL.ConvertCurves</c> during
/// <c>UAnimSequence.Deserialize</c> and <c>AnimConverter.ConvertSequence</c> during
/// <c>USkeleton.ConvertAnims</c>; both P/Invoke <c>CUE4Parse-Natives</c>. Routing through
/// <see cref="Ruri.ACL"/> when <see cref="CUE4ParseNatives.IsInitialized"/> is false keeps the
/// entire Unreal animation pipeline (including additive sequence conversion and curves) working
/// without requiring a CMake/C++ build, while preserving the native path when available.
/// </summary>
public static class UnrealAclHooks
{
    [RetargetMethodFunc(typeof(AnimCurveCompressionCodec_ACL), nameof(AnimCurveCompressionCodec_ACL.ConvertCurves),
        typeof(FSmartName[]), typeof(byte[]))]
    public static bool PatchConvertCurves(ILContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        MethodReference tryManaged = context.Import(
            typeof(UnrealAclHooks).GetMethod(nameof(TryManagedConvertCurves),
                BindingFlags.NonPublic | BindingFlags.Static)!);

        ILCursor cursor = new(context);
        cursor.Goto(0, MoveType.Before);

        ILLabel continueOriginal = cursor.DefineLabel();
        cursor.Emit(OpCodes.Ldarg_1); // names
        cursor.Emit(OpCodes.Ldarg_2); // data
        cursor.Emit(OpCodes.Call, tryManaged);
        cursor.Emit(OpCodes.Dup);
        cursor.Emit(OpCodes.Brfalse_S, continueOriginal);
        cursor.Emit(OpCodes.Ret);
        cursor.MarkLabel(continueOriginal);
        cursor.Emit(OpCodes.Pop);
        return true;
    }

    [RetargetMethodFunc(typeof(AnimConverter), "ConvertSequence", typeof(UAnimSequence), typeof(USkeleton))]
    public static bool PatchConvertSequence(ILContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        MethodReference tryManaged = context.Import(
            typeof(UnrealAclHooks).GetMethod(nameof(TryManagedConvertAclSequence),
                BindingFlags.NonPublic | BindingFlags.Static)!);

        ILCursor cursor = new(context);
        cursor.Goto(0, MoveType.Before);

        ILLabel continueOriginal = cursor.DefineLabel();
        cursor.Emit(OpCodes.Ldarg_0); // animSequence
        cursor.Emit(OpCodes.Ldarg_1); // skeleton
        cursor.Emit(OpCodes.Call, tryManaged);
        cursor.Emit(OpCodes.Dup);
        cursor.Emit(OpCodes.Brfalse_S, continueOriginal);
        cursor.Emit(OpCodes.Ret);
        cursor.MarkLabel(continueOriginal);
        cursor.Emit(OpCodes.Pop);
        return true;
    }

    private static CAnimSequence? TryManagedConvertAclSequence(UAnimSequence animSequence, USkeleton skeleton)
    {
        if (CUE4ParseNatives.IsInitialized)
        {
            return null;
        }
        if (animSequence.RawAnimationData is { Length: > 0 }
            || animSequence.CompressedDataStructure is not FACLCompressedAnimData aclData
            || aclData.CompressedByteStream is not { Length: > 0 } compressedBytes)
        {
            return null;
        }

        AclDecompressor decompressor = new(compressedBytes);
        if (!decompressor.IsValid)
        {
            return null;
        }

        int numSamples = (int)decompressor.NumSamples;
        int numTracks = (int)decompressor.NumTracks;
        float sampleRate = decompressor.SampleRate;
        if (numSamples <= 0 || numTracks <= 0 || sampleRate <= 0f)
        {
            return null;
        }

        CAnimSequence animSeq = new(animSequence, skeleton);
        int numBones = skeleton.BoneCount;
        bool isAdditive = animSequence.IsValidAdditive();
        bool useBindPose = !isAdditive && decompressor.DefaultScale != 0f;

        FTransform[] refPoses = animSeq.RetargetBasePose ?? skeleton.ReferenceSkeleton.FinalRefBonePose;
        FTrackToSkeletonMap[] trackMap = animSequence.GetTrackMap();

        AclTransform[]? defaultPoses = null;
        if (useBindPose)
        {
            defaultPoses = new AclTransform[numTracks];
            for (int t = 0; t < numTracks; t++)
            {
                int boneIdx = t < trackMap.Length ? trackMap[t].BoneTreeIndex : -1;
                if (boneIdx >= 0 && boneIdx < refPoses.Length)
                {
                    FTransform rf = refPoses[boneIdx];
                    defaultPoses[t] = new AclTransform
                    {
                        Rotation = new Quaternion(rf.Rotation.X, rf.Rotation.Y, rf.Rotation.Z, rf.Rotation.W),
                        Translation = new Vector3(rf.Translation.X, rf.Translation.Y, rf.Translation.Z),
                        Scale = new Vector3(rf.Scale3D.X, rf.Scale3D.Y, rf.Scale3D.Z),
                    };
                }
                else
                {
                    defaultPoses[t] = new AclTransform
                    {
                        Rotation = Quaternion.Identity,
                        Translation = Vector3.Zero,
                        Scale = Vector3.One,
                    };
                }
            }
        }
        else if (isAdditive)
        {
            // Additive clips use zero scale delta by default (matches ACL tracks.SetDefaultScale(0))
            defaultPoses = new AclTransform[numTracks];
            for (int t = 0; t < numTracks; t++)
            {
                defaultPoses[t] = new AclTransform
                {
                    Rotation = Quaternion.Identity,
                    Translation = Vector3.Zero,
                    Scale = Vector3.Zero,
                };
            }
        }

        bool wraps = decompressor.WrapOptimized && numSamples > 0;
        int numKeys = wraps ? numSamples + 1 : numSamples;
        float duration = decompressor.Duration;

        // Pre-map boneIndex -> trackIndex (guarded against out-of-range track indices)
        int[] boneToTrack = new int[numBones];
        for (int b = 0; b < numBones; b++)
        {
            int ti = animSequence.FindTrackForBoneIndex(b);
            boneToTrack[b] = (ti >= 0 && ti < numTracks) ? ti : -1;
        }

        for (int b = 0; b < numBones; b++)
        {
            CAnimTrack track = new();
            if (boneToTrack[b] >= 0)
            {
                track.KeyPos = new FVector[numKeys];
                track.KeyQuat = new FQuat[numKeys];
                track.KeyScale = new FVector[numKeys];
            }
            animSeq.Tracks.Add(track);
        }

        AclTransform[] frameTransforms = new AclTransform[numTracks];
        for (int sampleIndex = 0; sampleIndex < numSamples; sampleIndex++)
        {
            float sampleTime = MathF.Min(sampleIndex / sampleRate, duration);
            if (!decompressor.Sample(sampleTime, frameTransforms, defaultPoses))
            {
                continue;
            }
            for (int b = 0; b < numBones; b++)
            {
                int ti = boneToTrack[b];
                if (ti < 0)
                {
                    continue;
                }
                AclTransform tr = frameTransforms[ti];
                CAnimTrack track = animSeq.Tracks[b];
                track.KeyPos[sampleIndex] = new FVector(tr.Translation.X, tr.Translation.Y, tr.Translation.Z);
                track.KeyQuat[sampleIndex] = new FQuat(tr.Rotation.X, tr.Rotation.Y, tr.Rotation.Z, tr.Rotation.W);
                track.KeyScale[sampleIndex] = new FVector(tr.Scale.X, tr.Scale.Y, tr.Scale.Z);
            }
        }

        if (wraps)
        {
            for (int b = 0; b < numBones; b++)
            {
                if (boneToTrack[b] < 0)
                {
                    continue;
                }
                CAnimTrack track = animSeq.Tracks[b];
                track.KeyPos[numSamples] = track.KeyPos[0];
                track.KeyQuat[numSamples] = track.KeyQuat[0];
                track.KeyScale[numSamples] = track.KeyScale[0];
            }
        }

        if (isAdditive)
        {
            animSeq = animSeq.ConvertAdditive(animSequence.RefPoseSeq?.Load<UAnimSequence>(), skeleton);
        }
        return animSeq;
    }

    private static FFloatCurve[]? TryManagedConvertCurves(FSmartName[] names, byte[] data)
    {
        if (CUE4ParseNatives.IsInitialized)
        {
            return null;
        }
        if (names.Length == 0 || data.Length == 0)
        {
            return [];
        }

        AclFloatDecompressor decompressor = new(data);
        if (!decompressor.IsValid)
        {
            return null;
        }

        int numSamples = (int)decompressor.NumSamples;
        int numTracks = (int)decompressor.NumTracks;
        float sampleRate = decompressor.SampleRate;
        if (numSamples <= 0 || numTracks <= 0 || sampleRate <= 0f)
        {
            return [];
        }

        int curveCount = Math.Min(numTracks, names.Length);
        float[] floatKeys = new float[curveCount * numSamples];
        float[] frameValues = new float[numTracks];
        float duration = decompressor.Duration;

        for (int sampleIndex = 0; sampleIndex < numSamples; sampleIndex++)
        {
            float sampleTime = MathF.Min(sampleIndex / sampleRate, duration);
            if (!decompressor.Sample(sampleTime, frameValues))
            {
                Logger.Warning(LogCategory.Import,
                    $"[Unreal][ACL] Float sampling failed at sample {sampleIndex}/{numSamples} "
                    + $"(time={sampleTime}, tracks={numTracks}). Discarding incomplete curves.");
                return [];
            }
            for (int curveIndex = 0; curveIndex < curveCount; curveIndex++)
            {
                floatKeys[curveIndex * numSamples + sampleIndex] = frameValues[curveIndex];
            }
        }

        return UAnimCurveCompressionCodec_UniformIndexable.ExtractUniformFloatCurves(
            names, curveCount, floatKeys, numSamples, sampleRate);
    }
}
