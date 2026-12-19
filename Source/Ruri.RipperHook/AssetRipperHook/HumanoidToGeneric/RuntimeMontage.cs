using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Classes.ClassID_91;

namespace Ruri.RipperHook.AR;

public sealed record RuntimeMontage(IAnimatorController Controller, IGameObject Model, string Name, int Layer, int StartState, IAnimationClip Clip, bool FixedDuration, float TransitionDuration, float TransitionOffset, bool AutoBlendOut, float BlendOutTime, int BlendOutOption, int AutoBlendOutTargetHash);
