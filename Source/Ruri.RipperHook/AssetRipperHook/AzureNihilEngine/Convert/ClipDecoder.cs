using System.Numerics;
using AssetRipper.Assets;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Classes.ClassID_90;
using AssetRipper.SourceGenerated.Subclasses.FloatCurve;
using AssetRipper.SourceGenerated.Subclasses.QuaternionCurve;
using AssetRipper.SourceGenerated.Subclasses.Vector3Curve;
using Ruri.RipperHook.BlenderBridge;
using Ruri.RipperHook.Humanoid;

namespace Ruri.RipperHook.AzureNihilEngine;

internal static class ClipDecoder
{
    private const int ZxyRotationOrder = 4;
    private const int UnweightedMode = 0;
    private const int SpanLimit = 6;
    private const string Step = "Step";
    private const string Cubic = "Cubic";
    private const string Linear = "Linear";

    private sealed record Key(float Time, float[] Value, float[] In, float[] Out, bool Weighted);

    private readonly record struct Segments(int Step, int Smooth, int Partial);

    private readonly record struct Settings(float StartTime, float StopTime, bool LoopTime, bool BakePositionXz, bool BakePositionY, bool BakeOrientation, string? RootOffsets);

    private sealed class State
    {
        public int Curves { get; set; }

        public bool Deferred { get; set; }

        public bool Refused { get; set; }
    }

