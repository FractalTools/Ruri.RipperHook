using System.Buffers.Binary;
using AssetRipper.Conversions.Crunch;
using AssetRipper.Conversions.UnityCrunch;
using AssetRipper.IO.Files;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_89;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;

namespace Ruri.RipperHook.AzureNihilEngine;

internal static class DdsTexture
{
    private const uint Magic = 0x20534444;
    private const int MagicBytes = 4;
    private const int HeaderBytes = 124;
    private const int DirectXHeaderBytes = 20;
    private const uint HeaderFlags = 0x1 | 0x2 | 0x4 | 0x1000 | 0x20000 | 0x80000;
    private const uint PixelFormatFourCc = 0x4;
    private const uint DirectXFourCc = 0x30315844;
    private const uint CapsTexture = 0x1000;
    private const uint CapsMipmapComplex = 0x8 | 0x400000;
    private const uint Texture2DDimension = 3;
    private const int BlockSize = 4;

    private readonly record struct Layout(int BlockBytes, uint Unorm, uint Srgb);

    public static bool Passes(ITexture2D texture) => texture is not ICubemap && LayoutOf(texture.Format_C28E) is not null;

    public static bool Write(ITexture2D texture, string path, FileSystem fileSystem)
    {
        if (!texture.CheckAssetIntegrity() || LayoutOf(texture.Format_C28E) is not { } layout)
        {
            return false;
        }
        byte[] data = texture.GetImageData();
        if (texture.Format_C28E.IsCrunched())
        {
            bool unpacked = texture.Collection.Version.GreaterThanOrEquals(2017, 3)
                ? UnityCrunch.TryDecompress(data, out byte[]? blocks)
                : Crunch.TryDecompress(data, out blocks);
            if (!unpacked)
            {
                return false;
            }
            data = blocks!;
        }
        int width = texture.Width_C28;
        int height = texture.Height_C28;
        int mips = Math.Max(1, texture.MipCount_C28);
        while (mips > 1 && ChainBytes(width, height, mips, layout.BlockBytes) > data.Length)
        {
            mips--;
        }
        long total = ChainBytes(width, height, mips, layout.BlockBytes);
        if (width <= 0 || height <= 0 || total > data.Length)
        {
            return false;
        }
        bool srgb = layout.Srgb != 0 && texture.ColorSpace_C28E == ColorSpace.Linear; // m_ColorSpace 的枚举名 Linear 在贴图上表示 sRGB,同 AssetRipper ImporterFactory.cs:116
        byte[] header = new byte[MagicBytes + HeaderBytes + DirectXHeaderBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0), Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), HeaderBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), HeaderFlags);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), (uint)height);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), (uint)width);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(20), (uint)LevelBytes(width, height, layout.BlockBytes));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(28), (uint)mips);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(76), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(80), PixelFormatFourCc);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(84), DirectXFourCc);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(108), CapsTexture | (mips > 1 ? CapsMipmapComplex : 0));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(128), srgb ? layout.Srgb : layout.Unorm);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(132), Texture2DDimension);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(140), 1);
        using Stream stream = fileSystem.File.Create(path);
        stream.Write(header);
        stream.Write(data.AsSpan(0, (int)total));
        return true;
    }

    private static Layout? LayoutOf(TextureFormat format)
    {
        return format switch
        {
            TextureFormat.DXT1 or TextureFormat.DXT1Crunched => new Layout(8, 71, 72),
            TextureFormat.DXT5 or TextureFormat.DXT5Crunched => new Layout(16, 77, 78),
            TextureFormat.BC4 => new Layout(8, 80, 0),
            TextureFormat.BC5 => new Layout(16, 83, 0),
            TextureFormat.BC6H => new Layout(16, 95, 0),
            TextureFormat.BC7 => new Layout(16, 98, 99),
            _ => null,
        };
    }

    private static long LevelBytes(int width, int height, int blockBytes)
    {
        return (long)Math.Max(1, (width + BlockSize - 1) / BlockSize) * Math.Max(1, (height + BlockSize - 1) / BlockSize) * blockBytes;
    }

    private static long ChainBytes(int width, int height, int mips, int blockBytes)
    {
        long total = 0;
        for (int level = 0; level < mips; level++)
        {
            total += LevelBytes(Math.Max(1, width >> level), Math.Max(1, height >> level), blockBytes);
        }
        return total;
    }
}
