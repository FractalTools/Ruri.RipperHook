using System.Reflection;
using System.Text.Json;

namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed class MaterialRules
{
    private const string ResourceName = "AzureNihilEngineMaterials.json";

    private static readonly Lazy<Dictionary<string, MaterialRule>> BySourceShader = new(Load);

    public MaterialRule[] Mappings { get; init; } = [];

    public static MaterialRule? Find(string sourceShader)
    {
        return BySourceShader.Value.GetValueOrDefault(sourceShader);
    }

    private static Dictionary<string, MaterialRule> Load()
    {
        Assembly assembly = typeof(MaterialRules).Assembly;
        using Stream stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new FileNotFoundException($"[AzureNihilEngine] {ResourceName} is not embedded in {assembly.GetName().Name}.");
        MaterialRules rules = JsonSerializer.Deserialize<MaterialRules>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException($"[AzureNihilEngine] {ResourceName} holds no material rules.");
        return rules.Mappings.ToDictionary(static rule => rule.SourceShader, StringComparer.Ordinal);
    }
}

internal sealed class MaterialRule
{
    public string SourceShader { get; init; } = string.Empty;

    public string TargetShader { get; init; } = string.Empty;

    public MaterialTextureRule[] Textures { get; init; } = [];

    public MaterialScalarRule[] Scalars { get; init; } = [];

    public MaterialConstantRule[] Constants { get; init; } = [];

    public string[] Keywords { get; init; } = [];

    public MaterialCondition? TransparentWhen { get; init; }

    public MaterialCondition? CutoutWhen { get; init; }
}

internal sealed class MaterialTextureRule
{
    public string Source { get; init; } = string.Empty;

    public string Target { get; init; } = string.Empty;
}

internal sealed class MaterialScalarRule
{
    public string Source { get; init; } = string.Empty;

    public string Target { get; init; } = string.Empty;

    public string Transform { get; init; } = string.Empty;

    public float Constant { get; init; }
}

internal sealed class MaterialConstantRule
{
    public string Target { get; init; } = string.Empty;

    public float[] Values { get; init; } = [];
}

internal sealed class MaterialCondition
{
    public string Source { get; init; } = string.Empty;

    public string Compare { get; init; } = string.Empty;

    public float Value { get; init; }
}