    public static ObjectValue? Decode(IAnimationClip clip, ReferenceResolver references, GapReport gaps, string file)
    {
        string where = $"{file}: {clip.Name}";
        gaps.Add(GapCategories.ClipPlan, "clips read", where);
        CountEulerCurves(clip, gaps, where);
        if (clip.PPtrCurves_C74.Count > 0 || clip.CompressedRotationCurves_C74.Count > 0)
        {
            gaps.Add(GapCategories.ClipRefused, clip.PPtrCurves_C74.Count > 0 ? "clip has PPtr curves" : "clip has compressed rotation curves", where);
            return null;
        }
        Settings settings = SettingsOf(clip);
        SolvedHumanoidPose? pose = null;
        if (HumanoidClipGenericizer.HasMuscleCurves(clip) && !TrySolve(clip, settings, gaps, where, out pose))
        {
            return null;
        }
        ArrayValue curves = new();
        State state = new();
        HashSet<string> solved = new(StringComparer.Ordinal);
        if (pose is not null)
        {
            AddPose(curves, state, gaps, where, pose, solved, FirstInfinity(clip));
        }
        foreach (IVector3Curve curve in clip.PositionCurves_C74)
        {
            if (pose is null || !solved.Contains($"Translation:{curve.Path.String}"))
            {
                AddCurve(curves, state, gaps, where, "Translation", "Float3", 3, curve.Path.String, KeysOf(curve), curve.Curve.PreInfinity, curve.Curve.PostInfinity, null);
            }
        }
        foreach (IQuaternionCurve curve in clip.RotationCurves_C74)
        {
            if (pose is null || !solved.Contains($"Rotation:{curve.Path.String}"))
            {
                AddCurve(curves, state, gaps, where, "Rotation", "Quaternion", 4, curve.Path.String, KeysOf(curve), curve.Curve.PreInfinity, curve.Curve.PostInfinity, null);
            }
        }
        foreach (IVector3Curve curve in clip.ScaleCurves_C74)
        {
            AddCurve(curves, state, gaps, where, "Scale", "Float3", 3, curve.Path.String, KeysOf(curve), curve.Curve.PreInfinity, curve.Curve.PostInfinity, null);
        }
        foreach (IVector3Curve curve in clip.EulerCurves_C74)
        {
            if (curve.Curve.RotationOrder != ZxyRotationOrder)
            {
                gaps.Add(GapCategories.ClipRefused, "euler curve whose rotation order is not ZXY", $"{where}: {curve.Path.String} ({curve.Curve.RotationOrder})");
                state.Refused = true;
                continue;
            }
            AddCurve(curves, state, gaps, where, "EulerRotation", "Float3", 3, curve.Path.String, KeysOf(curve), curve.Curve.PreInfinity, curve.Curve.PostInfinity, null);
        }
        foreach (IFloatCurve curve in clip.FloatCurves_C74)
        {
            string attribute = curve.Attribute.String;
            if (pose is not null && (AvatarMuscleReferential.IsMuscleAttribute(attribute) || AvatarMuscleReferential.IsRootAttribute(attribute)))
            {
                continue;
            }
            if (pose is not null && AvatarMuscleReferential.IsGoalAttribute(attribute))
            {
                gaps.Add(GapCategories.ClipPlan, ClipAvatars.UsesIk(clip) ? "humanoid IK goal curves dropped, clip reached by an IK-enabled state or layer" : "humanoid IK goal curves dropped, clip reached by no IK-enabled state or layer", $"{where}: {attribute}");
                continue;
            }
            string className = ClipCurveBlob.NativeClassName(curve.ClassID) ?? curve.ClassID.ToString();
            IMonoScript? script = curve.Script.TryGetAsset(clip.Collection, out IMonoScript? found) ? found : null;
            (string? component, string[]? members) = ClipCurveBlob.EngineProperty(script, ClipCurveBlob.NativeClassName(curve.ClassID), attribute);
            ObjectValue property = new();
            property.Add("className", ScalarValue.FromText(script is null ? className : $"{script.Namespace.String}.{script.ClassName_R.String}"));
            property.Add("attribute", ScalarValue.FromText(attribute));
            if (component is not null && members is { Length: 1 })
            {
                property.Add("component", ScalarValue.FromText(component));
                property.Add("member", ScalarValue.FromText(members[0]));
            }
            else
            {
                gaps.Add(GapCategories.ClipPlan, "float curve without an engine component and member", $"{className}.{attribute}");
            }
            AddCurve(curves, state, gaps, where, null, "Float", 1, curve.Path.String, KeysOf(curve), curve.Curve.PreInfinity, curve.Curve.PostInfinity, property);
        }
        if (state.Refused || state.Deferred)
        {
            if (state.Deferred)
            {
                gaps.Add(GapCategories.ClipPlan, "clip held back: a curve mixes step and smooth segments", where);
            }
            return null;
        }
        ObjectValue result = new();
        result.Add("sampleRate", ScalarValue.FromSingle(clip.SampleRate_C74));
        result.Add("startTime", ScalarValue.FromSingle(settings.StartTime));
        result.Add("stopTime", ScalarValue.FromSingle(settings.StopTime));
        result.Add("loopTime", ScalarValue.FromBoolean(settings.LoopTime));
        result.Add("curves", curves);
        ArrayValue events = new();
        foreach (var animationEvent in clip.Events_C74)
        {
            ObjectValue row = new();
            row.Add("time", ScalarValue.FromSingle(animationEvent.Time));
            row.Add("functionName", ScalarValue.FromText(animationEvent.FunctionName.String));
            row.Add("stringParameter", ScalarValue.FromText(animationEvent.Data.String));
            row.Add("floatParameter", ScalarValue.FromSingle(animationEvent.FloatParameter));
            row.Add("intParameter", ScalarValue.FromInteger(animationEvent.IntParameter));
            row.Add("messageOptions", ScalarValue.FromInteger(animationEvent.MessageOptions));
            var pointer = animationEvent.ObjectReferenceParameter;
            row.Add("objectReference", pointer.PathID == 0 ? NullValue.Instance : references.Resolve(clip.Collection, pointer.FileID, pointer.PathID, typeof(IUnityObjectBase), where));
            events.Items.Add(row);
        }
        if (events.Items.Count > 0)
        {
            result.Add("events", events);
        }
        gaps.Add(GapCategories.ClipPlan, pose is null ? "clips written" : "humanoid clips written", where);
        gaps.Add(GapCategories.ClipPlan, "curves written", null, state.Curves);
        return result;
    }

