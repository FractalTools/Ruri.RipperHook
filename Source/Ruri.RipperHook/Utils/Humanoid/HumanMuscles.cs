using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip.Bones;

namespace Ruri.RipperHook.Humanoid;

/// <summary>A humanoid body muscle layout: the muscle names in DoF order and mecanim::Bone2DoF, per human bone the muscle of DoF 2, 1 and 0, which mecanim::human::MuscleFromBone reads as Bone2DoF[bone][2 - dof] (UnitySource :6860583); a game hook whose player changed the layout sets Current to its own.</summary>
public sealed class HumanMuscles
{
    public const int DofsPerBone = 3;

    public required string[] Names { get; init; }

    public required int[] BoneDofs { get; init; }

    /// <summary>Unity's layout: the MuscleType names and the bone DoFs the solver has always given them.</summary>
    public static readonly HumanMuscles Unity = new()
    {
        Names = [.. Enumerable.Range(0, (int)MuscleType.Last).Select(static muscle => ((MuscleType)muscle).ToAttributeString())],
        BoneDofs =
        [
            -1, -1, -1,
            21, 22, 23,
            29, 30, 31,
            24, -1, 25,
            32, -1, 33,
            26, 27, -1,
            34, 35, -1,
            0, 1, 2,
            3, 4, 5,
            6, 7, 8,
            9, 10, 11,
            12, 13, 14,
            37, 38, -1,
            46, 47, -1,
            39, 40, 41,
            48, 49, 50,
            42, -1, 43,
            51, -1, 52,
            44, 45, -1,
            53, 54, -1,
            28, -1, -1,
            36, -1, -1,
            15, 16, -1,
            17, 18, -1,
            19, 20, -1,
        ],
    };

    public static HumanMuscles Current { get; set; } = Unity;

    public string AttributeOf(HumanoidMuscleType index)
    {
        int muscle = index - HumanoidMuscleType.Muscles;
        return muscle < 0 ? index.ToAttributeString()
            : muscle < Names.Length ? Names[muscle]
            : (index - Names.Length + (int)MuscleType.Last).ToAttributeString();
    }
}
