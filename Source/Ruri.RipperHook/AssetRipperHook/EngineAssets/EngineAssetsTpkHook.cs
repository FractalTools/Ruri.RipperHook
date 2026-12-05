using System;
using System.IO;
using System.Reflection;
using AssetRipper.SourceGenerated;
using Ruri.Hook.Attributes;
using Ruri.Hook.Core;

namespace Ruri.RipperHook.AR;

public class EngineAssetsTpkHook : RipperHookCommon, IHookModule
{
    public const string ResourceName = "EngineAssets.tpk";

    private static readonly byte[] Data = ReadEmbedded();

    public void OnApply()
    {
    }

    [RetargetMethod(typeof(EngineAssetsTpk), nameof(GetStream))]
    public static MemoryStream GetStream()
    {
        return new MemoryStream(Data, false);
    }

    private static byte[] ReadEmbedded()
    {
        Assembly assembly = typeof(EngineAssetsTpkHook).Assembly;
        using Stream stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new FileNotFoundException(
                $"[EngineAssetsTpkHook] {ResourceName} is not embedded in {assembly.GetName().Name}.");
        byte[] data = new byte[stream.Length];
        stream.ReadExactly(data);
        return data;
    }
}
