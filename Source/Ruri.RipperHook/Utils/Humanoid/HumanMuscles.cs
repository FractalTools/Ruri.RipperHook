namespace Ruri.RipperHook.Humanoid;

/// <summary>The source game's humanoid body muscles: their names in DoF order (UnityPlayer.dll RVA 0x1ca29e8) and mecanim::Bone2DoF, per human bone the muscle of DoF 2, 1 and 0 (UnityPlayer.dll RVA 0x1b84980), which mecanim::human::MuscleFromBone reads as Bone2DoF[bone][2 - dof].</summary>
public static class HumanMuscles
{
    public const int DofsPerBone = 3;

    public static readonly string[] Names =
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

    public static readonly int[] BoneDofs =
    [
        -1, -1, -1,
        21, 22, 23,
        32, 33, 34,
        24, -1, 25,
        35, -1, 36,
        26, 27, 28,
        37, 38, 39,
        0, 1, 2,
        3, 4, 5,
        6, 7, 8,
        9, 10, 11,
        12, 13, 14,
        43, 44, -1,
        52, 53, -1,
        45, 46, 47,
        54, 55, 56,
        48, -1, 49,
        57, -1, 58,
        50, 51, -1,
        59, 60, -1,
        29, 30, 31,
        40, 41, 42,
        15, 16, -1,
        17, 18, -1,
        19, 20, -1,
    ];
}
