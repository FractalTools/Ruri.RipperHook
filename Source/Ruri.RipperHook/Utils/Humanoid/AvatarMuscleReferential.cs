using System.Numerics;
using AssetRipper.SourceGenerated.Classes.ClassID_90;
using AssetRipper.SourceGenerated.Extensions.Enums.AnimationClip.Bones;

namespace Ruri.RipperHook.Humanoid;

public sealed class AvatarMuscleReferential
{
    private const int BodySlots = 25;
    private const int FingerSlotsPerHand = 15;
    private const int LeftFingerBase = BodySlots;
    private const int RightFingerBase = BodySlots + FingerSlotsPerHand;
    private const int TotalSlots = BodySlots + 2 * FingerSlotsPerHand;

    private static readonly (int Bone, int Axis)[] FingerDofs = [(0, 2), (0, 1), (1, 2), (2, 2)];

    private static readonly Dictionary<string, (int Slot, int Axis)> MuscleDofTable = BuildMuscleDofTable();

    private static readonly (BoneType Parent, BoneType Child, Func<AvatarMuscleReferential, float> Factor)[] TwistSolvePairs =
    {
        (BoneType.LeftLowerArm, BoneType.LeftHand, r => r._foreArmTwist),
        (BoneType.LeftUpperArm, BoneType.LeftLowerArm, r => r._armTwist),
        (BoneType.RightLowerArm, BoneType.RightHand, r => r._foreArmTwist),
        (BoneType.RightUpperArm, BoneType.RightLowerArm, r => r._armTwist),
        (BoneType.LeftLowerLeg, BoneType.LeftFoot, r => r._legTwist),
        (BoneType.LeftUpperLeg, BoneType.LeftLowerLeg, r => r._upperLegTwist),
        (BoneType.RightLowerLeg, BoneType.RightFoot, r => r._legTwist),
        (BoneType.RightUpperLeg, BoneType.RightLowerLeg, r => r._upperLegTwist),
    };

    private readonly MuscleBone?[] _bones = new MuscleBone?[TotalSlots];
    private readonly List<MuscleBone> _drivenBones = new();

    private float[] _humanBoneMass = Array.Empty<float>();
    private Quaternion _qRest = Quaternion.Identity;
    private float _humanScale = 1f;
    private (Vector3 T, Quaternion Q, Vector3 S) _rootParent = (Vector3.Zero, Quaternion.Identity, Vector3.One);
    private int[] _nodeParent = Array.Empty<int>();
    private Vector3[] _nodeRestT = Array.Empty<Vector3>();
    private Quaternion[] _nodeRestQ = Array.Empty<Quaternion>();

    private int[] _nodeToSlot = Array.Empty<int>();

    private Vector3[] _fkPos = Array.Empty<Vector3>();
    private Quaternion[] _fkRot = Array.Empty<Quaternion>();
    private bool[] _fkDone = Array.Empty<bool>();
    private readonly Quaternion[] _frameQuats = new Quaternion[TotalSlots];
    private readonly bool[] _frameDriven = new bool[TotalSlots];

    private float _armTwist = 0.5f;
    private float _foreArmTwist = 0.5f;
    private float _upperLegTwist = 0.5f;
    private float _legTwist = 0.5f;

    public MuscleBone? Hips { get; private init; }

    public IReadOnlyList<MuscleBone> DrivenBones => _drivenBones;

    private AvatarMuscleReferential(MuscleBone? hips) => Hips = hips;

    public static bool IsMuscleAttribute(string attribute) => MuscleDofTable.ContainsKey(attribute);

    public static bool IsRootAttribute(string attribute)
    {
        int dot = attribute.IndexOf('.');
        ReadOnlySpan<char> head = dot < 0 ? attribute : attribute.AsSpan(0, dot);
        return head is "RootT" or "RootQ" or "MotionT" or "MotionQ";
    }

    /// <summary>Unity's AvatarIKGoal order; mecanim::human::HumanGetGoalXform offsets only the first two, the feet, to the sole.</summary>
    public static readonly BoneType[] GoalBones = [BoneType.LeftFoot, BoneType.RightFoot, BoneType.LeftHand, BoneType.RightHand];

    /// <summary>The target bones that carry the goals in animator space, named and rooted as UE's mannequin pins them (IKRigAutoCharacterizer.cpp:518-524).</summary>
    public static readonly string[] GoalJoints = ["ik_foot_root/ik_foot_l", "ik_foot_root/ik_foot_r", "ik_hand_root/ik_hand_l", "ik_hand_root/ik_hand_r"];

