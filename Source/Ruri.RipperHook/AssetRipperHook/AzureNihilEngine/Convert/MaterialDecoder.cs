using AssetRipper.Assets.Generics;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_27;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.ColorRGBAf;
using AssetRipper.SourceGenerated.Subclasses.FastPropertyName;
using AssetRipper.SourceGenerated.Subclasses.UnityPropertySheet;
using AssetRipper.SourceGenerated.Subclasses.UnityTexEnv;
using Ruri.RipperHook.BlenderBridge.Statements;

namespace Ruri.RipperHook.AzureNihilEngine;

internal static class MaterialDecoder
{
    private const string OneMinus = "OneMinus";
    private const string Multiply = "Multiply";
    private const int OpaqueQueue = 2000;
    private const int CutoutQueue = 2450;
    private const int TransparentQueue = 3000;

    public static ObjectValue? Decode(IMaterial material, ReferenceResolver references, GapReport gaps, string file)
    {
        string shaderName = UnityMaterials.ShaderNameOf(material.Shader_C21P);
        if (MaterialRules.Find(shaderName) is not { } rule)
        {
            gaps.Add(GapCategories.UnmappedClass, $"material shader {(shaderName.Length == 0 ? "(none)" : shaderName)}", $"{file}: {material.Name.String}");
            return null;
        }
        Dictionary<string, float[]> numbers = ReadNumbers(material.SavedProperties_C21);
        Dictionary<string, (ReferenceValue File, IUnityTexEnv Environment)> textures = ReadTextures(material, references, file);
        ObjectValue result = new();
        result.Add("shaderName", ScalarValue.FromText(rule.TargetShader));
        result.Add("renderQueueOverride", ScalarValue.FromInteger(Holds(rule.TransparentWhen, numbers) ? TransparentQueue : Holds(rule.CutoutWhen, numbers) ? CutoutQueue : OpaqueQueue));
        result.Add("instancingVariants", ScalarValue.FromBoolean(true));
        if (rule.Keywords.Length > 0)
        {
            result.Add("keywordsValue", EngineValues.Texts(rule.Keywords));
        }
        ArrayValue floats = new();
        ArrayValue colors = new();
        foreach (MaterialScalarRule row in rule.Scalars)
        {
            if (numbers.TryGetValue(row.Source, out float[]? source))
            {
                AddNumber(row.Target, Transformed(source, row), floats, colors, gaps, $"{file}: {material.Name.String}.{row.Target}");
            }
        }
        foreach (MaterialConstantRule row in rule.Constants)
        {
            AddNumber(row.Target, row.Values, floats, colors, gaps, $"{file}: {material.Name.String}.{row.Target}");
        }
        ArrayValue files = new();
        foreach (MaterialTextureRule row in rule.Textures)
        {
            if (!textures.TryGetValue(row.Source, out (ReferenceValue File, IUnityTexEnv Environment) texture) || texture.File.IsNull)
            {
                continue;
            }
            ObjectValue input = new();
            input.Add("name", ScalarValue.FromText(row.Target));
            input.Add("file", texture.File);
            input.Add("scale", EngineValues.Vector2(texture.Environment.Scale.X, texture.Environment.Scale.Y));
            input.Add("translation", EngineValues.Vector2(texture.Environment.Offset.X, texture.Environment.Offset.Y));
            files.Items.Add(input);
        }
        Add(result, "floatInputs", floats);
        Add(result, "colorInputs", colors);
        Add(result, "textureInputs", files);
        return result;
    }

