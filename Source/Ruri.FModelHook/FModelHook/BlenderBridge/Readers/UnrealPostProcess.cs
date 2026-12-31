using AssetRipper.Import.Logging;
using CUE4Parse.MappingsProvider;
using CUE4Parse.UE4.Assets;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Component;
using CUE4Parse.UE4.Assets.Objects;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Objects.Engine;
using CUE4Parse.UE4.Objects.UObject;
using System.Globalization;
using System.Numerics;

namespace Ruri.FModelHook.BlenderBridge.Readers;

/// <summary>One view-independent post-process stack across the persistent world and its selected cells.</summary>
internal sealed class UnrealPostProcess(TypeMappings? mappings)
{
    internal readonly record struct Field(string Name, int Arity, Vector4 Value, int Sources);
    internal sealed record Result(List<Field> Fields, int Sources, int SkippedLocal, int FailedPackages, string Note);

    private enum Kind { Scalar, Tint, Multiply, Offset, Temperature, Exposure }
    private readonly record struct Setting(string Name, Kind Kind, Vector4 Default);
    private sealed record Volume(float Priority, float Weight, Dictionary<Setting, Vector4> Overrides);

    private static readonly Setting[] Settings = Defaults().ToArray();
    private readonly HashSet<UObject> seen = new(ReferenceEqualityComparer.Instance);
    private readonly List<Volume> volumes = [];
    private int skippedLocal;
    private int failedPackages;
    private int failedObjects;
    private string? firstFailure;

    // UE 5.4 FPostProcessSettings, with the engine's default exposure bias and
    // non-extended histogram range. Project-specific console overrides are not serialized here.
    private static IEnumerable<Setting> Defaults()
    {
        static Setting Scalar(string name, float value) => new(name, Kind.Scalar, new Vector4(value, 0, 0, 0));
        yield return Scalar("BloomIntensity", 0.675f);
        yield return Scalar("BloomThreshold", -1);
        yield return new("SceneColorTint", Kind.Tint, Vector4.One);
        yield return Scalar("VignetteIntensity", 0.4f);
        yield return Scalar("WhiteTemp", 6500);
        yield return Scalar("WhiteTint", 0);
        yield return new("TemperatureType", Kind.Temperature, Vector4.Zero);
        foreach (string range in new[] { "", "Shadows", "Midtones", "Highlights" })
        {
            foreach (string control in new[] { "Saturation", "Contrast", "Gamma", "Gain" })
            {
                yield return new("Color" + control + range, Kind.Multiply, Vector4.One);
            }
            yield return new("ColorOffset" + range, Kind.Offset, Vector4.Zero);
        }
        yield return Scalar("ColorCorrectionShadowsMax", 0.09f);
        yield return Scalar("ColorCorrectionHighlightsMin", 0.5f);
        yield return Scalar("ColorCorrectionHighlightsMax", 1);
        yield return Scalar("ToneCurveAmount", 1);
        yield return Scalar("FilmSlope", 0.88f);
        yield return Scalar("FilmToe", 0.55f);
        yield return Scalar("FilmShoulder", 0.26f);
        yield return Scalar("FilmBlackClip", 0);
        yield return Scalar("FilmWhiteClip", 0.04f);
        yield return Scalar("ExpandGamut", 1);
        yield return Scalar("BlueCorrection", 0.6f);
        yield return new("AutoExposureMethod", Kind.Exposure, Vector4.Zero);
        yield return Scalar("AutoExposureBias", 1);
        yield return Scalar("AutoExposureLowPercent", 10);
        yield return Scalar("AutoExposureHighPercent", 90);
        yield return Scalar("HistogramLogMin", -8);
        yield return Scalar("HistogramLogMax", 4);
    }