    public static bool IsGoalAttribute(string attribute)
    {
        int dot = attribute.IndexOf('.');
        ReadOnlySpan<char> head = dot < 0 ? attribute : attribute.AsSpan(0, dot);
        return head is "LeftFootT" or "LeftFootQ" or "RightFootT" or "RightFootQ" or "LeftHandT" or "LeftHandQ" or "RightHandT" or "RightHandQ";
    }

    public static AvatarMuscleReferential? TryCreate(IAvatar avatar) =>
        TryCreate(AvatarRigInput.FromAvatar(avatar));

    public static AvatarMuscleReferential? TryCreate(AvatarRigInput input)
    {
        int nodeCount = input.NodeParent.Length;
        if (nodeCount == 0 || input.HumanBoneIndex.Length == 0)
        {
            return null;
        }

        MuscleBone?[] bones = new MuscleBone?[TotalSlots];
        List<MuscleBone> driven = new();

        for (int slot = 0; slot < BodySlots && slot < input.HumanBoneIndex.Length; slot++)
        {
            AddBone(bones, driven, input, slot, input.HumanBoneIndex[slot]);
        }
        AddHandBones(bones, driven, input, input.LeftHandBoneIndex, LeftFingerBase);
        AddHandBones(bones, driven, input, input.RightHandBoneIndex, RightFingerBase);

        if (driven.Count == 0)
        {
            return null;
        }

        foreach ((string muscle, (int slot, int axis)) in MuscleDofTable)
        {
            bones[slot]?.SetDofMuscle(axis, muscle);
        }

        MuscleBone? hips = bones[(int)BoneType.Hips];
        if (hips is not null)
        {
            hips.IsHips = true;
        }

        AvatarMuscleReferential referential = new(hips);
        bones.CopyTo(referential._bones, 0);
        referential._drivenBones.AddRange(driven);

        referential._humanBoneMass = input.HumanBoneMass;
        referential._qRest = input.RootRestQ;
        referential._humanScale = input.HumanScale;
        referential._rootParent = input.RootParent;
        referential._armTwist = input.ArmTwist;
        referential._foreArmTwist = input.ForeArmTwist;
        referential._upperLegTwist = input.UpperLegTwist;
        referential._legTwist = input.LegTwist;

        referential._nodeParent = input.NodeParent;
        referential._nodeRestT = new Vector3[nodeCount];
        referential._nodeRestQ = new Quaternion[nodeCount];
        referential._nodeToSlot = new int[nodeCount];
        Array.Fill(referential._nodeToSlot, -1);
        for (int slot = 0; slot < BodySlots; slot++)
        {
            if (bones[slot] is { } bodyBone && (uint)bodyBone.NodeIndex < (uint)nodeCount)
            {
                referential._nodeToSlot[bodyBone.NodeIndex] = slot;
            }
        }
        referential._fkPos = new Vector3[nodeCount];
        referential._fkRot = new Quaternion[nodeCount];
        referential._fkDone = new bool[nodeCount];
        for (int i = 0; i < nodeCount; i++)
        {
            if (i < input.SkeletonPose.Length)
            {
                referential._nodeRestT[i] = input.SkeletonPose[i].T;
                referential._nodeRestQ[i] = input.SkeletonPose[i].Q;
            }
            else
            {
                referential._nodeRestQ[i] = Quaternion.Identity;
            }
        }

        return referential;
    }

    private static void AddHandBones(MuscleBone?[] bones, List<MuscleBone> driven, AvatarRigInput input,
        int[] handBoneIndex, int slotBase)
    {
        for (int i = 0; i < FingerSlotsPerHand && i < handBoneIndex.Length; i++)
        {
            AddBone(bones, driven, input, slotBase + i, handBoneIndex[i]);
        }
    }

