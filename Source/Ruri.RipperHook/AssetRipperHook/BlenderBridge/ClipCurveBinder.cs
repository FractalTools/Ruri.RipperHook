using AssetRipper.SourceGenerated.Classes.ClassID_115;

namespace Ruri.RipperHook.BlenderBridge;

/// <summary>The component and the members of a target engine a clip curve drives. A host that converts to a target engine registers one on
/// <see cref="ClipCurveBlob.Binder"/>; a bridge without one states none for any curve.</summary>
internal interface IClipCurveBinder
{
    (string? Component, string[]? Members) OfProperty(IMonoScript? script, string? className, string? attribute);

    (string? Component, string[]? Members) OfKind(string kind);
}