    private static void CountEulerCurves(IAnimationClip clip, GapReport gaps, string where)
    {
        foreach (IVector3Curve curve in clip.EulerCurves_C74)
        {
            gaps.Add(GapCategories.ClipPlan, $"euler curve rotation order {curve.Curve.RotationOrder}", where);
            gaps.Add(GapCategories.ClipPlan, SkeletonPlans.IsJointPath(curve.Path.String) ? "euler curve targeting a bone (path is a joint of some skeleton)" : "euler curve targeting an entity", $"{where}: {curve.Path.String}");
        }
    }

    private static Settings SettingsOf(IAnimationClip clip)
    {
        if (clip.MuscleClip_C74 is { } constant)
        {
            string? offsets = constant.Level != 0f || constant.OrientationOffsetY != 0f || constant.CycleOffset != 0f || constant.Mirror
                ? $"level {constant.Level}, orientation offset {constant.OrientationOffsetY}, cycle offset {constant.CycleOffset}, mirror {constant.Mirror}"
                : null;
            return new Settings(constant.StartTime, constant.StopTime, constant.LoopTime, constant.LoopBlendPositionXZ, constant.LoopBlendPositionY, constant.LoopBlendOrientation, offsets);
        }
        if (clip.MuscleClipInfo_C74 is { } info)
        {
            return new Settings(info.StartTime, info.StopTime, info.LoopTime, info.LoopBlendPositionXZ, info.LoopBlendPositionY, info.LoopBlendOrientation, null);
        }
        return new Settings(0f, 0f, false, true, true, true, null);
    }

    private static bool TrySolve(IAnimationClip clip, Settings settings, GapReport gaps, string where, out SolvedHumanoidPose? pose)
    {
        pose = null;
        IReadOnlyList<IAvatar> avatars = ClipAvatars.Of(clip);
        if (avatars.Count != 1)
        {
            gaps.Add(GapCategories.ClipPlan, $"humanoid clip held back, avatars: {avatars.Count}", $"{where} ({string.Join(", ", avatars.Select(static avatar => avatar.GetBestName()))})");
            return false;
        }
        if (settings.RootOffsets is not null)
        {
            gaps.Add(GapCategories.ClipPlan, "humanoid clip held back: root offsets the solver does not apply", $"{where} ({settings.RootOffsets})");
            return false;
        }
        AvatarMuscleReferential? referential = AvatarMuscleReferential.TryCreate(avatars[0]);
        if (referential is null)
        {
            gaps.Add(GapCategories.ClipRefused, "humanoid clip whose avatar has no muscle rig", $"{where} ({avatars[0].GetBestName()})");
            return false;
        }
        pose = HumanoidClipGenericizer.Solve(referential, HumanoidClipGenericizer.CollectMuscleChannels(clip), clip.SampleRate_C74, settings.BakePositionXz, settings.BakePositionY, settings.BakeOrientation);
        if (pose is null)
        {
            gaps.Add(GapCategories.ClipRefused, "humanoid clip without a solvable pose", $"{where} ({avatars[0].GetBestName()})");
            return false;
        }
        return true;
    }

    private static (int Pre, int Post) FirstInfinity(IAnimationClip clip)
    {
        IFloatCurve? first = clip.FloatCurves_C74.FirstOrDefault(static curve => AvatarMuscleReferential.IsMuscleAttribute(curve.Attribute.String));
        return first is null ? (0, 0) : (first.Curve.PreInfinity, first.Curve.PostInfinity);
    }