    private static void AddBone(MuscleBone?[] bones, List<MuscleBone> driven, AvatarRigInput input,
        int slot, int nodeIndex)
    {
        if (nodeIndex < 0 || nodeIndex >= input.NodeParent.Length || nodeIndex >= input.NodeId.Length)
        {
            return;
        }
        if (!input.Tos.TryGetValue(input.NodeId[nodeIndex], out string? path) || path.Length == 0)
        {
            return;
        }

        int axesId = input.NodeAxesId[nodeIndex];
        AvatarRigInput.AxesRow? axes = axesId >= 0 && axesId < input.Axes.Length ? input.Axes[axesId] : null;
        if (axes is null && slot != (int)BoneType.Hips)
        {
            return;
        }

        MuscleBone bone = axes is not { } row
            ? new MuscleBone(path, nodeIndex, slot, Quaternion.Identity, Quaternion.Identity, Vector3.One, Vector3.Zero, Vector3.Zero, 0f)
            : new MuscleBone(path, nodeIndex, slot, row.PreQ, row.PostQ, row.Sgn, row.LimitMin, row.LimitMax, row.Length);
        bones[slot] = bone;
        driven.Add(bone);
    }

    public static Quaternion LocalRotation(MuscleBone bone, ReadOnlySpan<float> frame)
        => ComposeFromAngles(bone, ComputeAngles(bone, frame));

    private static (float X, float Y, float Z) ComputeAngles(MuscleBone bone, ReadOnlySpan<float> frame)
    {
        float angleX = 0f, angleY = 0f, angleZ = 0f;
        int[] channels = bone.DofChannel;
        for (int dof = 0; dof < 3; dof++)
        {
            int column = channels[dof];
            if (column < 0)
            {
                continue;
            }
            float angle = MuscleAngle(frame[column], GetComponent(bone.Sgn, dof),
                GetComponent(bone.LimitMin, dof), GetComponent(bone.LimitMax, dof));
            switch (dof)
            {
                case 0: angleX = angle; break;
                case 1: angleY = angle; break;
                default: angleZ = angle; break;
            }
        }
        return (angleX, angleY, angleZ);
    }

    private static Quaternion ComposeFromAngles(MuscleBone bone, (float X, float Y, float Z) angles)
    {
        Quaternion swingTwist = SwingTwist(angles.X, angles.Y, angles.Z);
        return bone.PreQ * swingTwist * Quaternion.Inverse(bone.PostQ);
    }

    public void BodyLocalQuats(ReadOnlySpan<float> frame, Span<Quaternion> quats, Span<bool> driven)
    {
        driven.Clear();
        for (int slot = 0; slot < TotalSlots; slot++)
        {
            if (slot == (int)BoneType.Hips || _bones[slot] is not { } bone)
            {
                continue;
            }
            quats[slot] = LocalRotation(bone, frame);
            driven[slot] = true;
        }

        foreach ((BoneType parent, BoneType child, Func<AvatarMuscleReferential, float> factorOf) in TwistSolvePairs)
        {
            if (_bones[(int)parent] is not { } parentBone || !driven[(int)parent] || !driven[(int)child])
            {
                continue;
            }
            Quaternion parentOld = quats[(int)parent];
            Quaternion childOld = quats[(int)child];
            (float x, float y, float z) = ComputeAngles(parentBone, frame);
            Quaternion parentNew = ComposeFromAngles(parentBone, (x * factorOf(this), y, z));
            Quaternion delta = Quaternion.Normalize(Quaternion.Inverse(parentOld) * parentNew);
            quats[(int)parent] = parentNew;
            quats[(int)child] = Quaternion.Normalize(Quaternion.Inverse(delta) * childOld);
        }
    }

    public static int SlotCount => TotalSlots;

    public RootChannelPlan BindClip(IReadOnlyDictionary<string, int> channelIndex)
    {
        foreach (MuscleBone bone in _drivenBones)
        {
            bone.BindDofChannels(channelIndex);
        }
        return RootChannelPlan.Bind(channelIndex);
    }

