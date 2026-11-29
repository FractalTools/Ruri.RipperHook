using AssetRipper.Assets;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_108;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_20;
using AssetRipper.SourceGenerated.Classes.ClassID_205;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_33;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.LOD;
using AssetRipper.SourceGenerated.Subclasses.LODRenderer;
using Ruri.RipperHook.BlenderBridge.Install;
using Ruri.RipperHook.BlenderBridge.Data;

namespace Ruri.RipperHook.BlenderBridge.Statements;

/// <summary>Which renderers a hierarchy actually draws, with what mesh and what materials.
///
/// A renderer listed under LOD1+ and never under the wanted level is a lower-detail
/// duplicate, keyed on the LODGroup's own lists and never on a name. A ShadowsOnly renderer
/// exists purely to cast a shadow. A disabled renderer or inactive object draws nothing right
/// now but is routinely a runtime-toggled variant, so it is kept and said so unless the
/// request excludes it. Static batching gives a renderer a window into a shared mesh, and the
/// window travels with it. Skinned renderers come first, then mesh renderers, in file order.</summary>
public sealed record UnityRendererInfo
{
    public required IRenderer Renderer { get; init; }

    public required bool Skinned { get; init; }

    public required UnityNode? Node { get; init; }

    public required string Name { get; init; }

    public IMesh? Mesh { get; init; }

    public required IReadOnlyList<IMaterial?> Materials { get; init; }

    /// <summary>What the title writes onto the materials at run time, in its order (<see cref="RendererFill"/>).</summary>
    public IReadOnlyList<MaterialWrite> Writes { get; init; } = [];

    public required IReadOnlyList<ITransform?> Bones { get; init; }

    public (int First, int Count)? SubMeshWindow { get; init; }

    public required bool Disabled { get; init; }

    /// <summary>The renderer's own enabled flag, apart from whether its object is active in the hierarchy.</summary>
    public bool Enabled { get; init; } = true;
}

public sealed class UnityCameraInfo
{
    public required UnityNode Node { get; init; }

    public required string Name { get; init; }

    public required float FieldOfView { get; init; }

    public required float Near { get; init; }

    public required float Far { get; init; }

    public required bool Orthographic { get; init; }

    public required float OrthographicSize { get; init; }

    public required bool Disabled { get; init; }

    /// <summary>The camera component's own enabled flag, apart from whether its object is active in the hierarchy.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>The layer bits the camera renders and the camera brain of the camera package chooses its cameras by; every layer for a
    /// carrier of a lens that is no camera component.</summary>
    public int CullingMask { get; init; } = -1;

    public float Depth { get; init; }

    /// <summary>The key of the render texture the camera draws into, empty when it draws to the screen.</summary>
    public string TargetTexture { get; init; } = string.Empty;
}

/// <summary>One light as the engine emits it. The colour is what the light emits per unit of its
/// intensity, LINEAR (<see cref="UnityLightColor"/>) -- the component serializes it gamma-encoded,
/// with any colour temperature apart -- and the intensity is the component's own, so a host scales
/// the colour by the intensity in its own units. Angles are full cone angles in degrees.
/// <see cref="VolumeFactor"/> scales what the light scatters into a participating medium; a light
/// the engine's pipeline gives no volumetric lighting states zero. <see cref="SpecularFactor"/> scales the
/// light's specular reflections; a light whose engine keeps no such multiplier states one.</summary>
public sealed class UnityLightInfo
{
    public required UnityNode Node { get; init; }

    public required string Name { get; init; }

    public required int Type { get; init; }

    public required float Red { get; init; }

    public required float Green { get; init; }

    public required float Blue { get; init; }

    public required float Intensity { get; init; }

    public required float Range { get; init; }

    /// <summary>How far from the light it lights anything at all: the radius the engine culls the light to. A light
    /// whose engine bounds it by nothing but its range reaches its range; one the engine also confines to a culling
    /// volume reaches no further than the farthest point of that volume.</summary>
    public required float Reach { get; init; }

