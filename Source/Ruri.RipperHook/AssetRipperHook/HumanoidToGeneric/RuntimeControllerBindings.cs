using AssetRipper.Assets.Bundles;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Classes.ClassID_91;
using Ruri.RipperHook.CabMapping;

namespace Ruri.RipperHook.AR;

/// <summary>The controller a game binds to a model's animator at run time from its own data, which the model's prefab does not name:
/// the archives holding that data for the selected archives, loaded beside them, and the controller and model root pairs it states once loaded,
/// with the clips it plays on a controller layer of that model by name rather than through a state of the controller.</summary>
public static class RuntimeControllerBindings
{
    public static Func<CabTable, IReadOnlyCollection<string>, IEnumerable<string>>? Archives { get; set; }

    public static Func<Bundle, IEnumerable<(IAnimatorController Controller, IGameObject Model)>>? Pairs { get; set; }

    public static Func<Bundle, IEnumerable<(IAnimatorController Controller, int Layer, IAnimationClip Clip, IGameObject Model)>>? Montages { get; set; }
}