    /// <summary>The hips' pose and the root's motion of one frame, after mecanim::animation::EvaluateRootMotion: the root transform the clip
    /// states is measured against a reference (the motion), the hips' pose is the root transform seen from it. The reference of an axis follows
    /// the root unless its Bake Into Pose flag is set, then it stays at the clip's start; the Keep Original flags and the Level offset move the
    /// reference by a constant (position by the start less its own, so the start lands on the origin, plus Level in height; orientation by the
    /// start's yaw), and the orientation of the reference is the yaw of the root.</summary>
    public BodyFrame? BodyTransform(
        ReadOnlySpan<float> frame, in RootChannelPlan root, ReadOnlySpan<Quaternion> bodyQuats,
        ReadOnlySpan<bool> driven, bool bakePositionXz = true, bool bakePositionY = true,
        bool bakeOrientation = true, RootReference? reference = null)
    {
        if (!root.HasRootTranslation)
        {
            return null;
        }
        Vector3 fullT = new(RootChannelPlan.Read(frame, root.RootTx),
            RootChannelPlan.Read(frame, root.RootTy),
            RootChannelPlan.Read(frame, root.RootTz));
        Quaternion fullQ = root.RootQw < 0
            ? Quaternion.Identity
            : Quaternion.Normalize(new Quaternion(
                RootChannelPlan.Read(frame, root.RootQx),
                RootChannelPlan.Read(frame, root.RootQy),
                RootChannelPlan.Read(frame, root.RootQz),
                frame[root.RootQw]));

        Vector3 rootTSimple;
        Vector3 motionT;
        Quaternion rootQ;
        Quaternion motionQ;
        if (root.HasMotion)
        {
            motionT = new Vector3(RootChannelPlan.Read(frame, root.MotionTx),
                RootChannelPlan.Read(frame, root.MotionTy),
                RootChannelPlan.Read(frame, root.MotionTz));
            motionQ = root.MotionQw < 0
                ? Quaternion.Identity
                : Quaternion.Normalize(new Quaternion(
                    RootChannelPlan.Read(frame, root.MotionQx),
                    RootChannelPlan.Read(frame, root.MotionQy),
                    RootChannelPlan.Read(frame, root.MotionQz),
                    frame[root.MotionQw]));
            rootTSimple = fullT - motionT;
            rootQ = Quaternion.Normalize(Quaternion.Inverse(motionQ) * fullQ);
        }
        else
        {
            RootReference start = reference ?? RootReference.Origin;
            Quaternion startYaw = YawOf(start.StartQ);
            Vector3 shift = new(0f, start.Level, 0f);
            if (start.KeepPositionY)
            {
                shift.Y -= start.StartT.Y;
            }
            if (start.KeepPositionXz)
            {
                shift.X -= start.StartT.X;
                shift.Z -= start.StartT.Z;
            }
            Quaternion turn = start.KeepOrientation ? Quaternion.Conjugate(startYaw) : Quaternion.Identity;
            motionQ = Quaternion.Normalize((bakeOrientation ? startYaw : YawOf(fullQ)) * turn);
            motionT = new Vector3((bakePositionXz ? start.StartT.X : fullT.X) + shift.X,
                (bakePositionY ? start.StartT.Y : fullT.Y) + shift.Y,
                (bakePositionXz ? start.StartT.Z : fullT.Z) + shift.Z);
            rootTSimple = fullT - motionT;
            rootQ = Quaternion.Normalize(Quaternion.Conjugate(motionQ) * fullQ);
        }
        Vector3 rootT = Vector3.Transform(rootTSimple, Quaternion.Inverse(motionQ)) * _humanScale;
        (Vector3, Quaternion) motion = (motionT, motionQ);

        (Vector3 Pos, Quaternion Rot)?[] fk = ProvisionalFk(bodyQuats, driven);
        if (fk[(int)BoneType.LeftUpperArm] is null || fk[(int)BoneType.RightUpperArm] is null
            || fk[(int)BoneType.LeftUpperLeg] is null || fk[(int)BoneType.RightUpperLeg] is null)
        {
            return new BodyFrame(HipsLocalPosition(rootT), HipsLocalRotation(rootQ), motion, rootT, rootQ);
        }

        Quaternion qProvisional = ComputeOrientation(fk);
        Vector3 massCenterProvisional = ComputeMassCenter(fk);

        Quaternion rHips = Quaternion.Normalize(rootQ * _qRest * Quaternion.Inverse(qProvisional));
        Vector3 tHips = rootT - Vector3.Transform(massCenterProvisional, rHips);
        return new BodyFrame(HipsLocalPosition(tHips), HipsLocalRotation(rHips), motion, rootT, rootQ);
    }

    /// <summary>The foot goal the clip stores, as the transform its ankle has in animator space: mecanim's AnimationStream::SolveIK takes the stored goal position (relative to the root, in human scale units) less the goal rotation applied to the foot bottom (the foot axes' length along x, HumanGetFootBottom), scales it by the human scale and carries it by the root; the ankle turns by the goal's frame undone by the foot axes' post rotation.</summary>
    public (Vector3 Position, Quaternion Rotation)? Goal(int goal, ReadOnlySpan<float> frame, in GoalPlan plan, Vector3 rootPosition, Quaternion rootRotation)
    {
        if (!plan.IsBound || _bones[(int)GoalBones[goal]] is not { } bone)
        {
            return null;
        }
        Vector3 goalT = new(frame[plan.Tx], frame[plan.Ty], frame[plan.Tz]);
        Quaternion goalQ = Quaternion.Normalize(new Quaternion(frame[plan.Qx], frame[plan.Qy], frame[plan.Qz], frame[plan.Qw]));
        Vector3 ankle = goal < 2 ? goalT - Vector3.Transform(new Vector3(bone.Length, 0f, 0f), goalQ) : goalT;
        Quaternion frameQ = Quaternion.Normalize(rootRotation * goalQ);
        return (Vector3.Transform(ankle * _humanScale, rootRotation) + rootPosition, Quaternion.Normalize(frameQ * Quaternion.Inverse(bone.PostQ)));
    }