    public required float SpotAngle { get; init; }

    public required float InnerSpotAngle { get; init; }

    public required float AreaWidth { get; init; }

    public required float AreaHeight { get; init; }

    public required bool Shadows { get; init; }

    /// <summary>The texels the engine's shadow map spends across the light's shadow frustum -- a spot's cone,
    /// each face of a point light's cube -- or zero when the source states none and the host picks its own.</summary>
    public int ShadowResolution { get; init; }

    public required float VolumeFactor { get; init; }

    public required float SpecularFactor { get; init; }

    public required bool Disabled { get; init; }

    /// <summary>The light component's own enabled flag, apart from whether its object is active in the hierarchy.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>The camera-distance fade the engine's light list gives this light, as four coefficients
    /// (a, k, b, m): the light's colour is scaled by saturate(1 + a - d²k) · saturate(1 + d²m - b), d the camera's
    /// distance to the light, which reaches zero where the engine stops drawing it. All zero = no fade.</summary>
    public System.Numerics.Vector4 Fade { get; init; }

    /// <summary>What the engine's light list carries for this light beyond its geometry and radiance, for a
    /// shading stack that lights through the engine's own light model: four-float vectors in the order that
    /// stack declares them, every vector zero for a plain light. Empty = the light carries none.</summary>
    public float[] Parameters { get; init; } = [];
}

public sealed class UnityRendererFilters
{
    public const int EveryLevel = -1;

    public int DetailLevel { get; init; }

    public bool ShadowProxies { get; init; }

    public bool Inactive { get; init; } = true;
}

public sealed class UnityRendererSkips
{
    public int Lod { get; set; }

    public int Shadow { get; set; }

    public int Inactive { get; set; }

    public int InactiveIncluded { get; set; }
}

public static class UnityRenderers
{
    /// <summary>Renderers that are NOT at the wanted detail level, read off the LODGroups in
    /// scope. A renderer listed at the wanted level stays even when also listed at others; a
    /// group not authoring the wanted level contributes its nearest one; a renderer under no
    /// group is never discarded.</summary>
    public static HashSet<IRenderer> LodDiscardSet(IEnumerable<ILODGroup> groups, int level)
    {
        HashSet<IRenderer> keep = new(ReferenceEqualityComparer.Instance);
        HashSet<IRenderer> discard = new(ReferenceEqualityComparer.Instance);
        if (level == UnityRendererFilters.EveryLevel)
        {
            return discard;
        }
        foreach (ILODGroup group in groups)
        {
            int count = group.LODs.Count;
            if (count == 0)
            {
                continue;
            }
            int wanted = 0;
            (int Distance, int Index) best = (int.MaxValue, int.MaxValue);
            for (int index = 0; index < count; index++)
            {
                (int Distance, int Index) candidate = (Math.Abs(index - level), index);
                if (candidate.CompareTo(best) < 0)
                {
                    best = candidate;
                    wanted = index;
                }
            }
            for (int index = 0; index < count; index++)
            {
                ILOD lod = group.LODs[index];
                foreach (ILODRenderer entry in lod.Renderers)
                {
                    if (entry.Renderer.TryGetAsset(group.Collection) is not IRenderer renderer)
                    {
                        continue;
                    }
                    (index == wanted ? keep : discard).Add(renderer);
                }
            }
        }
        discard.ExceptWith(keep);
        return discard;
    }

