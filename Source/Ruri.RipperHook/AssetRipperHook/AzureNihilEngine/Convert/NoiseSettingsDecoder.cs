namespace Ruri.RipperHook.AzureNihilEngine;

internal static class NoiseSettingsDecoder
{
    private const string ClassName = "NoiseSettings";
    private const string TagComponent = "Ruri.ComponentSpace.NoiseSettingsSC";
    private const string ChannelComponent = "Ruri.ComponentSpace.NoiseChannelComponent";
    private const int PositionKind = 0;
    private const int OrientationKind = 1;

    public static ObjectValue Decode(ObjectValue source, AzureNihilEngineMapping mapping, GapReport gaps, string file)
    {
        FieldReader settings = new(source, ClassName, string.Empty, mapping, gaps, file);
        ArrayValue channels = new();
        foreach (FieldReader position in settings.Records("PositionNoise"))
        {
            channels.Items.Add(ChannelOf(position, PositionKind));
        }
        foreach (FieldReader orientation in settings.Records("OrientationNoise"))
        {
            channels.Items.Add(ChannelOf(orientation, OrientationKind));
        }
        settings.Done();
        ObjectValue components = new();
        components.Add(TagComponent, new ObjectValue());
        components.Add(ChannelComponent, channels);
        return components;
    }

    private static ObjectValue ChannelOf(FieldReader transform, int kind)
    {
        ObjectValue noise = new();
        foreach ((string source, string target) in new[] { ("X", "x"), ("Y", "y"), ("Z", "z") })
        {
            ObjectValue axis = new();
            if (transform.Record(source) is { } reader)
            {
                axis.Add("frequency", ScalarValue.FromSingle(reader.Single("Frequency")));
                axis.Add("amplitude", ScalarValue.FromSingle(reader.Single("Amplitude")));
                axis.Add("constant", ScalarValue.FromBoolean(reader.Boolean("Constant")));
                reader.Done();
            }
            noise.Add(target, axis);
        }
        transform.Done();
        ObjectValue row = new();
        row.Add("kind", ScalarValue.FromInteger(kind));
        row.Add("noise", noise);
        return row;
    }
}
