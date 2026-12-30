using CUE4Parse.FileProvider;
using CUE4Parse.UE4.Assets.Exports.Material;
using CUE4Parse.UE4.Shaders;
using Newtonsoft.Json;
using Ruri.ShaderTools;
using Ruri.ShaderTools.Pipeline.Frontend;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace Ruri.FModelHook.ShaderDecompiler.Semantics;

/// <summary>
/// The parts each texture slot and each uniform field of a material play, read off the
/// material's own compiled base pass: the inline shader map names the pass's pixel shader, the
/// shipped shader library holds its bytecode, the decompiler's front end turns that into
/// SPIR-V, and a per-channel taint from the pass's GBuffer outputs back to the sampled textures
/// and the loaded uniform lanes says which slot channel or field lane feeds base colour,
/// normal, metallic, specular, roughness, occlusion, emissive (scene colour and nothing the
/// GBuffer holds) or the opacity mask (what decides a discard). The material's uniform-buffer
/// layout names each texture binding as the slot it is; a slot that is no parameter carries
/// the null name and is known by the referenced texture it samples. The material's constant
/// buffer is read through the decompiler's preshader reader, which states each field's offset
/// and the program computing it, so a field's value follows any instance's parameters. The
/// GBuffer targets are the deferred base pass's: scene colour, then normal (octahedral in the
/// first two channels), then metallic, specular, roughness, then base colour with occlusion in
/// alpha -- BasePassPixelShader.usf and DeferredShadingCommon.ush state that order. Results
/// are kept per shader map, which an instance without a static permutation of its own shares
/// with its parent.
/// </summary>
public sealed class MaterialSemanticsResolver : IDisposable
{
    private const string BasePassPixelShaderPrefix = "TBasePassPS";
    private const string BasePassPixelShaderFragment = "BasePassPS";
    private const string MaterialPrefix = "Material_";
    private const string MaterialBufferName = "Material";
    private const int SceneColorTarget = 0;
    private const int NormalTarget = 1;
    private const int SurfaceTarget = 2;
    private const int BaseColorTarget = 3;
    private const int MetallicChannel = 0;
    private const int SpecularChannel = 1;
    private const int RoughnessChannel = 2;
    private const int OcclusionChannel = 3;
    private const int OpacityChannel = 3;
    private const int ColorChannels = 3;
    private const int NormalChannels = 2;
    private const int SampleWidth = 4;
    private const int LaneBytes = 4;
    private static readonly IReadOnlySet<int> EmptyChannels = new HashSet<int>();

    private readonly record struct EvaluatedPass(
        int ShaderIndex,
        ShaderBinaryFormat Format,
        bool HasRuntimeMetadata,
        SymbolReading Reading,
        SpirvTaint Taint,
        int MaterialBuffer,
        bool IsDeferred,
        int Score);

    private readonly AbstractFileProvider provider;
    private readonly Action<string> log;
    private readonly Action<string> trace;
    private readonly Lazy<ShaderMapCatalog> catalog;
    private readonly ConcurrentDictionary<string, Lazy<MaterialSemantics>> byShaderMap = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> reportedStatuses = new(StringComparer.Ordinal);

    /// <summary>What one reading of a map's symbols yields: the named bindings, the layout that named them, the preshader fields of the material buffer, and the expression set they came from.</summary>
    private readonly record struct SymbolReading(SerializedProgramData Symbols, MaterialUniformBufferLayout? Layout, IReadOnlyList<PreshaderField> Fields, PreshaderInputs? Preshaders);

    /// <param name="log">Where library loads and each distinct failure go.</param>
    /// <param name="trace">Where every shader map read is described binding by binding.</param>
    public MaterialSemanticsResolver(AbstractFileProvider provider, Action<string> log, Action<string> trace)
    {
        this.provider = provider ?? throw new ArgumentNullException(nameof(provider));
        this.log = log ?? throw new ArgumentNullException(nameof(log));
        this.trace = trace ?? throw new ArgumentNullException(nameof(trace));
        catalog = new Lazy<ShaderMapCatalog>(() => ShaderMapCatalog.For(provider), LazyThreadSafetyMode.ExecutionAndPublication);
        string engineFacts = ShaderSourceRequest.DefaultEngineUbMetadataDirectory;
        string cookedWith = provider.Versions.Game.ToString();
        MaterialConstantBufferReader.Opcodes = MaterialPreshaderOpcodes.LoadForGame(engineFacts, cookedWith, tryBaseFallback: true, trace);
        MaterialUniformBufferRecipe.Current = MaterialUniformBufferRecipe.LoadForGame(engineFacts, cookedWith, tryBaseFallback: true, trace);
    }

