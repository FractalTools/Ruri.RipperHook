using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.SourceGenerated.Classes.ClassID_1102;
using AssetRipper.SourceGenerated.Classes.ClassID_1107;
using AssetRipper.SourceGenerated.Classes.ClassID_206;
using AssetRipper.SourceGenerated.Classes.ClassID_207;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Classes.ClassID_90;
using AssetRipper.SourceGenerated.Classes.ClassID_91;
using AssetRipper.SourceGenerated.Classes.ClassID_93;
using AssetRipper.SourceGenerated.Classes.ClassID_95;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.AnimatorControllerLayer;
using AssetRipper.SourceGenerated.Subclasses.ChildAnimatorState;
using AssetRipper.SourceGenerated.Subclasses.ChildAnimatorStateMachine;
using AssetRipper.SourceGenerated.Subclasses.ChildMotion;

namespace Ruri.RipperHook.AzureNihilEngine;

internal static class ClipAvatars
{
    private static readonly object Gate = new();
    private static readonly Dictionary<IUnityObjectBase, List<IAvatar>> ByClip = new(ReferenceEqualityComparer.Instance);
    private static readonly Dictionary<IUnityObjectBase, ClipReach> Reaches = new(ReferenceEqualityComparer.Instance);
    private static bool built;

    public static IReadOnlyList<IAvatar> Of(IAnimationClip clip)
    {
        lock (Gate)
        {
            if (!built)
            {
                built = true;
                Build(clip.Collection.Bundle);
            }
            return ByClip.TryGetValue(clip, out List<IAvatar>? avatars) ? avatars : [];
        }
    }

    public static ClipReach ReachOf(IAnimationClip clip)
    {
        lock (Gate)
        {
            return Reaches.TryGetValue(clip, out ClipReach reach) ? reach : default;
        }
    }

    public static void Reset()
    {
        lock (Gate)
        {
            ByClip.Clear();
            Reaches.Clear();
            built = false;
        }
    }

    private static void Build(Bundle bundle)
    {
        Dictionary<IUnityObjectBase, List<IAvatar>> controllerAvatars = new(ReferenceEqualityComparer.Instance);
        foreach (IAnimator animator in bundle.FetchAssetsInHierarchy().OfType<IAnimator>())
        {
            IRuntimeAnimatorController? controller = animator.Controller_PPtr_AnimatorController_4P as IRuntimeAnimatorController ?? animator.Controller_PPtr_RuntimeAnimatorController_5P;
            IAvatar? avatar = animator.AvatarP;
            if (controller is null || avatar is null)
            {
                continue;
            }
            if (!controllerAvatars.TryGetValue(controller, out List<IAvatar>? list))
            {
                controllerAvatars[controller] = list = new List<IAvatar>();
            }
            if (!list.Contains(avatar))
            {
                list.Add(avatar);
            }
        }
        foreach (IAnimatorController controller in bundle.FetchAssetsInHierarchy().OfType<IAnimatorController>())
        {
            if (!controllerAvatars.TryGetValue(controller, out List<IAvatar>? avatars))
            {
                continue;
            }
            HashSet<IAnimationClip> clips = new(ReferenceEqualityComparer.Instance as IEqualityComparer<IAnimationClip>);
            foreach (IAnimatorControllerLayer layer in controller.AnimatorLayers)
            {
                if (layer.StateMachine.TryGetAsset(controller.Collection) is { } machine)
                {
                    Collect(machine, clips, layer.IKPass);
                }
            }
            foreach (IAnimationClip clip in clips)
            {
                if (!ByClip.TryGetValue(clip, out List<IAvatar>? known))
                {
                    ByClip[clip] = known = new List<IAvatar>();
                }
                foreach (IAvatar avatar in avatars)
                {
                    if (!known.Contains(avatar))
                    {
                        known.Add(avatar);
                    }
                }
            }
        }
    }

    private static void Collect(IAnimatorStateMachine machine, HashSet<IAnimationClip> clips, bool ikPass)
    {
        if (machine.Has_ChildStates())
        {
            foreach (ChildAnimatorState child in machine.ChildStates)
            {
                if (child.State.TryGetAsset(machine.Collection) is { } state)
                {
                    CollectState(state, clips, ikPass);
                }
            }
        }
        else
        {
            foreach (IAnimatorState? state in machine.StatesP)
            {
                if (state is not null)
                {
                    CollectState(state, clips, ikPass);
                }
            }
        }
        if (machine.Has_ChildStateMachines())
        {
            foreach (ChildAnimatorStateMachine child in machine.ChildStateMachines)
            {
                if (child.StateMachine.TryGetAsset(machine.Collection) is { } nested)
                {
                    Collect(nested, clips, ikPass);
                }
            }
        }
        else
        {
            foreach (IAnimatorStateMachine? nested in machine.ChildStateMachineP)
            {
                if (nested is not null)
                {
                    Collect(nested, clips, ikPass);
                }
            }
        }
    }

    private static void CollectState(IAnimatorState state, HashSet<IAnimationClip> clips, bool ikPass)
    {
        IMotion? motion = state.Has_Motion() ? state.MotionP : state.MotionsP.Count > 0 ? state.MotionsP[0] : null;
        CollectMotion(motion, clips, ikPass, state.IKOnFeet);
    }

    private static void CollectMotion(IMotion? motion, HashSet<IAnimationClip> clips, bool ikPass, bool ikOnFeet)
    {
        switch (motion)
        {
            case IAnimationClip clip:
                clips.Add(clip);
                Reaches[clip] = Reaches.GetValueOrDefault(clip).With(ikPass, ikOnFeet);
                break;
            case IBlendTree tree:
                foreach (IChildMotion child in tree.Childs)
                {
                    CollectMotion(child.Motion.TryGetAsset(tree.Collection) as IMotion, clips, ikPass, ikOnFeet);
                }
                break;
        }
    }
}
