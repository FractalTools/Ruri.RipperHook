namespace Ruri.RipperHook.AzureNihilEngine;

internal readonly record struct ClipReach(bool FeetOn, bool FeetOff, bool PassOn, bool PassOff)
{
    public ClipReach With(bool ikPass, bool ikOnFeet)
    {
        return new ClipReach(FeetOn || ikOnFeet, FeetOff || !ikOnFeet, PassOn || ikPass, PassOff || !ikPass);
    }
}
