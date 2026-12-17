using System.Numerics;
using Ruri.RipperHook.Animation;

namespace Ruri.RipperHook.Humanoid;

/// <summary>The source game's mecanim::human::HumanPoseMirror (UnityPlayer.dll RVA 0x14db5c4, UnitySource mecanim::human::HumanPoseMirror) as a renaming of clip channels: every mirrored value is one source value times plus or minus one, read by emulating that function.
/// The muscle order is the game's 61-muscle table (UnityPlayer.dll RVA 0x1ca29e8); goal rotations are the mirrored rotation times a half turn, about y for the feet and about z for the hands.</summary>
public static class HumanPoseMirror
{
    private static readonly string[] Muscles =
    [
        "Spine Front-Back", "Spine Left-Right", "Spine Twist Left-Right", "Chest Front-Back", "Chest Left-Right", "Chest Twist Left-Right",
        "UpperChest Front-Back", "UpperChest Left-Right", "UpperChest Twist Left-Right", "Neck Nod Down-Up", "Neck Tilt Left-Right", "Neck Turn Left-Right",
        "Head Nod Down-Up", "Head Tilt Left-Right", "Head Turn Left-Right", "Left Eye Down-Up", "Left Eye In-Out", "Right Eye Down-Up", "Right Eye In-Out",
        "Jaw Close", "Jaw Left-Right",
        "Left Upper Leg Front-Back", "Left Upper Leg In-Out", "Left Upper Leg Twist In-Out", "Left Lower Leg Stretch", "Left Lower Leg Twist In-Out",
        "Left Foot Up-Down", "Left Foot Twist In-Out", "Left Foot Twist Roll", "Left Toes Up-Down", "Left Toes Left-Right", "Left Toes Twist Roll",
        "Right Upper Leg Front-Back", "Right Upper Leg In-Out", "Right Upper Leg Twist In-Out", "Right Lower Leg Stretch", "Right Lower Leg Twist In-Out",
        "Right Foot Up-Down", "Right Foot Twist In-Out", "Right Foot Twist Roll", "Right Toes Up-Down", "Right Toes Left-Right", "Right Toes Twist Roll",
        "Left Shoulder Down-Up", "Left Shoulder Front-Back", "Left Arm Down-Up", "Left Arm Front-Back", "Left Arm Twist In-Out", "Left Forearm Stretch",
        "Left Forearm Twist In-Out", "Left Hand Down-Up", "Left Hand In-Out",
        "Right Shoulder Down-Up", "Right Shoulder Front-Back", "Right Arm Down-Up", "Right Arm Front-Back", "Right Arm Twist In-Out", "Right Forearm Stretch",
        "Right Forearm Twist In-Out", "Right Hand Down-Up", "Right Hand In-Out",
    ];

    private const int CenterMuscles = 21;
    private const int LegMuscles = 11;
    private const int ArmMuscles = 9;
    private static readonly int[] NegatedCenterMuscles = [1, 2, 4, 5, 7, 8, 10, 11, 13, 14, 16, 18, 20];

    private static readonly Dictionary<string, (string Target, float Sign)> Targets = Build();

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

    private static Dictionary<string, (string, float)> Build()
    {
        Dictionary<string, (string, float)> targets = new(StringComparer.Ordinal);
        for (int muscle = 0; muscle < CenterMuscles; muscle++)
        {
            targets[Muscles[muscle]] = (Muscles[muscle], Array.IndexOf(NegatedCenterMuscles, muscle) >= 0 ? -1f : 1f);
        }
        Swap(targets, CenterMuscles, CenterMuscles + LegMuscles, LegMuscles);
        Swap(targets, CenterMuscles + 2 * LegMuscles, CenterMuscles + 2 * LegMuscles + ArmMuscles, ArmMuscles);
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

    private static void Swap(Dictionary<string, (string, float)> targets, int left, int right, int count)
    {
        for (int offset = 0; offset < count; offset++)
        {
            targets[Muscles[left + offset]] = (Muscles[right + offset], 1f);
            targets[Muscles[right + offset]] = (Muscles[left + offset], 1f);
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