    private static void AddPose(ArrayValue curves, State state, GapReport gaps, string where, SolvedHumanoidPose pose, HashSet<string> solved, (int Pre, int Post) infinity)
    {
        float[] times = Enumerable.Range(0, pose.FrameCount).Select(frame => frame / pose.SampleRate).ToArray();
        foreach ((string path, Quaternion[] rotations) in pose.BoneRotations)
        {
            AddSampled(curves, state, gaps, "Rotation", "Quaternion", 4, path, times, rotations.SelectMany(static value => new[] { value.X, value.Y, value.Z, value.W }), infinity);
            solved.Add($"Rotation:{path}");
        }
        if (pose.HipsPositions is { } hips)
        {
            AddSampled(curves, state, gaps, "Translation", "Float3", 3, hips.Path, times, hips.Positions.SelectMany(static value => new[] { value.X, value.Y, value.Z }), infinity);
            solved.Add($"Translation:{hips.Path}");
        }
        if (pose.Motion is { } motion)
        {
            AddSampled(curves, state, gaps, "Translation", "Float3", 3, string.Empty, times, motion.Positions.SelectMany(static value => new[] { value.X, value.Y, value.Z }), infinity);
            AddSampled(curves, state, gaps, "Rotation", "Quaternion", 4, string.Empty, times, motion.Rotations.SelectMany(static value => new[] { value.X, value.Y, value.Z, value.W }), infinity);
            solved.Add("Translation:");
            solved.Add("Rotation:");
        }
    }

    private static void AddSampled(ArrayValue curves, State state, GapReport gaps, string evaluator, string valueKind, int width, string path, float[] times, IEnumerable<float> values, (int Pre, int Post) infinity)
    {
        ObjectValue curve = new();
        curve.Add("target", ScalarValue.FromText(path));
        curve.Add("evaluator", ScalarValue.FromText(evaluator));
        curve.Add("interpolation", ScalarValue.FromText(Linear));
        curve.Add("valueKind", ScalarValue.FromText(valueKind));
        curve.Add("width", ScalarValue.FromInteger(width));
        curve.Add("preInfinity", ScalarValue.FromInteger(infinity.Pre));
        curve.Add("postInfinity", ScalarValue.FromInteger(infinity.Post));
        curve.Add("times", EngineValues.Singles(times));
        curve.Add("values", EngineValues.Singles(values));
        curves.Items.Add(curve);
        state.Curves++;
        gaps.Add(GapCategories.ClipPlan, $"curves by interpolation: {Linear}", null);
    }

    private static void AddCurve(ArrayValue curves, State state, GapReport gaps, string where, string? evaluator, string valueKind, int width, string path, List<Key> keys, int preInfinity, int postInfinity, ObjectValue? property)
    {
        if (keys.Exists(static key => key.Weighted))
        {
            gaps.Add(GapCategories.ClipRefused, "curve with weighted tangents", $"{where}: {path}");
            state.Refused = true;
            return;
        }
        (string? interpolation, Segments segments) = InterpolationOf(keys, width);
        if (interpolation is null)
        {
            state.Deferred = true;
            gaps.Add(GapCategories.ClipPlan, "curve that mixes step and smooth segments", $"{where}: {path} ({evaluator ?? LabelOf(property)}; step {segments.Step}, smooth {segments.Smooth}, partial lanes {segments.Partial}; smooth {SmoothSpans(keys)})");
            return;
        }
        ObjectValue curve = new();
        curve.Add("target", ScalarValue.FromText(path));
        if (evaluator is not null)
        {
            curve.Add("evaluator", ScalarValue.FromText(evaluator));
        }
        if (property is not null)
        {
            foreach (KeyValuePair<string, Value> field in property.Fields)
            {
                curve.Add(field.Key, field.Value);
            }
        }
        curve.Add("interpolation", ScalarValue.FromText(interpolation));
        curve.Add("valueKind", ScalarValue.FromText(valueKind));
        curve.Add("width", ScalarValue.FromInteger(width));
        curve.Add("preInfinity", ScalarValue.FromInteger(preInfinity));
        curve.Add("postInfinity", ScalarValue.FromInteger(postInfinity));
        List<float> times = new(keys.Count);
        List<float> values = new(keys.Count * width * (interpolation == Cubic ? 3 : 1));
        foreach (Key key in keys)
        {
            times.Add(key.Time);
            if (interpolation == Cubic)
            {
                values.AddRange(Finite(key.In));
            }
            values.AddRange(key.Value);
            if (interpolation == Cubic)
            {
                values.AddRange(Finite(key.Out));
            }
        }
        curve.Add("times", EngineValues.Singles(times));
        curve.Add("values", EngineValues.Singles(values));
        curves.Items.Add(curve);
        state.Curves++;
        gaps.Add(GapCategories.ClipPlan, $"curves by interpolation: {interpolation}", null);
    }

