using System.Diagnostics;
using System.Globalization;
using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Metadata;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.AnimationClips;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using Ruri.RipperHook.CabMapping;
using Ruri.RipperHook.HookUtils.GameBundleHook;

namespace Ruri.RipperHook.BlenderBridge.Statements;

/// <summary>An exact animation row opens only its own container and decodes only its object.</summary>
internal static class ExactAnimationClipReader
{
    public static bool IsExact(CabTable map, string seed)
        => map.TryGetId(seed, out int id) && id < map.Count
            && GameBundleHook.TryGetAssetRowFile(seed, out _)
            && map.ClassIds(id).Contains((int)ClassIDType.AnimationClip);

    private sealed class SingleAssetCollection(GameBundle bundle, SerializedFile file, UnityVersion version)
        : AssetCollection(bundle)
    {
        public void Configure()
        {
            Name = file.NameFixed;
            Version = OriginalVersion = version;
            Platform = file.Platform;
            Flags = file.Flags;
            EndianType = file.EndianType;
        }

        public void Register(IUnityObjectBase asset) => AddAsset(asset);
    }

    private static UnityVersion PlayerVersion(string root)
    {
        string player = Path.Combine(root, "UnityPlayer.dll");
        string? product = File.Exists(player) ? FileVersionInfo.GetVersionInfo(player).ProductVersion : null;
        return product is null ? default : UnityVersion.Parse(product.Split(' ', 2)[0]);
    }

    public static StatementClip Read(CabTable map, string seed, CancellationToken cancellation)
    {
        if (!IsExact(map, seed) || !GameBundleHook.TryGetAssetRowFile(seed, out string archive)
            || !map.TryGetId(archive, out int archiveId) || archiveId >= map.Count
            || !long.TryParse(seed.AsSpan(archive.Length + GameBundleHook.AssetRowSeparator.Length),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out long pathId)
            || map.FileIndex[archiveId] < 0)
        {
            throw new InvalidDataException($"Invalid AnimationClip asset row '{seed}'.");
        }

        string filePath = map.FullPath(map.FileIndex[archiveId]);
        string entry = map.EntryFileName(archiveId);
        StatementClip? result = null;
        Exception? readError = null;
        SerializedFileOpener.Visit(filePath, (_, file) =>
        {
            cancellation.ThrowIfCancellationRequested();
            if (result is not null ||
                !(string.Equals(file.NameFixed, archive, StringComparison.OrdinalIgnoreCase) ||
                  (entry.Length != 0 && string.Equals(file.NameFixed, entry, StringComparison.OrdinalIgnoreCase))))
                return;

            foreach (var obj in file.Objects)
            {
                if (obj.FileID != pathId || obj.TypeID != (int)ClassIDType.AnimationClip)
                    continue;

                UnityVersion version = file.Version.Equals(0, 0, 0) ? PlayerVersion(map.BaseFolder) : file.Version;
                if (version.Equals(0, 0, 0))
                    throw new InvalidDataException($"Unity version is stripped from '{archive}' and no player version was found.");

                GameBundle bundle = new();
                BaseManager assemblies = new(_ => { });
                SingleAssetCollection collection = new(bundle, file, version);
                collection.Configure();
                GameAssetFactory factory = new(assemblies);
                if (factory.ReadAsset(new AssetInfo(collection, pathId, obj.TypeID), obj.ObjectData, obj.Type,
                    file.RefTypes.ToArray()) is not IAnimationClip clip)
                    throw new InvalidDataException($"Unable to decode AnimationClip '{seed}' with Unity {version}.");

                collection.Register(clip);
                AnimationClipConverter.Process(clip, new PathChecksumCache(new GameData(bundle, version, assemblies, null)));
                (string meta, byte[] curves) = ClipCurveBlob.Build(clip);
                result = new StatementClip(seed, clip.Name.String, meta, curves, archive);
                break;
            }
        }, (_, error) => readError ??= error);
        cancellation.ThrowIfCancellationRequested();
        return result ?? throw new InvalidDataException(
            $"AnimationClip '{seed}' not readable from its own container '{filePath}'.", readError);
    }
}