    public static IEnumerable<UnityRendererInfo> Renderers(IEnumerable<ISkinnedMeshRenderer> skinned,
        IEnumerable<IMeshRenderer> meshRenderers, UnityHierarchy hierarchy, UnityRendererFilters filters,
        UnityRendererSkips skips, Func<IRenderer, string, bool> atLevel,
        Func<IRenderer, UnityNode?, string, bool?>? rendererEnabled = null)
    {
        foreach (ISkinnedMeshRenderer renderer in skinned)
        {
            IGameObject? gameObject = renderer.GameObject_C25P;
            UnityNode? node = hierarchy.Of(gameObject);
            string name = gameObject?.Name ?? "Object";
            if (Accept(renderer, node, name, filters, skips, atLevel, rendererEnabled) is not { } state)
            {
                continue;
            }
            yield return new UnityRendererInfo
            {
                Renderer = renderer,
                Skinned = true,
                Node = node,
                Name = name,
                Mesh = renderer.MeshP,
                Materials = renderer.Materials_C25P.ToArray(),
                Bones = renderer.BonesP.ToArray(),
                SubMeshWindow = StaticBatchWindow(renderer),
                Disabled = state.Disabled,
                Enabled = state.Enabled,
            };
        }
        foreach (IMeshRenderer renderer in meshRenderers)
        {
            IGameObject? gameObject = renderer.GameObject_C25P;
            UnityNode? node = hierarchy.Of(gameObject);
            string name = gameObject?.Name ?? "Object";
            if (Accept(renderer, node, name, filters, skips, atLevel, rendererEnabled) is not { } state || node is null)
            {
                continue;
            }
            yield return new UnityRendererInfo
            {
                Renderer = renderer,
                Skinned = false,
                Node = node,
                Name = name,
                Mesh = gameObject?.TryGetComponent<IMeshFilter>()?.MeshP,
                Materials = renderer.Materials_C25P.ToArray(),
                Bones = [],
                SubMeshWindow = StaticBatchWindow(renderer),
                Disabled = state.Disabled,
                Enabled = state.Enabled,
            };
        }
    }

    private static (bool Enabled, bool Disabled)? Accept(IRenderer renderer, UnityNode? node, string name,
        UnityRendererFilters filters, UnityRendererSkips skips, Func<IRenderer, string, bool> atLevel,
        Func<IRenderer, UnityNode?, string, bool?>? rendererEnabled)
    {
        if (!atLevel(renderer, name))
        {
            skips.Lod++;
            return null;
        }
        if (!filters.ShadowProxies && renderer.GetShadowCastingMode() == ShadowCastingMode.ShadowsOnly)
        {
            skips.Shadow++;
            return null;
        }
        bool enabled = rendererEnabled?.Invoke(renderer, node, name) ?? renderer.Enabled_C25;
        bool disabled = !enabled || (node is not null && !node.ActiveInHierarchy);
        if (disabled)
        {
            if (filters.Inactive)
            {
                skips.InactiveIncluded++;
            }
            else
            {
                skips.Inactive++;
                return null;
            }
        }
        return (enabled, disabled);
    }

    private static (int First, int Count)? StaticBatchWindow(IRenderer renderer)
    {
        if (!renderer.Has_StaticBatchInfo_C25())
        {
            return null;
        }
        int count = renderer.StaticBatchInfo_C25.SubMeshCount;
        return count <= 0 ? null : (renderer.StaticBatchInfo_C25.FirstSubMesh, count);
    }