    private static string SmoothSpans(List<Key> keys)
    {
        List<string> spans = new();
        for (int index = 0; index + 1 < keys.Count && spans.Count < SpanLimit; index++)
        {
            if (!float.IsInfinity(keys[index].Out[0]) && !float.IsInfinity(keys[index + 1].In[0]))
            {
                spans.Add($"{keys[index].Time:R}->{keys[index + 1].Time:R} value {keys[index].Value[0]:R}->{keys[index + 1].Value[0]:R}");
            }
        }
        return string.Join(", ", spans);
    }

    private static string LabelOf(ObjectValue? property)
    {
        return property is not null && property.TryGet("className", out Value? className) && className is ScalarValue { Kind: ScalarKind.Text } owner
            && property.TryGet("attribute", out Value? attribute) && attribute is ScalarValue { Kind: ScalarKind.Text } member
            ? $"{owner.Text}.{member.Text}"
            : "float";
    }

    private static IEnumerable<float> Finite(float[] slopes) => slopes.Select(static slope => float.IsFinite(slope) ? slope : 0f);

    private static (string? Interpolation, Segments Segments) InterpolationOf(List<Key> keys, int width)
    {
        if (keys.Count < 2)
        {
            return (Step, default);
        }
        int step = 0;
        int smooth = 0;
        int partial = 0;
        for (int index = 0; index + 1 < keys.Count; index++)
        {
            int infinite = 0;
            for (int lane = 0; lane < width; lane++)
            {
                infinite += float.IsInfinity(keys[index].Out[lane]) || float.IsInfinity(keys[index + 1].In[lane]) ? 1 : 0;
            }
            if (infinite == width)
            {
                step++;
            }
            else if (infinite == 0)
            {
                smooth++;
            }
            else
            {
                partial++;
            }
        }
        Segments segments = new(step, smooth, partial);
        return (partial > 0 ? null : step == 0 ? Cubic : smooth == 0 ? Step : null, segments);
    }

    private static List<Key> KeysOf(IVector3Curve curve)
    {
        List<Key> keys = new();
        foreach (var key in curve.Curve.Curve)
        {
            keys.Add(new Key(key.Time, [key.Value.X, key.Value.Y, key.Value.Z], [key.InSlope.X, key.InSlope.Y, key.InSlope.Z], [key.OutSlope.X, key.OutSlope.Y, key.OutSlope.Z], key.WeightedMode != UnweightedMode));
        }
        return keys;
    }

    private static List<Key> KeysOf(IQuaternionCurve curve)
    {
        List<Key> keys = new();
        foreach (var key in curve.Curve.Curve)
        {
            keys.Add(new Key(key.Time, [key.Value.X, key.Value.Y, key.Value.Z, key.Value.W], [key.InSlope.X, key.InSlope.Y, key.InSlope.Z, key.InSlope.W], [key.OutSlope.X, key.OutSlope.Y, key.OutSlope.Z, key.OutSlope.W], key.WeightedMode != UnweightedMode));
        }
        return keys;
    }

    private static List<Key> KeysOf(IFloatCurve curve)
    {
        List<Key> keys = new();
        foreach (var key in curve.Curve.Curve)
        {
            keys.Add(new Key(key.Time, [key.Value], [key.InSlope], [key.OutSlope], key.WeightedMode != UnweightedMode));
        }
        return keys;
    }
}
