namespace Ruri.RipperHook.AzureNihilEngine;

internal static class ScriptDecoders
{
    public static ObjectValue Run(string decoder, string name, ObjectValue source, AzureNihilEngineMapping mapping, GapReport gaps, string file)
    {
        return decoder switch
        {
            "InputActionAsset" => InputActionAssetDecoder.Decode(name, source, mapping, gaps, file),
            "InputActionReference" => InputActionReferenceDecoder.Decode(source, mapping, gaps, file),
            "NoiseSettings" => NoiseSettingsDecoder.Decode(source, mapping, gaps, file),
            _ => throw new InvalidDataException($"{file}: script decoder {decoder} is not known"),
        };
    }
}
