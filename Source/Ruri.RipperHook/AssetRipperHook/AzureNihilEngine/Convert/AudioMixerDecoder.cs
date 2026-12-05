using System.Text;
using AssetRipper.Checksum;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_240;
using AssetRipper.SourceGenerated.Classes.ClassID_243;
using AssetRipper.SourceGenerated.Classes.ClassID_244;
using AssetRipper.SourceGenerated.Classes.ClassID_272;
using AssetRipper.SourceGenerated.Classes.ClassID_273;
using AssetRipper.SourceGenerated.Subclasses.AudioMixerConstant;
using AssetRipper.SourceGenerated.Subclasses.GroupConstant;
using AssetRipper.SourceGenerated.Subclasses.GUID;

namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed record MixerGroupRow(string Name, int Parent, float VolumeDecibels);

internal sealed record MixerParameterRow(uint NameHash, int Group);

internal sealed record DecodedMixer(string Name, IReadOnlyList<MixerGroupRow> Groups, IReadOnlyList<MixerParameterRow> Parameters);

internal static class AudioMixerDecoder
{
    private const int NameCapacity = 62;
    private const string AttenuationEffect = "Attenuation";
    private const float NeutralPitch = 1f;

    public static List<IAudioMixerGroup> GroupsOf(IAudioMixer mixer)
    {
        IAudioMixerConstant constants = mixer.MixerConstant_C240;
        Dictionary<UnityGuid, IAudioMixerGroup> children = new();
        foreach (IAudioMixerGroup group in mixer.Collection.Bundle.FetchAssetsInHierarchy().OfType<IAudioMixerGroup>())
        {
            if (group.AudioMixer_C273P == mixer)
            {
                children.Add(group.GroupID_C273, group);
            }
        }
        List<IAudioMixerGroup> ordered = new(constants.GroupGUIDs.Count);
        foreach (GUID guid in constants.GroupGUIDs)
        {
            ordered.Add(children[guid]);
        }
        return ordered;
    }

    public static DecodedMixer Decode(IAudioMixer mixer, IReadOnlyList<IAudioMixerGroup> groups, GapReport gaps, string file)
    {
        IAudioMixerConstant constants = mixer.MixerConstant_C240;
        string mixerName = mixer.Name_C240.String;
        CheckName(mixerName, "mixer", gaps, file);
        int snapshotCount = constants.Snapshots.Count;
        int start = StartSnapshotOf(mixer);
        if (snapshotCount != 1)
        {
            gaps.Add(GapCategories.UnsupportedLayout, $"mixer has {snapshotCount} snapshots, the engine mixer runs exactly the start snapshot", $"{file}: {mixerName}");
        }
        IReadOnlyList<float> values = constants.Snapshots[start].Values;
        List<MixerGroupRow> rows = new(groups.Count);
        List<uint> volumeSlots = new(groups.Count);
        int roots = 0;
        for (int index = 0; index < groups.Count; index++)
        {
            IGroupConstant constant = constants.Groups[index];
            string groupName = groups[index].Name_C273.String;
            string where = $"{file}: {mixerName}/{groupName}";
            CheckName(groupName, "mixer group", gaps, where);
            if (constant.VolumeIndex >= values.Count || constant.PitchIndex >= values.Count)
            {
                throw new InvalidDataException($"{where}: volume slot {constant.VolumeIndex} or pitch slot {constant.PitchIndex} is outside the {values.Count} values of the start snapshot");
            }
            if (constant.ParentConstantIndex < -1 || constant.ParentConstantIndex >= groups.Count || constant.ParentConstantIndex == index)
            {
                throw new InvalidDataException($"{where}: parent index {constant.ParentConstantIndex} is not a group of the mixer");
            }
            if (constant.Mute || constant.Solo || constant.BypassEffects)
            {
                gaps.Add(GapCategories.UnsupportedLayout, "mixer group mute, solo or bypass effects", where);
            }
            if (values[(int)constant.PitchIndex] != NeutralPitch)
            {
                gaps.Add(GapCategories.UnsupportedLayout, "mixer group pitch other than 1", where);
            }
            if (groups[index] is IAudioMixerGroupController controller)
            {
                foreach (IAudioMixerEffectController effect in controller.EffectsP)
                {
                    if (effect.EffectName.String != AttenuationEffect)
                    {
                        gaps.Add(GapCategories.UnsupportedLayout, $"mixer effect {effect.EffectName.String}", where);
                    }
                }
            }
            roots += constant.ParentConstantIndex == -1 ? 1 : 0;
            volumeSlots.Add(constant.VolumeIndex);
            rows.Add(new MixerGroupRow(groupName, constant.ParentConstantIndex, values[(int)constant.VolumeIndex]));
        }
        if (roots != 1)
        {
            throw new InvalidDataException($"{file}: {mixerName} has {roots} root groups, the group tree needs exactly one");
        }
        List<MixerParameterRow> parameters = new(constants.ExposedParameterNames.Count);
        for (int index = 0; index < constants.ExposedParameterNames.Count; index++)
        {
            uint hash = constants.ExposedParameterNames[index];
            int group = volumeSlots.IndexOf(constants.ExposedParameterIndices[index]);
            if (group < 0)
            {
                gaps.Add(GapCategories.UnsupportedLayout, "exposed mixer parameter that is not a group volume", $"{file}: {mixerName}.{Crc32Algorithm.Reverse(hash)} ({hash})");
                continue;
            }
            parameters.Add(new MixerParameterRow(hash, group));
        }
        return new DecodedMixer(mixerName, rows, parameters);
    }

    private static int StartSnapshotOf(IAudioMixer mixer)
    {
        IAudioMixerSnapshot? start = mixer.StartSnapshot_C240P;
        for (int index = 0; index < mixer.Snapshots_C240P.Count; index++)
        {
            if (ReferenceEquals(mixer.Snapshots_C240P[index], start))
            {
                return index;
            }
        }
        throw new InvalidDataException($"{mixer.Name_C240.String}: the start snapshot is not one of the mixer snapshots");
    }

    private static void CheckName(string name, string what, GapReport gaps, string where)
    {
        if (name.Length == 0 || Encoding.UTF8.GetByteCount(name) > NameCapacity)
        {
            gaps.Add(GapCategories.ShapeMismatch, $"{what} name is empty or longer than {NameCapacity} bytes", where);
        }
    }
}
