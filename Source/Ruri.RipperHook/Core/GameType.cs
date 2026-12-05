using Ruri.RipperHook.Attributes;

namespace Ruri.RipperHook;

/// <summary>
/// The games this build can decode. A member's NAME is the Unity productName the game's own
/// player carries (the second line of its <c>&lt;Product&gt;_Data/app.info</c>, which is
/// PlayerSettings.productName) -- spelled exactly, case included, so an install joins to its
/// decoder by string equality with nothing translating in between. Rename the member when the
/// game renames itself; never adapt the game's word to ours. A game whose packaging left a
/// placeholder productName keeps its real name here and states the placeholder with
/// <see cref="ReportedAsAttribute"/>.
///
/// Host capabilities are NOT in here: a feature is about no game, carries no version and
/// excludes nothing, so it declares itself with <see cref="Attributes.RipperFeatureAttribute"/>.
///
/// StarRail ships no decoder yet and is still a real member: <c>Ruri.Tpk</c> joins a type tree
/// dump's <see cref="Core.CustomEngineType"/> to this enum BY NAME, so the two spellings are
/// one contract.
///
/// An ENGINE FAMILY is a member too: a build on an engine other than Unity publishes no
/// productName-to-decoder join of its own, and its decoder reads every title of that engine
/// unless a product-named decoder exists for the title (<c>HookCatalog.Resolve</c> asks the
/// product first, the family second). The member name is the family string the install
/// probe reports, spelled identically.
/// </summary>
public enum GameType
{
    Unknown = 0,
    Arknights,
    Endfield,
    EXILIUM,
    StarRail,
    PunishingGrayRaven,
    AzurPromilia,
    Koikatu,
    KoikatsuSunshine,
    HoneyCome,
    SamabakeScramble,
    UnrealEngine,
    VRChat,
    [ReportedAs("Hypergryph", "GamePlay")]
    ExAstris,
}