    private static Quaternion YawOf(Quaternion rotation)
    {
        float length = MathF.Sqrt(rotation.Y * rotation.Y + rotation.W * rotation.W);
        return length > 1e-6f ? new Quaternion(0f, rotation.Y / length, 0f, rotation.W / length) : Quaternion.Identity;
    }

    /// <summary>The hips are solved in animator space; the transform they drive is local to the parent they really have.</summary>
    private Vector3 HipsLocalPosition(Vector3 position)
        => Vector3.Transform(position - _rootParent.T, Quaternion.Inverse(_rootParent.Q)) / _rootParent.S;

    private Quaternion HipsLocalRotation(Quaternion rotation)
        => Quaternion.Normalize(Quaternion.Inverse(_rootParent.Q) * rotation);

    private (Vector3 Pos, Quaternion Rot)?[] ProvisionalFk(ReadOnlySpan<Quaternion> bodyQuats,
        ReadOnlySpan<bool> driven)
    {
        bodyQuats.CopyTo(_frameQuats);
        driven.CopyTo(_frameDriven);
        Quaternion[] frameQuats = _frameQuats;
        bool[] frameDriven = _frameDriven;

        int hipsNode = Hips?.NodeIndex ?? -1;
        int[] nodeToSlot = _nodeToSlot;
        Vector3[] fkPos = _fkPos;
        Quaternion[] fkRot = _fkRot;
        bool[] fkDone = _fkDone;
        Array.Clear(fkDone);

        (Vector3, Quaternion) Solve(int nodeIndex)
        {
            if (nodeIndex < 0 || nodeIndex == hipsNode)
            {
                return (Vector3.Zero, Quaternion.Identity);
            }
            if (fkDone[nodeIndex])
            {
                return (fkPos[nodeIndex], fkRot[nodeIndex]);
            }
            int parentIndex = nodeIndex < _nodeParent.Length ? _nodeParent[nodeIndex] : -1;
            (Vector3 parentPos, Quaternion parentRot) = Solve(parentIndex);
            int slot = nodeToSlot[nodeIndex];
            Quaternion rot = slot >= 0 && slot != (int)BoneType.Hips && frameDriven[slot]
                ? frameQuats[slot]
                : _nodeRestQ[nodeIndex];
            Vector3 worldPos = parentPos + Vector3.Transform(_nodeRestT[nodeIndex], parentRot);
            Quaternion worldRot = Quaternion.Normalize(parentRot * rot);
            fkPos[nodeIndex] = worldPos;
            fkRot[nodeIndex] = worldRot;
            fkDone[nodeIndex] = true;
            return (worldPos, worldRot);
        }

        (Vector3 Pos, Quaternion Rot)?[] fk = new (Vector3, Quaternion)?[BodySlots];
        for (int slot = 0; slot < BodySlots; slot++)
        {
            if (_bones[slot] is { } b)
            {
                fk[slot] = Solve(b.NodeIndex);
            }
        }
        return fk;
    }

