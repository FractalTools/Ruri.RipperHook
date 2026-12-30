using System.Runtime.InteropServices;
using System.Text.Json;
using Ruri.RipperHook.Animation;
using Ruri.RipperHook.BlenderBridge;
using Ruri.RipperHook.Humanoid;

namespace Ruri.RipperHook.BlenderBridge.Statements;

/// <summary>
/// THERE IS NO READING A CLIP ON ITS OWN: READ THE TARGET'S SKELETON FIRST, THEN THE CLIP. A clip
/// stores every binding as the CRC32 of a bone path, so it names bones only against a skeleton:
/// without the target's paths every bone curve would be a <c>path_0x&lt;crc&gt;_</c> placeholder
/// that matches no bone anywhere -- which reads exactly like a clip that animates nothing.
///
/// A clip's curves re-anchored onto the skeleton a host holds, and its muscle encoding
/// solved into ordinary bone curves against that skeleton's avatar. The blob layout is the
/// one every clip producer writes -- per curve, times then values then both tangents (and, for a
/// curve whose index entry says <c>weighted</c>, three more arrays: in weights and out weights as wide
/// as the values, then one weighted mode per key) -- so a reader cannot tell a repaired clip from a raw one.
/// </summary>
public static class ClipStatement
{
    private sealed class Channel
    {
        public required string Kind { get; init; }
        public required string Path { get; set; }
        public string? Attribute { get; init; }
        public int ClassId { get; init; }
        public int Keys { get; init; }
        public string? Component { get; init; }
        public string[]? Members { get; init; }
        public int? PreWrap { get; init; }
        public int? PostWrap { get; init; }
        public bool Weighted { get; init; }
        public required float[] Data { get; init; }
    }

    private static int Dimensions(string kind) => kind switch
    {
        "rot" => 4,
        "pos" or "scale" or "euler" => 3,
        _ => 1,
    };

    private static (ClipCurveBlob.ClipIndex Meta, List<Channel> Channels) Parse(string metaJson, byte[] payload)
    {
        ClipCurveBlob.ClipIndex meta = JsonSerializer.Deserialize<ClipCurveBlob.ClipIndex>(metaJson)
            ?? throw new InvalidDataException("clip blob meta deserialised to nothing.");
        ReadOnlySpan<float> floats = MemoryMarshal.Cast<byte, float>(payload);
        List<Channel> channels = new(meta.curves.Count);
        foreach (ClipCurveBlob.CurveIndexEntry entry in meta.curves)
        {
            int length = entry.keys + 3 * entry.keys * Dimensions(entry.kind)
                + (entry.weighted ? (2 * Dimensions(entry.kind) + 1) * entry.keys : 0);
            channels.Add(new Channel
            {
                Kind = entry.kind,
                Path = entry.path,
                Attribute = entry.attr,
                ClassId = entry.classId,
                Keys = entry.keys,
                Component = entry.component,
                Members = entry.members,
                PreWrap = entry.preWrap,
                PostWrap = entry.postWrap,
                Weighted = entry.weighted,
                Data = floats.Slice(checked((int)entry.off), length).ToArray(),
            });
        }
        return (meta, channels);
    }

    private static (string MetaJson, byte[] Curves) Write(ClipCurveBlob.ClipIndex source, List<Channel> channels)
    {
        List<ClipCurveBlob.CurveIndexEntry> index = new(channels.Count);
        long total = 0;
        foreach (Channel channel in channels)
        {
            index.Add(new ClipCurveBlob.CurveIndexEntry(channel.Kind, channel.Path, channel.Attribute, channel.ClassId, channel.Keys, total,
                channel.Component, channel.Members, channel.PreWrap, channel.PostWrap, channel.Weighted));
            total += channel.Data.Length;
        }
        float[] payload = new float[total];
        int cursor = 0;
        foreach (Channel channel in channels)
        {
            channel.Data.CopyTo(payload, cursor);
            cursor += channel.Data.Length;
        }
        ClipCurveBlob.ClipIndex meta = new(source.name, source.sampleRate, source.startTime, source.stopTime,
            source.bakePositionXZ, source.bakePositionY, source.bakeOrientation, index, source.loopTime, source.events,
            AvatarMuscleReferential.GoalJoints.Where(joint => channels.Any(channel => channel.Path == joint)).ToArray() is { Length: > 0 } targets ? targets : null);
        return (JsonSerializer.Serialize(meta), MemoryMarshal.AsBytes<float>(payload).ToArray());
    }

    /// <summary>Rewrite curve paths onto the skeleton's own full paths through the suffix-CRC
    /// join, with a case-insensitive path fallback for engines whose bone names are case-insensitive
    /// (Unreal FName: e.g. Skeleton 'Head' vs SkeletalMesh 'head'): a hashed placeholder resolves
    /// by its literal hash, a restored path that is not literally a skeleton path resolves by
    /// hashing or case-folded path match, a verbatim match is left alone.</summary>
    private static (int Repaired, int Unmatched) Repair(List<Channel> channels, IReadOnlySet<string> skeletonPaths,
        Dictionary<uint, string> suffixes, Dictionary<string, string> caseFolded)
    {
        int repaired = 0;
        int unmatched = 0;
        foreach (Channel channel in channels)
        {
            if (channel.Path.Length == 0 || skeletonPaths.Contains(channel.Path))
            {
                continue;
            }
            if (suffixes.TryGetValue(UnitySkinning.EntryCrc(channel.Path), out string? real)
                || caseFolded.TryGetValue(channel.Path, out real))
            {
                channel.Path = real;
                repaired++;
            }
            else
            {
                unmatched++;
            }
        }
        return (repaired, unmatched);
    }