    internal static Result Read(UnrealFileProvider provider, string world, IEnumerable<string> seeds)
    {
        UnrealPostProcess reader = new(provider.MappingsForGame);
        HashSet<string> packages = new(StringComparer.OrdinalIgnoreCase);
        foreach (string path in seeds.Prepend(world))
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }
            try
            {
                string key = UnrealDataTables.Key(provider, path);
                if (!packages.Add(key))
                {
                    continue;
                }
                if (provider.LoadPackage(provider[key]) is not AbstractUePackage package)
                {
                    throw new InvalidDataException("No package exports.");
                }
                reader.Collect(package, key);
            }
            catch (Exception exception)
            {
                reader.failedPackages++;
                reader.Report(path, exception);
            }
        }
        return reader.Blend();
    }

    private void Report(string path, Exception exception)
    {
        firstFailure ??= $"{path}: {exception.Message}";
        Logger.Warning(LogCategory.Import, $"[Unreal] post grading {path}: {exception.GetType().Name}: {exception.Message}");
    }

    private bool Is(ResolvedObject? type, string name)
    {
        // A generated class can name its superclass in the export map alone.
        HashSet<ResolvedObject> visited = new(ReferenceEqualityComparer.Instance);
        for (; type is not null && visited.Add(type); type = type.Super)
        {
            if (UnrealClasses.IsA(type.Name.Text, name, mappings))
            {
                return true;
            }
        }
        return false;
    }

    private void Collect(AbstractUePackage package, string key)
    {
        // Native default subobjects need not appear in either component array.
        // Index only post components and only visit those owned by a placed actor.
        Dictionary<string, List<int>> native = new(StringComparer.Ordinal);
        List<int> worlds = [];
        for (int slot = 0; slot < package.ExportMapLength; slot++)
        {
            ResolvedObject? header = package.ResolvePackageIndex(new FPackageIndex(package, slot + 1));
            if (header?.Class is not { } type)
            {
                continue;
            }
            if (type.Name.Text == "World")
            {
                worlds.Add(slot);
            }
            else if (Is(type, "PostProcessComponent") && header.Outer is { } owner)
            {
                string path = owner.GetPathName();
                if (!native.TryGetValue(path, out List<int>? slots))
                {
                    native.Add(path, slots = []);
                }
                slots.Add(slot);
            }
        }
        if (worlds.Count == 0)
        {
            throw new InvalidDataException("No world export.");
        }
        void FailedActor(Exception exception)
        {
            failedObjects++;
            Report(key, exception);
        }
        foreach (int slot in worlds)
        {
            UWorld world = (UWorld)package.ExportsLazy[slot].Value;
            foreach (UObject actor in UnrealSceneGraph.Actors(world, key, FailedActor))
            {
                try
                {
                    if (Is(actor.Class, "PostProcessVolume"))
                    {
                        Add(actor, null);
                    }
                    foreach (USceneComponent component in UnrealSceneGraph.Components(actor, UnrealSceneGraph.Root(actor)))
                    {
                        if (Is(component.Class, "PostProcessComponent"))
                        {
                            Add(component, actor);
                        }
                    }
                    if (native.Count != 0 && native.TryGetValue(actor.GetPathName(), out List<int>? slots))
                    {
                        foreach (int index in slots)
                        {
                            Add(package.ExportsLazy[index].Value, actor);
                        }
                    }
                }
                catch (Exception exception)
                {
                    FailedActor(exception);
                }
            }
        }
    }

    // Cooked instances and nested Settings both serialize deltas. Walk the
    // archetype first, then class defaults, keeping the nearest value per tag.
    private static IEnumerable<UObject> Layers(UObject source)
    {
        HashSet<UObject> visited = new(ReferenceEqualityComparer.Instance);
        for (UObject? item = source; item is not null && visited.Add(item); item = item.Template?.Object?.Value)
        {
            yield return item;
        }
        HashSet<ResolvedObject> classes = new(ReferenceEqualityComparer.Instance);
        for (ResolvedObject? type = source.Class; type is not null && classes.Add(type); type = type.Super)
        {
            if (type.Object?.Value is UClass definition && definition.ClassDefaultObject?.Load() is { } defaults
                && visited.Add(defaults))
            {
                yield return defaults;
            }
        }
    }

    private static T Property<T>(IEnumerable<UObject> layers, string name, T fallback)
    {
        foreach (UObject layer in layers)
        {
            if (layer.TryGetValue(out T value, name))
            {
                return value;
            }
        }
        return fallback;
    }

    private void Add(UObject source, UObject? owner)
    {
        if (!seen.Add(source))
        {
            return;
        }
        UObject[] layers = Layers(source).ToArray();
        float weight = Property(layers, "BlendWeight", 1f);
        if (!Property(layers, "bEnabled", true) || !(weight > 0))
        {
            return;
        }
        bool unbound = Property(layers, "bUnbound", owner is not null);
        if (owner is not null)
        {
            if (!Property(layers, "bVisible", true) || Property(layers, "bHiddenInGame", false)
                || Property(Layers(owner), "bHidden", false))
            {
                return;
            }
            if (!unbound)
            {
                UObject? parent = Property<FPackageIndex?>(layers, "AttachParent", null)?.Load();
                unbound = !Is(parent?.Class, "ShapeComponent");
            }
        }
        if (!unbound)
        {
            skippedLocal++;
            return;
        }

        Dictionary<string, object?> settings = new(StringComparer.Ordinal);
        foreach (UObject layer in layers)
        {
            if (layer.GetOrDefault<FStructFallback>("Settings") is not { } stated)
            {
                continue;
            }
            foreach (FPropertyTag tag in stated.Properties)
            {
                object? value = tag.Tag?.GenericValue;
                settings.TryAdd(tag.Name.Text, value is FScriptStruct structure ? structure.StructType : value);
            }
        }
        Dictionary<Setting, Vector4> overrides = [];
        foreach (Setting setting in Settings)
        {
            if (settings.GetValueOrDefault("bOverride_" + setting.Name) is true)
            {
                // A true mask can itself be the only delta when the value is the default.
                overrides[setting] = settings.TryGetValue(setting.Name, out object? value)
                    ? Decode(setting.Kind, value) : setting.Default;
            }
        }
        volumes.Add(new Volume(Property(layers, "Priority", 0f), Math.Clamp(weight, 0f, 1f), overrides));
    }

    private static Vector4 Decode(Kind kind, object? raw)
    {
        if (kind is Kind.Temperature or Kind.Exposure)
        {
            string name = raw is FName token ? token.Text : Convert.ToString(raw, CultureInfo.InvariantCulture) ?? "";
            int index = (kind, name[(name.LastIndexOf(':') + 1)..]) switch
            {
                (Kind.Temperature, "TEMP_WhiteBalance" or "WhiteBalance" or "0") => 0,
                (Kind.Temperature, "TEMP_ColorTemperature" or "ColorTemperature" or "1") => 1,
                (Kind.Exposure, "AEM_Histogram" or "Histogram" or "0") => 0,
                (Kind.Exposure, "AEM_Basic" or "Basic" or "1") => 1,
                (Kind.Exposure, "AEM_Manual" or "Manual" or "2") => 2,
                _ => throw new InvalidDataException($"Unknown {kind} method '{name}'."),
            };
            return new Vector4(index, 0, 0, 0);
        }
        return raw switch
        {
            FLinearColor c => new Vector4(c.R, c.G, c.B, c.A),
            FVector4 v => new Vector4(v.X, v.Y, v.Z, v.W),
            TIntVector4<float> v => new Vector4(v.X, v.Y, v.Z, v.W),
            TIntVector4<double> v => new Vector4((float)v.X, (float)v.Y, (float)v.Z, (float)v.W),
            IConvertible value when kind == Kind.Scalar => new Vector4(value.ToSingle(CultureInfo.InvariantCulture), 0, 0, 0),
            _ => throw new InvalidDataException($"Invalid post-process {kind} value."),
        };
    }

    private Result Blend()
    {
        // OrderBy is stable. Equal priorities follow discovery order across packages.
        Dictionary<Setting, (Vector4 Value, int Count)> blended = [];
        foreach (Volume volume in volumes.OrderBy(volume => volume.Priority))
        {
            foreach ((Setting setting, Vector4 source) in volume.Overrides)
            {
                (Vector4 current, int count) = blended.GetValueOrDefault(setting, (setting.Default, 0));
                Vector4 next = setting.Kind is Kind.Temperature or Kind.Exposure
                    ? source : Vector4.Lerp(current, source, volume.Weight);
                blended[setting] = (next, count + 1);
            }
        }
        List<Field> fields = [];
        foreach ((Setting setting, (Vector4 value, int count)) in blended)
        {
            // The fourth channel is a master control, applied once after all four channels blend.
            Vector4 rgb = setting.Kind switch
            {
                Kind.Multiply => value * value.W,
                Kind.Offset => value + new Vector4(value.W),
                _ => value,
            };
            rgb.W = 0;
            int arity = setting.Kind is Kind.Multiply or Kind.Offset or Kind.Tint ? 3 : 1;
            fields.Add(new Field(setting.Name, arity, rgb, count));
        }
        List<string> notes = [];
        if (fields.Count == 0)
        {
            notes.Add(volumes.Count == 0 ? "No enabled global volumes." : "No supported fields overridden.");
        }
        if (failedObjects > 0)
        {
            notes.Add($"{failedObjects} actor(s) could not be read.");
        }
        if (firstFailure is not null)
        {
            notes.Add(firstFailure);
        }
        return new Result(fields, volumes.Count, skippedLocal, failedPackages, string.Join(" ", notes));
    }
}