    /// <summary>mecanim::human::HumanComputeBoneMassCenter, case for case, including the left lower arm taking the upper arm.</summary>
    private static Vector3 MassCenterOf(BoneType type, (Vector3 Pos, Quaternion Rot)?[] fk)
    {
        Vector3 At(BoneType bone) => fk[(int)bone]!.Value.Pos;
        bool Has(BoneType bone) => fk[(int)bone] is not null;
        bool ShouldersAndNeck() => Has(BoneType.Neck) && Has(BoneType.LeftShoulder) && Has(BoneType.RightShoulder);
        const float Third = 1f / 3f;
        switch (type)
        {
            case BoneType.Hips:
                return (At(BoneType.LeftUpperLeg) + At(BoneType.RightUpperLeg) + At(BoneType.Spine)) * Third;
            case BoneType.LeftUpperLeg:
                return (At(BoneType.LeftUpperLeg) + At(BoneType.LeftLowerLeg)) * 0.5f;
            case BoneType.RightUpperLeg:
                return (At(BoneType.RightUpperLeg) + At(BoneType.RightLowerLeg)) * 0.5f;
            case BoneType.LeftLowerLeg:
                return (At(BoneType.LeftLowerLeg) + At(BoneType.LeftFoot)) * 0.5f;
            case BoneType.RightLowerLeg:
                return (At(BoneType.RightLowerLeg) + At(BoneType.RightFoot)) * 0.5f;
            case BoneType.Spine:
                return Has(BoneType.Chest)
                    ? (At(BoneType.Chest) + At(BoneType.Spine)) * 0.5f
                    : (At(BoneType.LeftUpperArm) + At(BoneType.RightUpperArm)) * 0.45f + At(BoneType.Spine) * 0.1f;
            case BoneType.Chest:
                if (Has(BoneType.UpperChest))
                {
                    return (At(BoneType.Chest) + At(BoneType.UpperChest)) * 0.5f;
                }
                return ShouldersAndNeck()
                    ? (At(BoneType.Chest) + At(BoneType.Neck) + At(BoneType.LeftShoulder) + At(BoneType.RightShoulder)) * 0.25f
                    : (At(BoneType.Chest) + At(BoneType.LeftUpperArm) + At(BoneType.RightUpperArm)) * Third;
            case BoneType.UpperChest:
                return ShouldersAndNeck()
                    ? (At(BoneType.UpperChest) + At(BoneType.Neck) + At(BoneType.LeftShoulder) + At(BoneType.RightShoulder)) * 0.25f
                    : (At(BoneType.UpperChest) + At(BoneType.LeftUpperArm) + At(BoneType.RightUpperArm)) * Third;
            case BoneType.Neck:
                return (At(BoneType.Neck) + At(BoneType.Head)) * 0.5f;
            case BoneType.LeftShoulder:
                return (At(BoneType.LeftShoulder) + At(BoneType.LeftUpperArm)) * 0.5f;
            case BoneType.RightShoulder:
                return (At(BoneType.RightShoulder) + At(BoneType.RightUpperArm)) * 0.5f;
            case BoneType.LeftUpperArm:
                return (At(BoneType.LeftUpperArm) + At(BoneType.LeftLowerArm)) * 0.5f;
            case BoneType.RightUpperArm:
                return (At(BoneType.RightUpperArm) + At(BoneType.RightLowerArm)) * 0.5f;
            case BoneType.LeftLowerArm:
                return (At(BoneType.LeftUpperArm) + At(BoneType.LeftHand)) * 0.5f;
            case BoneType.RightLowerArm:
                return (At(BoneType.RightLowerArm) + At(BoneType.RightHand)) * 0.5f;
            default:
                return At(type);
        }
    }

    private Vector3 ComputeMassCenter((Vector3 Pos, Quaternion Rot)?[] fk)
    {
        Vector3 total = Vector3.Zero;
        float totalMass = 0f;
        for (int slot = 0; slot < BodySlots; slot++)
        {
            if (fk[slot] is null || slot >= _humanBoneMass.Length)
            {
                continue;
            }
            float mass = _humanBoneMass[slot];
            if (mass < 0f)
            {
                continue;
            }
            total += MassCenterOf((BoneType)slot, fk) * mass;
            totalMass += mass;
        }
        return total * (1f / totalMass);
    }

    private static Quaternion ComputeOrientation((Vector3 Pos, Quaternion Rot)?[] fk)
    {
        Vector3 leftUpperArm = fk[(int)BoneType.LeftUpperArm]!.Value.Pos;
        Vector3 rightUpperArm = fk[(int)BoneType.RightUpperArm]!.Value.Pos;
        Vector3 leftUpperLeg = fk[(int)BoneType.LeftUpperLeg]!.Value.Pos;
        Vector3 rightUpperLeg = fk[(int)BoneType.RightUpperLeg]!.Value.Pos;

        Vector3 shoulderCenter = (rightUpperArm + leftUpperArm) * 0.5f;
        Vector3 hipCenter = (leftUpperLeg + rightUpperLeg) * 0.5f;
        Vector3 up = Vector3.Normalize(shoulderCenter - hipCenter);
        Vector3 right = Vector3.Normalize((rightUpperArm - leftUpperArm) + (rightUpperLeg - leftUpperLeg));
        Vector3 forward = Vector3.Normalize(Vector3.Cross(right, up));
        right = Vector3.Cross(up, forward);
        return MatrixToQuaternion(right, up, forward);
    }