    private static Dictionary<string, float[]> ReadNumbers(IUnityPropertySheet sheet)
    {
        Dictionary<string, float[]> numbers = new(StringComparer.Ordinal);
        if (sheet.Has_Ints())
        {
            foreach (AccessPairBase<Utf8String, int> pair in sheet.Ints)
            {
                numbers[pair.Key.String] = [pair.Value];
            }
        }
        if (sheet.Has_Floats_AssetDictionary_Utf8String_Single())
        {
            foreach (AccessPairBase<Utf8String, float> pair in sheet.Floats_AssetDictionary_Utf8String_Single)
            {
                numbers[pair.Key.String] = [pair.Value];
            }
        }
        else if (sheet.Has_Floats_AssetDictionary_FastPropertyName_Single())
        {
            foreach (AccessPairBase<FastPropertyName, float> pair in sheet.Floats_AssetDictionary_FastPropertyName_Single)
            {
                numbers[pair.Key.Name.String] = [pair.Value];
            }
        }
        if (sheet.Has_Colors_AssetDictionary_Utf8String_ColorRGBAf())
        {
            foreach (AccessPairBase<Utf8String, ColorRGBAf> pair in sheet.Colors_AssetDictionary_Utf8String_ColorRGBAf)
            {
                numbers[pair.Key.String] = [pair.Value.R, pair.Value.G, pair.Value.B, pair.Value.A];
            }
        }
        else if (sheet.Has_Colors_AssetDictionary_FastPropertyName_ColorRGBAf())
        {
            foreach (AccessPairBase<FastPropertyName, ColorRGBAf> pair in sheet.Colors_AssetDictionary_FastPropertyName_ColorRGBAf)
            {
                numbers[pair.Key.Name.String] = [pair.Value.R, pair.Value.G, pair.Value.B, pair.Value.A];
            }
        }
        return numbers;
    }

    private static Dictionary<string, (ReferenceValue File, IUnityTexEnv Environment)> ReadTextures(IMaterial material, ReferenceResolver references, string file)
    {
        Dictionary<string, (ReferenceValue File, IUnityTexEnv Environment)> textures = new(StringComparer.Ordinal);
        foreach ((Utf8String name, IUnityTexEnv environment) in material.GetTextureProperties())
        {
            if (references.Resolve(material.Collection, environment.Texture.FileID, environment.Texture.PathID, typeof(ITexture), $"{file}: {material.Name.String}.{name.String}.m_Texture") is ReferenceValue reference)
            {
                textures[name.String] = (reference, environment);
            }
        }
        return textures;
    }

    private static float[] Transformed(float[] source, MaterialScalarRule row)
    {
        float[] values = (float[])source.Clone();
        if (row.Transform == OneMinus)
        {
            values[0] = 1f - values[0];
        }
        else if (row.Transform == Multiply)
        {
            for (int component = 0; component < values.Length; component++)
            {
                values[component] *= row.Constant;
            }
        }
        return values;
    }

    private static void AddNumber(string target, float[] values, ArrayValue floats, ArrayValue colors, GapReport gaps, string where)
    {
        ObjectValue row = new();
        row.Add("name", ScalarValue.FromText(target));
        switch (values.Length)
        {
            case 1:
                row.Add("value", ScalarValue.FromSingle(values[0]));
                floats.Items.Add(row);
                break;
            case 3:
                row.Add("value", EngineValues.Vector4(values[0], values[1], values[2], 0));
                colors.Items.Add(row);
                break;
            case 4:
                row.Add("value", EngineValues.Vector4(values[0], values[1], values[2], values[3]));
                colors.Items.Add(row);
                break;
            default:
                gaps.Add(GapCategories.ShapeMismatch, $"material property {target} has {values.Length} components, only 1, 3 and 4 are supported", where);
                break;
        }
    }

    private static bool Holds(MaterialCondition? condition, Dictionary<string, float[]> numbers)
    {
        if (condition is null || condition.Source.Length == 0 || !numbers.TryGetValue(condition.Source, out float[]? values) || values.Length == 0)
        {
            return false;
        }
        float value = values[0];
        return condition.Compare switch
        {
            "Equal" => value == condition.Value,
            "NotEqual" => value != condition.Value,
            "Greater" => value > condition.Value,
            "GreaterOrEqual" => value >= condition.Value,
            "Less" => value < condition.Value,
            _ => value <= condition.Value,
        };
    }

    private static void Add(ObjectValue result, string field, ArrayValue rows)
    {
        if (rows.Items.Count > 0)
        {
            result.Add(field, rows);
        }
    }
}
