using System.Numerics;
using Ruri.RipperHook.Animation;

namespace Ruri.RipperHook.Humanoid;

/// <summary>The source game's mecanim::human::HumanPoseMirror (UnityPlayer.dll RVA 0x14db5c4, UnitySource mecanim::human::HumanPoseMirror) as a renaming of clip channels: every mirrored value is one source value times plus or minus one, read by emulating that function.
/// The muscle order is HumanMuscles.Current; goal rotations are the mirrored rotation times a half turn, about y for the feet and about z for the hands.</summary>
public static class HumanPoseMirror
{
    private const int CenterMuscles = 21;
    private const int ArmMuscles = 9;
    private static readonly int[] NegatedCenterMuscles = [1, 2, 4, 5, 7, 8, 10, 11, 13, 14, 16, 18, 20];

    private static (HumanMuscles Layout, Dictionary<string, (string Target, float Sign)> Targets) _targets;

    private static Dictionary<string, (string Target, float Sign)> Targets => _targets.Layout == HumanMuscles.Current ? _targets.Targets : (_targets = (HumanMuscles.Current, Build(HumanMuscles.Current))).Targets;

    /// <summary>Renames the sampled columns of a clip to their mirrored channels and flips their signs, after the loop blend, as mecanim::animation::EvaluateHumanPose mirrors the pose after HumanPoseAdd.</summary>
    public static void Apply(List<(string Attribute, HermiteCurve Curve)> channels, float[] values, int columnCount, int frameCount)
    {
        for (int column = 0; column < columnCount; column++)
        {
            if (!Targets.TryGetValue(channels[column].Attribute, out (string Target, float Sign) target))
            {
                continue;
            }
            channels[column] = (target.Target, channels[column].Curve);
            if (target.Sign > 0f)
            {
                continue;
            }
            for (int frame = 0; frame < frameCount; frame++)
            {
                values[frame * columnCount + column] = -values[frame * columnCount + column];
            }
        }
    }

    /// <summary>The root reference mirrored as mecanim::animation::EvaluateRootMotion mirrors the clip's start and stop transforms: position x negated, rotation y and z negated.</summary>
    public static RootReference Apply(RootReference reference)
    {
        return reference with
        {
            StartT = new Vector3(-reference.StartT.X, reference.StartT.Y, reference.StartT.Z),
            StartQ = new Quaternion(reference.StartQ.X, -reference.StartQ.Y, -reference.StartQ.Z, reference.StartQ.W),
        };
    }

    private static Dictionary<string, (string, float)> Build(HumanMuscles layout)
    {
        int legMuscles = (layout.Names.Length - CenterMuscles - 2 * ArmMuscles) / 2;
        Dictionary<string, (string, float)> targets = new(StringComparer.Ordinal);
        for (int muscle = 0; muscle < CenterMuscles; muscle++)
        {
            targets[layout.Names[muscle]] = (layout.Names[muscle], Array.IndexOf(NegatedCenterMuscles, muscle) >= 0 ? -1f : 1f);
        }
        Swap(layout, targets, CenterMuscles, CenterMuscles + legMuscles, legMuscles);
        Swap(layout, targets, CenterMuscles + 2 * legMuscles, CenterMuscles + 2 * legMuscles + ArmMuscles, ArmMuscles);
        foreach (string attribute in AvatarMuscleReferential.FingerAttributes("LeftHand"))
        {
            string right = "RightHand" + attribute["LeftHand".Length..];
            targets[attribute] = (right, 1f);
            targets[right] = (attribute, 1f);
        }
        foreach (string root in (string[])["RootT", "MotionT"])
        {
            targets[root + ".x"] = (root + ".x", -1f);
        }
        foreach (string root in (string[])["RootQ", "MotionQ"])
        {
            targets[root + ".y"] = (root + ".y", -1f);
            targets[root + ".z"] = (root + ".z", -1f);
        }
        Goal(targets, "LeftFoot", "RightFoot", [("z", "x", 1f), ("w", "y", 1f), ("x", "z", 1f), ("y", "w", 1f)]);
        Goal(targets, "LeftHand", "RightHand", [("y", "x", -1f), ("x", "y", -1f), ("w", "z", 1f), ("z", "w", 1f)]);
        return targets;
    }

    private static void Swap(HumanMuscles layout, Dictionary<string, (string, float)> targets, int left, int right, int count)
    {
        for (int offset = 0; offset < count; offset++)
        {
            targets[layout.Names[left + offset]] = (layout.Names[right + offset], 1f);
            targets[layout.Names[right + offset]] = (layout.Names[left + offset], 1f);
        }
    }

    private static void Goal(Dictionary<string, (string, float)> targets, string left, string right, (string Source, string Target, float Sign)[] rotation)
    {
        foreach ((string from, string to) in (ReadOnlySpan<(string, string)>)[(left, right), (right, left)])
        {
            targets[from + "T.x"] = (to + "T.x", -1f);
            targets[from + "T.y"] = (to + "T.y", 1f);
            targets[from + "T.z"] = (to + "T.z", 1f);
            foreach ((string source, string target, float sign) in rotation)
            {
                targets[from + "Q." + source] = (to + "Q." + target, sign);
            }
        }
    }
}