    private static Quaternion MatrixToQuaternion(Vector3 colX, Vector3 colY, Vector3 colZ)
    {
        float m00 = colX.X, m10 = colX.Y, m20 = colX.Z;
        float m01 = colY.X, m11 = colY.Y, m21 = colY.Z;
        float m02 = colZ.X, m12 = colZ.Y, m22 = colZ.Z;
        float trace = m00 + m11 + m22;
        float w, x, y, z;
        if (trace > 0f)
        {
            float s = 0.5f / MathF.Sqrt(trace + 1f);
            w = 0.25f / s;
            x = (m21 - m12) * s;
            y = (m02 - m20) * s;
            z = (m10 - m01) * s;
        }
        else if (m00 > m11 && m00 > m22)
        {
            float s = 2f * MathF.Sqrt(1f + m00 - m11 - m22);
            w = (m21 - m12) / s;
            x = 0.25f * s;
            y = (m01 + m10) / s;
            z = (m02 + m20) / s;
        }
        else if (m11 > m22)
        {
            float s = 2f * MathF.Sqrt(1f + m11 - m00 - m22);
            w = (m02 - m20) / s;
            x = (m01 + m10) / s;
            y = 0.25f * s;
            z = (m12 + m21) / s;
        }
        else
        {
            float s = 2f * MathF.Sqrt(1f + m22 - m00 - m11);
            w = (m10 - m01) / s;
            x = (m02 + m20) / s;
            y = (m12 + m21) / s;
            z = 0.25f * s;
        }
        return Quaternion.Normalize(new Quaternion(x, y, z, w));
    }

    private static float MuscleAngle(float muscle, float sgn, float limitMin, float limitMax)
    {
        float scale = muscle >= 0f ? limitMax : -limitMin;
        return sgn * muscle * scale;
    }

    private static Quaternion SwingTwist(float angleX, float angleY, float angleZ)
    {
        float tx = MathF.Tan(angleX * 0.5f);
        float ty = MathF.Tan(angleY * 0.5f);
        float tz = MathF.Tan(angleZ * 0.5f);
        return Quaternion.Normalize(new Quaternion(tx, ty + tx * tz, tz - tx * ty, 1f));
    }

    private static float GetComponent(Vector3 v, int index) => index switch { 0 => v.X, 1 => v.Y, _ => v.Z };