    private static Dictionary<string, string> CaseFoldedTable(IReadOnlyList<string> skeletonPaths)
    {
        Dictionary<string, string> table = new(StringComparer.OrdinalIgnoreCase);
        foreach (string path in skeletonPaths)
        {
            if (path.Length == 0)
            {
                continue;
            }
            table.TryAdd(path, path);
        }
        return table;
    }

    /// <summary>The clip as the given skeleton plays it. <paramref name="skeletonPaths"/>
    /// re-anchors every curve; <paramref name="avatarJson"/>, when stated, solves a
    /// muscle-encoded clip into bone curves that replace whatever rode on those paths.</summary>
    public static StatementClip Restate(StatementClip clip, IReadOnlyList<string> skeletonPaths,
        string avatarJson, Action<string> note)
    {
        (ClipCurveBlob.ClipIndex meta, List<Channel> channels) = Parse(clip.MetaJson, clip.Curves);
        HashSet<string> paths = new(skeletonPaths, StringComparer.Ordinal);
        Dictionary<uint, string> suffixes = UnitySkinning.SuffixTable(skeletonPaths);
        Dictionary<string, string> caseFolded = CaseFoldedTable(skeletonPaths);
        (int repaired, int unmatched) = Repair(channels, paths, suffixes, caseFolded);
        if (unmatched > 0)
        {
            note($"{clip.Name}: {unmatched} curve path(s) matched no bone of the target skeleton ({repaired} re-anchored)");
        }
        if (avatarJson.Length > 0)
        {
            Solve(clip, meta, channels, paths, suffixes, caseFolded, avatarJson, note);
        }
        (string metaJson, byte[] curves) = Write(meta, channels);
        return clip with { MetaJson = metaJson, Curves = curves };
    }

    private static void Solve(StatementClip clip, ClipCurveBlob.ClipIndex meta, List<Channel> channels, HashSet<string> paths,
        Dictionary<uint, string> suffixes, Dictionary<string, string> caseFolded, string avatarJson, Action<string> note)
    {
        (List<(string Attribute, HermiteCurve Curve)> floatChannels, float sampleRate, bool bakeXZ, bool bakeY,
            bool bakeOrientation) = ClipCurveBlob.ReadFloatChannels(clip.MetaJson, clip.Curves);
        if (!HumanoidClipGenericizer.HasMuscleChannel(floatChannels))
        {
            return;
        }
        AvatarMuscleReferential? referential = AvatarMuscleReferential.TryCreate(AvatarStatement.FromJson(avatarJson));
        if (referential is null)
        {
            note($"{clip.Name}: the avatar carries no human rig, so its muscle curves stay unsolved");
            return;
        }
        SolvedHumanoidPose? pose = HumanoidClipGenericizer.Solve(referential, floatChannels, sampleRate, bakeXZ, bakeY, bakeOrientation, goals: true);
        if (pose is null)
        {
            return;
        }
        string[] consumed = floatChannels
            .Select(channel => channel.Attribute)
            .Where(attribute => AvatarMuscleReferential.IsMuscleAttribute(attribute) || AvatarMuscleReferential.IsRootAttribute(attribute)
                || AvatarMuscleReferential.IsGoalAttribute(attribute))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        (string solvedMeta, byte[] solvedCurves) = ClipCurveBlob.BuildSolved(pose, consumed, bakeXZ, bakeY, bakeOrientation);
        (_, List<Channel> solved) = Parse(solvedMeta, solvedCurves);
        HashSet<string> goalJoints = new(AvatarMuscleReferential.GoalJoints, StringComparer.Ordinal);
        (_, int unmatched) = Repair(solved.Where(channel => !goalJoints.Contains(channel.Path)).ToList(), paths, suffixes, caseFolded);
        if (unmatched > 0)
        {
            note($"{clip.Name}: {unmatched} solved humanoid bone path(s) matched no bone of the target skeleton");
        }
        HashSet<string> consumedSet = new(consumed, StringComparer.Ordinal);
        channels.RemoveAll(channel => channel.Kind == "float" && channel.Attribute is not null && consumedSet.Contains(channel.Attribute));
        foreach (string kind in new[] { "rot", "pos" })
        {
            HashSet<string> solvedPaths = new(solved.Where(channel => channel.Kind == kind).Select(channel => channel.Path), StringComparer.Ordinal);
            channels.RemoveAll(channel => channel.Kind == kind && solvedPaths.Contains(channel.Path));
        }
        channels.AddRange(solved.Where(channel => channel.Kind is "rot" or "pos"));
    }
}
