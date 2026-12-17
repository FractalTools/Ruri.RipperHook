using AssetRipper.SourceGenerated.Classes.ClassID_115;

namespace Ruri.RipperHook.BlenderBridge;

/// <summary>The component and the members of a target engine a clip curve drives. A build that carries a target engine's tables registers one on
/// <see cref="ClipCurveBlob.Binder"/> when it loads, for every host; a build without one states none for any curve.</summary>
internal interface IClipCurveBinder
{
    (string? Component, string[]? Members) OfProperty(IMonoScript? script, string? className, string? attribute);

    (string? Component, string[]? Members) OfKind(string kind);
}