    private static Dictionary<string, (int Slot, int Axis)> BuildMuscleDofTable()
    {
        Dictionary<string, (int, int)> table = new(95, StringComparer.Ordinal)
        {
            ["Spine Front-Back"] = ((int)BoneType.Spine, 2),
            ["Spine Left-Right"] = ((int)BoneType.Spine, 1),
            ["Spine Twist Left-Right"] = ((int)BoneType.Spine, 0),
            ["Chest Front-Back"] = ((int)BoneType.Chest, 2),
            ["Chest Left-Right"] = ((int)BoneType.Chest, 1),
            ["Chest Twist Left-Right"] = ((int)BoneType.Chest, 0),
            ["UpperChest Front-Back"] = ((int)BoneType.UpperChest, 2),
            ["UpperChest Left-Right"] = ((int)BoneType.UpperChest, 1),
            ["UpperChest Twist Left-Right"] = ((int)BoneType.UpperChest, 0),
            ["Neck Nod Down-Up"] = ((int)BoneType.Neck, 2),
            ["Neck Tilt Left-Right"] = ((int)BoneType.Neck, 1),
            ["Neck Turn Left-Right"] = ((int)BoneType.Neck, 0),
            ["Head Nod Down-Up"] = ((int)BoneType.Head, 2),
            ["Head Tilt Left-Right"] = ((int)BoneType.Head, 1),
            ["Head Turn Left-Right"] = ((int)BoneType.Head, 0),
            ["Left Eye Down-Up"] = ((int)BoneType.LeftEye, 2),
            ["Left Eye In-Out"] = ((int)BoneType.LeftEye, 1),
            ["Right Eye Down-Up"] = ((int)BoneType.RightEye, 2),
            ["Right Eye In-Out"] = ((int)BoneType.RightEye, 1),
            ["Jaw Close"] = ((int)BoneType.Jaw, 2),
            ["Jaw Left-Right"] = ((int)BoneType.Jaw, 1),
            ["Left Upper Leg Front-Back"] = ((int)BoneType.LeftUpperLeg, 2),
            ["Left Upper Leg In-Out"] = ((int)BoneType.LeftUpperLeg, 1),
            ["Left Upper Leg Twist In-Out"] = ((int)BoneType.LeftUpperLeg, 0),
            ["Left Lower Leg Stretch"] = ((int)BoneType.LeftLowerLeg, 2),
            ["Left Lower Leg Twist In-Out"] = ((int)BoneType.LeftLowerLeg, 0),
            ["Left Foot Up-Down"] = ((int)BoneType.LeftFoot, 2),
            ["Left Foot Twist In-Out"] = ((int)BoneType.LeftFoot, 1),
            ["Left Toes Up-Down"] = ((int)BoneType.LeftToes, 1),
            ["Right Upper Leg Front-Back"] = ((int)BoneType.RightUpperLeg, 2),
            ["Right Upper Leg In-Out"] = ((int)BoneType.RightUpperLeg, 1),
            ["Right Upper Leg Twist In-Out"] = ((int)BoneType.RightUpperLeg, 0),
            ["Right Lower Leg Stretch"] = ((int)BoneType.RightLowerLeg, 2),
            ["Right Lower Leg Twist In-Out"] = ((int)BoneType.RightLowerLeg, 0),
            ["Right Foot Up-Down"] = ((int)BoneType.RightFoot, 2),
            ["Right Foot Twist In-Out"] = ((int)BoneType.RightFoot, 1),
            ["Right Toes Up-Down"] = ((int)BoneType.RightToes, 1),
            ["Left Shoulder Down-Up"] = ((int)BoneType.LeftShoulder, 2),
            ["Left Shoulder Front-Back"] = ((int)BoneType.LeftShoulder, 1),
            ["Left Arm Down-Up"] = ((int)BoneType.LeftUpperArm, 2),
            ["Left Arm Front-Back"] = ((int)BoneType.LeftUpperArm, 1),
            ["Left Arm Twist In-Out"] = ((int)BoneType.LeftUpperArm, 0),
            ["Left Forearm Stretch"] = ((int)BoneType.LeftLowerArm, 2),
            ["Left Forearm Twist In-Out"] = ((int)BoneType.LeftLowerArm, 0),
            ["Left Hand Down-Up"] = ((int)BoneType.LeftHand, 2),
            ["Left Hand In-Out"] = ((int)BoneType.LeftHand, 1),
            ["Right Shoulder Down-Up"] = ((int)BoneType.RightShoulder, 2),
            ["Right Shoulder Front-Back"] = ((int)BoneType.RightShoulder, 1),
            ["Right Arm Down-Up"] = ((int)BoneType.RightUpperArm, 2),
            ["Right Arm Front-Back"] = ((int)BoneType.RightUpperArm, 1),
            ["Right Arm Twist In-Out"] = ((int)BoneType.RightUpperArm, 0),
            ["Right Forearm Stretch"] = ((int)BoneType.RightLowerArm, 2),
            ["Right Forearm Twist In-Out"] = ((int)BoneType.RightLowerArm, 0),
            ["Right Hand Down-Up"] = ((int)BoneType.RightHand, 2),
            ["Right Hand In-Out"] = ((int)BoneType.RightHand, 1),
        };

        for (int arm = 0; arm < 2; arm++)
        {
            int slotBase = arm == 0 ? LeftFingerBase : RightFingerBase;
            int index = 0;
            foreach (string attribute in FingerAttributes(arm == 0 ? "LeftHand" : "RightHand"))
            {
                int finger = index / FingerDofs.Length;
                (int bone, int axis) = FingerDofs[index % FingerDofs.Length];
                table[attribute] = (slotBase + finger * 3 + bone, axis);
                index++;
            }
        }
        return table;
    }

    /// <summary>The finger muscles of one hand in the order of its HandPose DoF array: per finger proximal stretch, spread, intermediate and distal stretch.</summary>
    public static IEnumerable<string> FingerAttributes(string hand)
    {
        for (FingerType finger = FingerType.Thumb; finger < FingerType.Last; finger++)
        {
            string name = finger.ToAttributeString();
            yield return $"{hand}.{name}.1 Stretched";
            yield return $"{hand}.{name}.Spread";
            yield return $"{hand}.{name}.2 Stretched";
            yield return $"{hand}.{name}.3 Stretched";
        }
    }
}