    /// <summary>The semantics of the shader map this material renders with, or the reason there are none.</summary>
    public MaterialSemantics? Resolve(UMaterialInterface material)
    {
        (FMaterialShaderMap map, string materialPath)? owner = ShaderMapOf(material);
        if (owner is null)
        {
            return null;
        }
        (FMaterialShaderMap shaderMap, string materialPath) = owner.Value;
        trace(Resources(material));
        string hash = shaderMap.ResourceHash?.ToString() ?? string.Empty;
        if (hash.Length == 0)
        {
            return MaterialSemantics.Unresolved(hash, "the shader map carries neither inline code nor a library hash");
        }
        return byShaderMap.GetOrAdd(hash, _ => new Lazy<MaterialSemantics>(
            () => Report(Analyze(hash, shaderMap, materialPath), materialPath),
            LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }

    /// <summary>Each distinct reason a map could not be read is said once, with the first material it was met on.</summary>
    private MaterialSemantics Report(MaterialSemantics semantics, string materialPath)
    {
        if (!semantics.IsResolved && reportedStatuses.TryAdd(semantics.Status, materialPath))
        {
            log($"[Unreal] Material semantics not read for '{materialPath}': {semantics.Status}.");
        }
        return semantics;
    }

    /// <summary>Every inline shader map of the material itself: feature level, quality level and library hash, in the order the asset carries them.</summary>
    private static string Resources(UMaterialInterface material)
    {
        StringBuilder text = new();
        text.Append("[Unreal] Material '").Append(material.GetPathName()).Append("' resources:");
        foreach (FMaterialResource resource in material.LoadedMaterialResources ?? [])
        {
            text.Append(' ');
            if (resource.LoadedShaderMap is { } map)
            {
                text.Append(map.ShaderMapId.FeatureLevel).Append('/').Append(map.ShaderMapId.QualityLevel).Append(':').Append(map.ResourceHash?.ToString() ?? "inline");
            }
            else
            {
                text.Append("no-map");
            }
        }
        return text.ToString();
    }

    /// <summary>
    /// The shader map the material renders with at its fullest: of the first layer of the parent
    /// chain that carries inline maps, the one for the highest feature level, and of that the
    /// quality-independent map when there is one, else the map of the richest quality level.
    /// A material with quality switches ships one map per quality it distinguishes plus the
    /// quality-independent one serving the rest; the low ones drop textures for constants.
    /// </summary>
    private static (FMaterialShaderMap, string)? ShaderMapOf(UMaterialInterface material)
    {
        UUnrealMaterial? cursor = material;
        HashSet<UUnrealMaterial> seen = new(ReferenceEqualityComparer.Instance);
        while (cursor is UMaterialInterface layer && seen.Add(layer))
        {
            FMaterialShaderMap? best = null;
            foreach (FMaterialResource resource in layer.LoadedMaterialResources ?? [])
            {
                if (resource.LoadedShaderMap is { } map && (best is null || Outranks(map.ShaderMapId, best.ShaderMapId)))
                {
                    best = map;
                }
            }
            if (best is not null)
            {
                return (best, layer.GetPathName());
            }
            cursor = layer is UMaterialInstance instance ? instance.Parent?.Load<UUnrealMaterial>() : null;
        }
        return null;
    }

    private static bool Outranks(FMaterialShaderMapId candidate, FMaterialShaderMapId incumbent) =>
        candidate.FeatureLevel != incumbent.FeatureLevel
            ? candidate.FeatureLevel > incumbent.FeatureLevel
            : QualityRank(candidate.QualityLevel) > QualityRank(incumbent.QualityLevel);

    /// <summary>The engine's quality levels from poorest to richest, with the quality-independent map above them all; the enum itself is not in that order.</summary>
    private static int QualityRank(EMaterialQualityLevel quality) => quality switch
    {
        EMaterialQualityLevel.Num => 4,
        EMaterialQualityLevel.Epic => 3,
        EMaterialQualityLevel.High => 2,
        EMaterialQualityLevel.Medium => 1,
        _ => 0,
    };

    private MaterialSemantics Analyze(string hash, FMaterialShaderMap shaderMap, string materialPath)
    {
        if (!catalog.Value.TryPlace(hash, log, log, out ShaderMapCatalog.Placement entry))
        {
            return MaterialSemantics.Unresolved(hash, "no shipped shader library holds this shader map");
        }
        if (shaderMap.Content is not FMaterialShaderMapContent content)
        {
            return MaterialSemantics.Unresolved(hash, "the shader map carries no material content");
        }
        List<FShader> primaryCandidates = BasePassPixelShaders(content, customFallback: false);
        List<FShader> fallbackCandidates = BasePassPixelShaders(content, customFallback: true);
        if (primaryCandidates.Count == 0 && fallbackCandidates.Count == 0)
        {
            return MaterialSemantics.Unresolved(hash, "the shader map lists no base pass pixel shader");
        }

        HashSet<int> evaluatedIndices = new();
        EvaluatedPass? bestDeferredZero = null;
        EvaluatedPass? bestForward = null;
        string? lastError = null;

        EvaluatedPass? immediate = EvaluateCandidates(primaryCandidates, entry, content, materialPath, evaluatedIndices,
            ref bestDeferredZero, ref bestForward, ref lastError);
        if (immediate is null && bestForward is not { Score: > 0 } && fallbackCandidates.Count > 0)
        {
            immediate = EvaluateCandidates(fallbackCandidates, entry, content, materialPath, evaluatedIndices,
                ref bestDeferredZero, ref bestForward, ref lastError);
        }

        EvaluatedPass? chosen = immediate
            ?? (bestForward is { Score: > 0 } ? bestForward : null)
            ?? bestDeferredZero
            ?? bestForward;
        if (chosen is not { } pass)
        {
            return MaterialSemantics.Unresolved(hash, lastError ?? "the base pass writes neither a deferred GBuffer nor a forward scene colour target");
        }

        bool deferred = pass.IsDeferred;
        List<MaterialSlotSemantics> slots = Slots(content, pass.Reading.Symbols, pass.Reading.Layout, pass.Taint, deferred);
        List<MaterialValueSemantics> values = Values(pass.Reading.Fields, pass.MaterialBuffer, pass.Taint, deferred);
        string mode = deferred ? "deferred" : "forward";
        string origin = $"{entry.Platform} {pass.Format} {mode} metadata {(pass.HasRuntimeMetadata ? "read" : "none")} {shaderMap.ShaderMapId.FeatureLevel}/{shaderMap.ShaderMapId.QualityLevel} shader {pass.ShaderIndex}";
        trace(Describe(materialPath, hash, origin, pass.Reading, pass.MaterialBuffer, pass.Taint, slots, values));
        return new MaterialSemantics(hash, MaterialSemantics.Resolved, slots, values, pass.Reading.Preshaders, IsForward: !deferred);
    }

    private EvaluatedPass? EvaluateCandidates(
        List<FShader> candidates,
        ShaderMapCatalog.Placement entry,
        FMaterialShaderMapContent content,
        string materialPath,
        HashSet<int> evaluatedIndices,
        ref EvaluatedPass? bestDeferredZero,
        ref EvaluatedPass? bestForward,
        ref string? lastError)
    {
        foreach (FShader pixelShader in candidates)
        {
            int shaderIndex = ShaderMapCatalog.ShaderIndex(entry, pixelShader.ResourceIndex);
            if (shaderIndex < 0)
            {
                lastError ??= $"the library lists no shader at resource {pixelShader.ResourceIndex} of the map";
                continue;
            }
            if (!evaluatedIndices.Add(shaderIndex))
            {
                continue;
            }
            byte[]? raw = entry.Library.GetShaderCode(shaderIndex);
            if (raw is null || raw.Length == 0)
            {
                lastError ??= $"shader {shaderIndex} has no code in the library";
                continue;
            }
            byte[] stripped = UnrealShaderParser.Parse(raw, provider.Versions.Game, out ShaderBinaryFormat format,
                out UnrealShaderParser.UnrealMetadata? runtimeMetadata);
            SymbolReading reading = Symbols(materialPath, entry.Platform, content, runtimeMetadata);
            byte[]? spirv = SpirvFrontend.TryConvert(stripped, out string? error);
            if (spirv is null)
            {
                lastError ??= $"the front end could not read the base pass: {error}";
                continue;
            }
            SpirvTaint taint = SpirvTaint.Analyze(spirv);
            int materialBuffer = MaterialBuffer(reading.Symbols);
            HashSet<int> materialTextures = MaterialTextureBindings(reading.Symbols);

            if (taint.Outputs.ContainsKey(BaseColorTarget))
            {
                int score = DeferredScore(taint, materialTextures, materialBuffer);
                EvaluatedPass pass = new(shaderIndex, format, runtimeMetadata is not null, reading, taint, materialBuffer, IsDeferred: true, score);
                if (score > 0)
                {
                    return pass;
                }
                bestDeferredZero ??= pass;
                continue;
            }

            if (taint.Outputs.ContainsKey(SceneColorTarget) && taint.Outputs.Count <= 2)
            {
                int score = ForwardScore(taint, materialTextures, materialBuffer);
                EvaluatedPass pass = new(shaderIndex, format, runtimeMetadata is not null, reading, taint, materialBuffer, IsDeferred: false, score);
                if (bestForward is null || pass.Score > bestForward.Value.Score)
                {
                    bestForward = pass;
                }
            }
        }
        return null;
    }

    private static HashSet<int> MaterialTextureBindings(SerializedProgramData symbols)
    {
        HashSet<int> bindings = new();
        foreach (TextureParameter texture in symbols.TextureParameters)
        {
            if (symbols.GetSetIdFor(texture.Index, ShaderResourceType.Texture) == 0
                && texture.Name is { } name
                && name.StartsWith(MaterialPrefix, StringComparison.Ordinal))
            {
                bindings.Add(texture.Index);
            }
        }
        return bindings;
    }

    private static int DeferredScore(SpirvTaint taint, HashSet<int> materialTextures, int materialBuffer)
    {
        HashSet<int> textures = new();
        bool hasUniform = false;
        for (int target = NormalTarget; target <= BaseColorTarget; target++)
        {
            if (!taint.Outputs.TryGetValue(target, out HashSet<SpirvTaint.Source>[]? components))
            {
                continue;
            }
            for (int component = 0; component < components.Length; component++)
            {
                foreach (SpirvTaint.Source source in components[component])
                {
                    if (source.IsTexture && materialTextures.Contains(source.Binding))
                    {
                        textures.Add(source.Binding);
                    }
                    else if (materialBuffer >= 0 && source.IsUniform && source.Binding == materialBuffer)
                    {
                        hasUniform = true;
                    }
                }
            }
        }
        return textures.Count * 2 + (hasUniform ? 1 : 0);
    }

    private static int ForwardScore(SpirvTaint taint, HashSet<int> materialTextures, int materialBuffer)
    {
        if (!taint.Outputs.TryGetValue(SceneColorTarget, out HashSet<SpirvTaint.Source>[]? components))
        {
            return 0;
        }
        HashSet<int> textures = new();
        bool hasUniform = false;
        int limit = Math.Min(SampleWidth, components.Length);
        for (int component = 0; component < limit; component++)
        {
            foreach (SpirvTaint.Source source in components[component])
            {
                if (source.IsTexture && materialTextures.Contains(source.Binding))
                {
                    textures.Add(source.Binding);
                }
                else if (materialBuffer >= 0 && source.IsUniform && source.Binding == materialBuffer)
                {
                    hasUniform = true;
                }
            }
        }
        return textures.Count * 2 + (hasUniform ? 1 : 0);
    }

    /// <summary>One line per shader map read: where the shader came from, the targets the base pass writes with how many bindings feed each, every binding the pass samples, the constant buffers, every texture binding as the layout names it, each slot's and each field's parts, and what reaches what.</summary>
    private static string Describe(string materialPath, string hash, string origin, SymbolReading reading, int materialBuffer, SpirvTaint taint, List<MaterialSlotSemantics> slots, List<MaterialValueSemantics> values)
    {
        SerializedProgramData symbols = reading.Symbols;
        StringBuilder text = new();
        text.Append("[Unreal] Material semantics of '").Append(materialPath).Append("' (map ").Append(hash).Append(", ").Append(origin).Append("): sampled ");
        text.AppendJoin(',', taint.Outputs.Values.SelectMany(static components => components).SelectMany(static sources => sources).Where(static source => source.IsTexture).Select(static source => source.Binding)
            .Concat(taint.Discard.Where(static source => source.IsTexture).Select(static source => source.Binding)).Distinct().OrderBy(static binding => binding));
        text.Append("; targets");
        foreach (int target in taint.Outputs.Keys.OrderBy(static key => key))
        {
            text.Append(' ').Append(target).Append('(').Append(taint.Outputs[target].SelectMany(static sources => sources).Select(static source => (source.Kind, source.Binding)).Distinct().Count()).Append(')');
        }
        text.Append("; discard ").Append(taint.Discard.Count).Append("; cbuffers");
        foreach ((string name, int binding, int set, ShaderResourceType type, char _) in symbols.EnumerateResourceBindings())
        {
            if (type == ShaderResourceType.ConstantBuffer)
            {
                text.Append(' ').Append(name).Append('#').Append(binding).Append("@set").Append(set);
            }
        }
        text.Append("; material buffer ").Append(materialBuffer).Append(" with ").Append(reading.Fields.Count).Append(" field(s); bindings");
        foreach (TextureParameter texture in symbols.TextureParameters)
        {
            text.Append(' ').Append(texture.Name).Append('#').Append(texture.Index).Append("@set").Append(symbols.GetSetIdFor(texture.Index, ShaderResourceType.Texture));
        }
        text.Append("; slots");
        foreach (MaterialSlotSemantics slot in slots)
        {
            text.Append(" [").Append(slot.Group).Append('/').Append(slot.Index).Append(' ')
                .Append(slot.ParameterName.Length > 0 ? slot.ParameterName : "texture " + slot.TextureIndex)
                .Append(" base:").AppendJoin(',', slot.BaseColorChannels)
                .Append(" normal:").AppendJoin(',', slot.NormalChannels)
                .Append(" metallic:").AppendJoin(',', slot.MetallicChannels)
                .Append(" specular:").AppendJoin(',', slot.SpecularChannels)
                .Append(" roughness:").AppendJoin(',', slot.RoughnessChannels)
                .Append(" occlusion:").AppendJoin(',', slot.OcclusionChannels)
                .Append(" emissive:").AppendJoin(',', slot.EmissiveChannels)
                .Append(" opacity:").AppendJoin(',', slot.OpacityChannels)
                .Append(" mask:").AppendJoin(',', slot.OpacityMaskChannels)
                .Append(']');
        }
        text.Append("; values");
        foreach (MaterialValueSemantics value in values)
        {
            text.Append(" [").Append(value.Field.Member).Append('@').Append(value.Field.Offset).Append('x').Append(value.Field.Rows)
                .Append(" = ").Append(value.Field.Program ?? "?")
                .Append(" base:").AppendJoin(',', value.BaseColorLanes.Select(static lane => lane?.ToString() ?? "-"))
                .Append(" emissive:").AppendJoin(',', value.EmissiveLanes.Select(static lane => lane?.ToString() ?? "-"))
                .Append(" metallic:").Append(value.MetallicLane)
                .Append(" specular:").Append(value.SpecularLane)
                .Append(" roughness:").Append(value.RoughnessLane)
                .Append(" occlusion:").Append(value.OcclusionLane)
                .Append(" opacity:").Append(value.OpacityLane)
                .Append(']');
        }
        text.Append("; reach");
        foreach (TextureParameter texture in symbols.TextureParameters)
        {
            text.Append(' ').Append(texture.Name).Append(':');
            AppendReach(text, taint, source => source.IsTexture && source.Binding == texture.Index ? source.Channel : null);
        }
        if (materialBuffer >= 0)
        {
            text.Append(" uniform:");
            AppendReach(text, taint, source => source.IsUniform && source.Binding == materialBuffer ? source.LaneOffset : null);
        }
        return text.ToString();
    }

    /// <summary>Per target component, the channels or lanes (as the selector names them) of one binding that reach it.</summary>
    private static void AppendReach(StringBuilder text, SpirvTaint taint, Func<SpirvTaint.Source, int?> selector)
    {
        foreach (int target in taint.Outputs.Keys.OrderBy(static key => key))
        {
            HashSet<SpirvTaint.Source>[] components = taint.Outputs[target];
            for (int component = 0; component < components.Length; component++)
            {
                List<int> reaching = components[component].Select(selector).OfType<int>().Distinct().OrderBy(static lane => lane).ToList();
                if (reaching.Count > 0)
                {
                    text.Append('t').Append(target).Append('.').Append(component).Append('{').AppendJoin(',', reaching).Append('}');
                }
            }
        }
    }

    /// <summary>
    /// All candidate base pass pixel shaders across vertex factories, either stock
    /// <c>TBasePassPS*</c> variants or custom <c>*BasePassPS*</c> fallback variants.
    /// </summary>
    private static List<FShader> BasePassPixelShaders(FMaterialShaderMapContent content, bool customFallback)
    {
        List<FShader> shaders = new();
        if (content.OrderedMeshShaderMaps is null)
        {
            return shaders;
        }
        foreach (FMeshMaterialShaderMap meshMap in content.OrderedMeshShaderMaps)
        {
            if (meshMap?.Shaders is null)
            {
                continue;
            }
            foreach (FShader shader in meshMap.Shaders)
            {
                if (shader is null)
                {
                    continue;
                }
                string typeName = HashedNamesResolver.ResolveShaderTypeName(shader.Type.Hash.ToString("X16"));
                bool startsWithStock = typeName.StartsWith(BasePassPixelShaderPrefix, StringComparison.Ordinal);
                bool matches = customFallback
                    ? !startsWithStock && typeName.Contains(BasePassPixelShaderFragment, StringComparison.Ordinal)
                    : startsWithStock;
                if (matches)
                {
                    shaders.Add(shader);
                }
            }
        }
        return shaders;
    }

    /// <summary>
    /// The shader's bindings named by the material's own uniform-buffer layout, the way the
    /// decompiler names them, with that layout for reading the names back, the material
    /// buffer's preshader fields, and the expression set as JSON. The readers hand back what
    /// they read and keep none of it, so any number of maps can be read at once.
    /// </summary>
    private SymbolReading Symbols(string materialPath, string platform, FMaterialShaderMapContent content, UnrealShaderParser.UnrealMetadata? runtimeMetadata)
    {
        MaterialSymbolSource? source = null;
        MaterialUniformBufferLayout? layout = null;
        IReadOnlyList<PreshaderField> fields = Array.Empty<PreshaderField>();
        FUniformExpressionSet? uniformExpressions = content.MaterialCompilationOutput?.UniformExpressionSet;
        PreshaderInputs? preshaders = PreshaderInputs.Of(uniformExpressions);
        if (uniformExpressions is not null)
        {
            SymbolInputs? inputs = SymbolInputsReader.ReadFromUniformExpressionSet(materialPath, platform, uniformExpressions);
            if (inputs is not null)
            {
                layout = inputs.MaterialResourceCounts is { } counts ? new MaterialUniformBufferLayout(counts) : null;
                source = new MaterialSymbolSource(materialPath, MaterialSymbolMetadataBuilder.Build(inputs), 0, true, layout);
                fields = inputs.MaterialBufferFields;
            }
        }
        return new SymbolReading(SubProgramMetadataReader.Read(runtimeMetadata, source, null, log), layout, fields, preshaders);
    }

    /// <summary>The binding of the material's own constant buffer, or -1 when the symbols name none.</summary>
    private static int MaterialBuffer(SerializedProgramData symbols)
    {
        foreach ((string name, int binding, int _, ShaderResourceType type, char _) in symbols.EnumerateResourceBindings())
        {
            if (type == ShaderResourceType.ConstantBuffer && string.Equals(name, MaterialBufferName, StringComparison.Ordinal))
            {
                return binding;
            }
        }
        return -1;
    }

    /// <summary>A member's typed name: a binding the layout named after its parameter reads back through the layout, the rest are typed already.</summary>
    private static string TypedMember(MaterialUniformBufferLayout? layout, string member) =>
        layout is not null && layout.TryResolveAuthorName(member, out string typed) ? typed : member;

    private static List<MaterialSlotSemantics> Slots(FMaterialShaderMapContent content, SerializedProgramData symbols, MaterialUniformBufferLayout? layout, SpirvTaint taint, bool deferred)
    {
        FMaterialTextureParameterInfo[][] groups = content.MaterialCompilationOutput?.UniformExpressionSet?.UniformTextureParameters ?? [];
        List<MaterialSlotSemantics> slots = new();
        foreach (TextureParameter texture in symbols.TextureParameters)
        {
            if (symbols.GetSetIdFor(texture.Index, ShaderResourceType.Texture) != 0
                || texture.Name is not { } name
                || !name.StartsWith(MaterialPrefix, StringComparison.Ordinal)
                || layout is null
                || !layout.TryParseTextureSlot(TypedMember(layout, name[MaterialPrefix.Length..]), out int group, out int index)
                || group >= groups.Length
                || index >= groups[group].Length)
            {
                continue;
            }
            FMaterialTextureParameterInfo parameter = groups[group][index];
            slots.Add(Slot(group, index, parameter.TextureIndex, ParameterName(parameter), texture.Index, taint, deferred));
        }
        return slots;
    }

    /// <summary>A slot's parameter name; a texture the graph samples as a constant has the null name and is known by its referenced texture instead.</summary>
    private static string ParameterName(FMaterialTextureParameterInfo parameter)
    {
        if (parameter.ParameterInfo is { } info)
        {
            return info.Name.IsNone ? string.Empty : info.Name.Text ?? string.Empty;
        }
        return parameter.ParameterName ?? string.Empty;
    }

    /// <summary>
    /// Deferred: emissive is what reaches scene colour and no other target; occlusion is what
    /// reaches base colour alpha and nothing else the GBuffer holds; surface channels disambiguate
    /// cross-taint when another surface part owns a single channel exclusively.
    /// Forward: single-RT <c>SV_Target0</c> splits RGB color, XY-only tangent normal maps, and
    /// alpha/opacity (including additive/modulate alpha inference when <c>SV_Target0.w</c> is untainted).
    /// </summary>
    private static MaterialSlotSemantics Slot(int group, int index, int textureIndex, string parameterName, int binding, SpirvTaint taint, bool deferred)
    {
        Func<SpirvTaint.Source, int?> channel = source => source.IsTexture && source.Binding == binding ? source.Channel : null;
        HashSet<int> opacityMask = new();
        foreach (SpirvTaint.Source source in taint.Discard)
        {
            if (channel(source) is { } discarding)
            {
                opacityMask.Add(discarding);
            }
        }

        if (!deferred)
        {
            HashSet<int> opacity = Reaching(taint, channel, SceneColorTarget, OpacityChannel, 1);
            HashSet<int> rgb = Reaching(taint, channel, SceneColorTarget, 0, ColorChannels);
            bool diagonalForward = IsDiagonalRgb(taint, channel, SceneColorTarget);
            HashSet<int> forwardNormal = new();
            HashSet<int> forwardBaseColor = new();

            if (rgb.Count == 2 && rgb.Contains(0) && rgb.Contains(1))
            {
                forwardNormal.UnionWith(rgb);
            }
            else
            {
                forwardBaseColor.UnionWith(rgb);
                if (opacity.Count > 0)
                {
                    HashSet<int> stripped = new(forwardBaseColor);
                    stripped.ExceptWith(opacity);
                    if (stripped.Count > 0)
                    {
                        forwardBaseColor = stripped;
                    }
                }
                else if (forwardBaseColor.Count == SampleWidth
                    && forwardBaseColor.Contains(0)
                    && forwardBaseColor.Contains(1)
                    && forwardBaseColor.Contains(2)
                    && forwardBaseColor.Contains(3)
                    && ReachesAllRgb(taint, channel, SceneColorTarget, 3))
                {
                    forwardBaseColor.Remove(3);
                    opacity.Add(3);
                }
            }

            return new MaterialSlotSemantics(group, index, textureIndex, parameterName,
                forwardBaseColor,
                forwardNormal,
                EmptyChannels,
                EmptyChannels,
                EmptyChannels,
                EmptyChannels,
                EmptyChannels,
                opacity,
                opacityMask,
                diagonalForward && forwardBaseColor.Count > 0);
        }

        HashSet<int> emissive = Reaching(taint, channel, SceneColorTarget, 0, ColorChannels);
        emissive.ExceptWith(ReachingElsewhere(taint, channel, -1, -1));
        HashSet<int> occlusion = Reaching(taint, channel, BaseColorTarget, OcclusionChannel, 1);
        occlusion.ExceptWith(ReachingElsewhere(taint, channel, BaseColorTarget, OcclusionChannel));
        HashSet<int> shaping = Reaching(taint, channel, NormalTarget, 0, SampleWidth);
        shaping.UnionWith(Reaching(taint, channel, SurfaceTarget, 0, SampleWidth));
        HashSet<int> baseColor = Reaching(taint, channel, BaseColorTarget, 0, ColorChannels);
        baseColor.ExceptWith(shaping);
        bool diagonalDeferred = IsDiagonalRgb(taint, channel, BaseColorTarget);

        HashSet<int> metallic = Reaching(taint, channel, SurfaceTarget, MetallicChannel, 1);
        HashSet<int> specular = Reaching(taint, channel, SurfaceTarget, SpecularChannel, 1);
        HashSet<int> roughness = Reaching(taint, channel, SurfaceTarget, RoughnessChannel, 1);
        DisambiguateSurfaceChannels(metallic, specular, roughness);

        return new MaterialSlotSemantics(group, index, textureIndex, parameterName,
            baseColor,
            Reaching(taint, channel, NormalTarget, 0, NormalChannels),
            metallic,
            specular,
            roughness,
            occlusion,
            emissive,
            EmptyChannels,
            opacityMask,
            diagonalDeferred && baseColor.Count > 0);
    }

    /// <summary>
    /// Removes cross-taint between packed surface channels on the same slot: when one surface
    /// part owns a single channel exclusively, remove that channel from any multi-channel sibling
    /// set as long as at least one channel remains.
    /// </summary>
    private static void DisambiguateSurfaceChannels(HashSet<int> metallic, HashSet<int> specular, HashSet<int> roughness)
    {
        HashSet<int>[] parts = [metallic, specular, roughness];
        bool changed;
        do
        {
            changed = false;
            HashSet<int> ownedSingles = new();
            foreach (HashSet<int> part in parts)
            {
                if (part.Count == 1)
                {
                    ownedSingles.UnionWith(part);
                }
            }
            if (ownedSingles.Count == 0)
            {
                break;
            }
            foreach (HashSet<int> part in parts)
            {
                if (part.Count <= 1)
                {
                    continue;
                }
                HashSet<int> refined = new(part);
                refined.ExceptWith(ownedSingles);
                if (refined.Count > 0 && refined.Count < part.Count)
                {
                    part.Clear();
                    part.UnionWith(refined);
                    changed = true;
                }
            }
        }
        while (changed);
    }

    private static bool IsDiagonalRgb(SpirvTaint taint, Func<SpirvTaint.Source, int?> selector, int target)
    {
        HashSet<int> r = Reaching(taint, selector, target, 0, 1);
        HashSet<int> g = Reaching(taint, selector, target, 1, 1);
        HashSet<int> b = Reaching(taint, selector, target, 2, 1);
        return r.Contains(0) && !r.Contains(1) && !r.Contains(2)
            && g.Contains(1) && !g.Contains(0) && !g.Contains(2)
            && b.Contains(2) && !b.Contains(0) && !b.Contains(1);
    }

    private static bool ReachesAllRgb(SpirvTaint taint, Func<SpirvTaint.Source, int?> selector, int target, int ch) =>
        Reaching(taint, selector, target, 0, 1).Contains(ch)
        && Reaching(taint, selector, target, 1, 1).Contains(ch)
        && Reaching(taint, selector, target, 2, 1).Contains(ch);

    /// <summary>
    /// Every preshader field of the material buffer that feeds a part, lane by lane. A uniform
    /// lane is a value only where it reaches one thing: a scalar part takes the lane reaching
    /// its GBuffer component and nothing else the GBuffer holds but the base colour target's
    /// alpha (the specular colour's bounce, which metallic, specular and roughness all reach);
    /// a colour part takes, per component, the lane reaching that component and no normal or
    /// surface component. A lane reaching several parts is a factor -- a blend weight, a
    /// distance, a switch -- and names none of them.
    /// </summary>
    private static List<MaterialValueSemantics> Values(IReadOnlyList<PreshaderField> fields, int materialBuffer, SpirvTaint taint, bool deferred)
    {
        List<MaterialValueSemantics> values = new();
        if (materialBuffer < 0)
        {
            return values;
        }
        foreach (PreshaderField field in fields)
        {
            Func<SpirvTaint.Source, int?> lane = source =>
                source.IsUniform && source.Binding == materialBuffer && source.LaneOffset >= field.Offset && source.LaneOffset < field.Offset + field.Rows * LaneBytes
                    ? (source.LaneOffset - field.Offset) / LaneBytes
                    : null;

            if (!deferred)
            {
                HashSet<int> r = Reaching(taint, lane, SceneColorTarget, 0, 1);
                HashSet<int> g = Reaching(taint, lane, SceneColorTarget, 1, 1);
                HashSet<int> b = Reaching(taint, lane, SceneColorTarget, 2, 1);
                HashSet<int> opacityReaching = Reaching(taint, lane, SceneColorTarget, OpacityChannel, 1);

                HashSet<int> diagonalRgb = new();
                if (field.Rows >= ColorChannels)
                {
                    if (r.Contains(0) && !g.Contains(0) && !b.Contains(0)) diagonalRgb.Add(0);
                    if (g.Contains(1) && !r.Contains(1) && !b.Contains(1)) diagonalRgb.Add(1);
                    if (b.Contains(2) && !r.Contains(2) && !g.Contains(2)) diagonalRgb.Add(2);
                }

                HashSet<int> opacityLanes = new(opacityReaching);
                opacityLanes.ExceptWith(diagonalRgb);
                int? opacityLane = MaterialSlotSemantics.Single(opacityLanes);

                int?[] forwardBaseColor = new int?[ColorChannels];
                int?[] emptyEmissive = new int?[ColorChannels];
                HashSet<int>[] rgbComponents = [r, g, b];
                for (int component = 0; component < ColorChannels; component++)
                {
                    HashSet<int> candidates = new(rgbComponents[component]);
                    candidates.ExceptWith(opacityReaching);
                    HashSet<int> filtered = new();
                    foreach (int candidate in candidates)
                    {
                        bool reachesAllThree = r.Contains(candidate) && g.Contains(candidate) && b.Contains(candidate);
                        if (!reachesAllThree)
                        {
                            filtered.Add(candidate);
                        }
                    }
                    forwardBaseColor[component] = MaterialSlotSemantics.Single(filtered);
                }

                MaterialValueSemantics forwardValue = new(field, forwardBaseColor, emptyEmissive, null, null, null, null, opacityLane);
                if (forwardValue.PlaysAPart)
                {
                    values.Add(forwardValue);
                }
                continue;
            }

            HashSet<int> elsewhere = ReachingElsewhere(taint, lane, -1, -1);
            HashSet<int> shaping = Reaching(taint, lane, NormalTarget, 0, SampleWidth);
            shaping.UnionWith(Reaching(taint, lane, SurfaceTarget, 0, SampleWidth));
            int?[] baseColor = new int?[ColorChannels];
            int?[] emissive = new int?[ColorChannels];
            for (int component = 0; component < ColorChannels; component++)
            {
                HashSet<int> colour = Reaching(taint, lane, BaseColorTarget, component, 1);
                colour.ExceptWith(shaping);
                baseColor[component] = MaterialSlotSemantics.Single(colour);
                HashSet<int> alone = Reaching(taint, lane, SceneColorTarget, component, 1);
                alone.ExceptWith(elsewhere);
                emissive[component] = MaterialSlotSemantics.Single(alone);
            }
            MaterialValueSemantics value = new(field, baseColor, emissive,
                Exclusive(taint, lane, SurfaceTarget, MetallicChannel),
                Exclusive(taint, lane, SurfaceTarget, SpecularChannel),
                Exclusive(taint, lane, SurfaceTarget, RoughnessChannel),
                Exclusive(taint, lane, BaseColorTarget, OcclusionChannel));
            if (value.PlaysAPart)
            {
                values.Add(value);
            }
        }
        return values;
    }

    /// <summary>The one lane reaching a GBuffer component and no other component the GBuffer holds, the base colour target's alpha excepted.</summary>
    private static int? Exclusive(SpirvTaint taint, Func<SpirvTaint.Source, int?> lane, int target, int component)
    {
        HashSet<int> reaching = Reaching(taint, lane, target, component, 1);
        foreach ((int other, HashSet<SpirvTaint.Source>[] components) in taint.Outputs)
        {
            if (other == SceneColorTarget)
            {
                continue;
            }
            for (int index = 0; index < components.Length; index++)
            {
                if ((other != target || index != component) && (other != BaseColorTarget || index != OcclusionChannel))
                {
                    reaching.ExceptWith(Reaching(taint, lane, other, index, 1));
                }
            }
        }
        return MaterialSlotSemantics.Single(reaching);
    }

    /// <summary>The channels or lanes (as the selector names them) that reach any component of any target but scene colour, one component left out.</summary>
    private static HashSet<int> ReachingElsewhere(SpirvTaint taint, Func<SpirvTaint.Source, int?> selector, int exceptTarget, int exceptComponent)
    {
        HashSet<int> channels = new();
        foreach ((int target, HashSet<SpirvTaint.Source>[] components) in taint.Outputs)
        {
            if (target == SceneColorTarget)
            {
                continue;
            }
            for (int component = 0; component < components.Length; component++)
            {
                if (target != exceptTarget || component != exceptComponent)
                {
                    channels.UnionWith(Reaching(taint, selector, target, component, 1));
                }
            }
        }
        return channels;
    }

    /// <summary>The channels or lanes (as the selector names them) that reach any of the given components of one target.</summary>
    private static HashSet<int> Reaching(SpirvTaint taint, Func<SpirvTaint.Source, int?> selector, int target, int firstComponent, int componentCount)
    {
        HashSet<int> channels = new();
        if (!taint.Outputs.TryGetValue(target, out HashSet<SpirvTaint.Source>[]? components))
        {
            return channels;
        }
        for (int component = firstComponent; component < firstComponent + componentCount && component < components.Length; component++)
        {
            foreach (SpirvTaint.Source source in components[component])
            {
                if (selector(source) is { } channel)
                {
                    channels.Add(channel);
                }
            }
        }
        return channels;
    }

    /// <summary>Nothing of this resolver's own outlives it: the catalog it reads belongs to the mounted provider and stays open with it.</summary>
    public void Dispose()
    {
    }
}