    public static IEnumerable<UnityCameraInfo> Cameras(IEnumerable<ICamera> cameras,
        IEnumerable<IMonoBehaviour> behaviours, UnityHierarchy hierarchy, UnityRendererFilters filters,
        Func<IUnityObjectBase, string> keyOf)
    {
        foreach (ICamera camera in cameras)
        {
            bool enabled = camera.Enabled_C20 != 0;
            (UnityNode? node, bool disabled, bool skip) = ContentNode(camera.GameObject_C20P, enabled, hierarchy, filters);
            if (node is null || skip)
            {
                continue;
            }
            yield return new UnityCameraInfo
            {
                Node = node,
                Name = node.Name,
                FieldOfView = camera.Field_of_view_C20,
                Near = camera.Near_clip_plane_C20,
                Far = camera.Far_clip_plane_C20,
                Orthographic = camera.Orthographic_C20,
                OrthographicSize = camera.Orthographic_size_C20,
                Disabled = disabled,
                Enabled = enabled,
                CullingMask = unchecked((int)camera.CullingMask_C20.Bits),
                Depth = camera.Depth_C20,
                TargetTexture = camera.TargetTexture_C20P is { } target ? keyOf(target) : string.Empty,
            };
        }
        foreach (IMonoBehaviour behaviour in behaviours)
        {
            SerializableStructure? structure = behaviour.Structure is UnloadedStructure unloaded
                ? unloaded.LoadStructure()
                : behaviour.Structure as SerializableStructure;
            if (structure is null || !structure.TryGetField("m_Lens", out SerializableValue lens)
                || lens.CValue is not SerializableStructure block)
            {
                continue;
            }
            bool enabled = behaviour.Enabled != 0;
            (UnityNode? node, bool disabled, bool skip) = ContentNode(behaviour.GameObjectP, enabled, hierarchy, filters);
            if (node is null || skip)
            {
                continue;
            }
            yield return new UnityCameraInfo
            {
                Node = node,
                Name = node.Name,
                FieldOfView = Single(block, "FieldOfView", 60f),
                Near = Single(block, "NearClipPlane", 0.3f),
                Far = Single(block, "FarClipPlane", 1000f),
                Orthographic = Boolean(block, "Orthographic"),
                OrthographicSize = Single(block, "OrthographicSize", 5f),
                Disabled = disabled,
                Enabled = enabled,
            };
        }
    }

    private static float Single(SerializableStructure block, string field, float fallback) =>
        block.TryGetField(field, out SerializableValue value) ? value.AsSingle : fallback;

    private static bool Boolean(SerializableStructure block, string field) =>
        block.TryGetField(field, out SerializableValue value) && value.AsBoolean;

    public static IEnumerable<UnityLightInfo> Lights(IEnumerable<ILight> lights, UnityHierarchy hierarchy,
        UnityRendererFilters filters)
    {
        foreach (ILight light in lights)
        {
            bool enabled = light.Enabled != 0;
            (UnityNode? node, bool disabled, bool skip) = ContentNode(light.GameObjectP, enabled, hierarchy, filters);
            if (node is null || skip)
            {
                continue;
            }
            (float red, float green, float blue) = UnityLightColor.PerIntensity(light.Color.R, light.Color.G,
                light.Color.B, light.Intensity, light.Has_UseColorTemperature() && light.UseColorTemperature,
                light.Has_ColorTemperature() ? light.ColorTemperature : 0f,
                UnityGraphicsSettings.LightsUseLinearIntensity(Session.GameRoot));
            yield return new UnityLightInfo
            {
                Node = node,
                Name = node.Name,
                Type = (int)light.Type,
                Red = red,
                Green = green,
                Blue = blue,
                Intensity = light.Intensity,
                Range = light.Range,
                Reach = light.Range,
                SpotAngle = light.SpotAngle,
                InnerSpotAngle = light.Has_InnerSpotAngle() ? light.InnerSpotAngle : 0f,
                AreaWidth = light.AreaSize.X,
                AreaHeight = light.AreaSize.Y,
                Shadows = light.Shadows.Type != 0,
                VolumeFactor = 0f,
                SpecularFactor = 1f,
                Disabled = disabled,
                Enabled = enabled,
            };
        }
    }

    private static (UnityNode? Node, bool Disabled, bool Skip) ContentNode(IGameObject? gameObject, bool enabled,
        UnityHierarchy hierarchy, UnityRendererFilters filters)
    {
        UnityNode? node = hierarchy.Of(gameObject);
        if (node is null)
        {
            return (null, false, false);
        }
        bool disabled = !enabled || !node.ActiveInHierarchy;
        return (node, disabled, disabled && !filters.Inactive);
    }
}
