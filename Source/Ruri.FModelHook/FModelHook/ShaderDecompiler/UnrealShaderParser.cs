using System;
using System.Collections.Generic;
using System.IO;
using CUE4Parse.UE4.Versions;
using Ruri.ShaderTools;

namespace Ruri.FModelHook.ShaderDecompiler;

public class UnrealShaderParser
{
    public static byte[] Parse(byte[] data, EGame game, out ShaderBinaryFormat architecture, out UnrealMetadata? metadata)
    {
        metadata = null;
        using var reader = new BinaryReader(new MemoryStream(data));

        if (IsDxbcWrappedDxil(data))
        {
            architecture = ShaderBinaryFormat.Dxil;
            return data;
        }
        if (IsDxbc(data))
        {
            architecture = ShaderBinaryFormat.Dxbc;
            return data;
        }
        if (IsDxil(data))
        {
            architecture = ShaderBinaryFormat.Dxil;
            return data;
        }

        FShaderResourceTable srt = new()
        {
            ShaderResourceViewMap = [],
            SamplerMap = [],
            UnorderedAccessViewMap = [],
            ResourceTableLayoutHashes = [],
            TextureMap = [],
            ResourceCollectionMap = [],
        };
        try
        {
            srt.ResourceTableBits = reader.ReadUInt32();
            srt.ShaderResourceViewMap = ReadUInt32Array(reader);
            srt.SamplerMap = ReadUInt32Array(reader);
            srt.UnorderedAccessViewMap = ReadUInt32Array(reader);
            srt.ResourceTableLayoutHashes = ReadUInt32Array(reader);

            // Both UE4 and UE5 D3D11/D3D12 FShaderResourceTable serialize TextureMap after
            // ResourceTableLayoutHashes; UE 5.4+ also appends ResourceCollectionMap for bindless
            // resource collections before the bytecode container (or raytracing shader header).
            if (!PeekAtMagic(reader) && TryReadUInt32Array(reader, out List<uint> textureMap))
            {
                srt.TextureMap = textureMap;
            }
            if (!PeekAtMagic(reader) && TryReadUInt32Array(reader, out List<uint> resourceCollectionMap))
            {
                srt.ResourceCollectionMap = resourceCollectionMap;
            }
        }
        catch
        {
            // Fall through to bytecode magic scan below when SRT framing is absent or non-D3D.
        }

        long codeStart = -1;
        ShaderBinaryFormat arch = ShaderBinaryFormat.Unknown;

        long currentPos = reader.BaseStream.Position;
        byte[] remaining = reader.ReadBytes((int)(reader.BaseStream.Length - currentPos));

        int dxbcOffset = FindSequence(remaining, [0x44, 0x58, 0x42, 0x43]);
        if (dxbcOffset >= 0)
        {
            int absStart = (int)currentPos + dxbcOffset;
            codeStart = absStart;

            arch = ShaderBinaryFormat.Dxbc;
            int slice = data.Length - absStart;
            if (slice >= 32)
            {
                byte[] view = new byte[slice];
                Array.Copy(data, absStart, view, 0, slice);
                if (IsDxbcWrappedDxil(view))
                {
                    arch = ShaderBinaryFormat.Dxil;
                }
            }
        }
        else
        {
            int dxilOffset = FindSequence(remaining, [0x44, 0x58, 0x49, 0x4C]);
            if (dxilOffset >= 0)
            {
                codeStart = currentPos + dxilOffset;
                arch = ShaderBinaryFormat.Dxil;
            }
            else
            {
                int bitcodeOffset = FindSequence(remaining, [0x42, 0x43, 0xC0, 0xDE]);
                if (bitcodeOffset >= 0)
                {
                    codeStart = currentPos + bitcodeOffset;
                    arch = ShaderBinaryFormat.Dxil;
                }
                else
                {
                    int shexOffset = FindSequence(remaining, [0x53, 0x48, 0x45, 0x58]);
                    if (shexOffset >= 0)
                    {
                        codeStart = currentPos;
                        arch = ShaderBinaryFormat.Dxbc;
                    }
                }
            }
        }

        if (arch != ShaderBinaryFormat.Unknown && codeStart >= 0)
        {
            metadata = new UnrealMetadata
            {
                SRT = srt,
                UniformBufferNames = new List<string>(),
                OptionalDataKeys = new List<string>()
            };

            int len = (int)(data.Length - codeStart);
            int nativeCodeSize = len;
            if (codeStart + 28 <= data.Length
                && data[codeStart] == 0x44
                && data[codeStart + 1] == 0x58
                && data[codeStart + 2] == 0x42
                && data[codeStart + 3] == 0x43)
            {
                uint containerSize = BitConverter.ToUInt32(data, (int)codeStart + 24);
                if (containerSize > 0 && containerSize <= (uint)len)
                {
                    nativeCodeSize = (int)containerSize;
                }
            }

            byte[] code = new byte[nativeCodeSize];
            Array.Copy(data, codeStart, code, 0, nativeCodeSize);

            ParseOptionalDataFromShaderTail(data, metadata);

            architecture = arch;
            return code;
        }

        long fallbackOffset = -1;
        ShaderBinaryFormat fallbackArch = ShaderBinaryFormat.Unknown;

        int fDxbc = FindSequence(data, [0x44, 0x58, 0x42, 0x43]);
        if (fDxbc >= 0)
        {
            fallbackOffset = fDxbc;
            fallbackArch = ShaderBinaryFormat.Dxbc;
        }
        else
        {
            int fDxil = FindSequence(data, [0x44, 0x58, 0x49, 0x4C]);
            if (fDxil >= 0)
            {
                fallbackOffset = fDxil;
                fallbackArch = ShaderBinaryFormat.Dxil;
            }
            else
            {
                int fShex = FindSequence(data, [0x53, 0x48, 0x45, 0x58]);
                if (fShex >= 0)
                {
                    fallbackOffset = fShex;
                    fallbackArch = ShaderBinaryFormat.Dxbc;
                }
            }
        }

        if (fallbackArch != ShaderBinaryFormat.Unknown && fallbackOffset >= 0)
        {
            int len = (int)(data.Length - fallbackOffset);
            byte[] code = new byte[len];
            Array.Copy(data, fallbackOffset, code, 0, len);
            architecture = fallbackArch;
            return code;
        }

        architecture = ShaderBinaryFormat.Unknown;
        return data;
    }

    public class UnrealMetadata
    {
        public FShaderResourceTable SRT;
        public List<string> UniformBufferNames = new();
        public string ShaderName = string.Empty;
        public List<string> OptionalDataKeys = new();
        public FShaderCodePackedResourceCounts? ShaderCodePackedResourceCounts;
        public FShaderCodeResourceMasks? ShaderCodeResourceMasks;
        public FShaderCodeFeatures? ShaderCodeFeatures;
        public FShaderCodeName? ShaderCodeName;
        public FShaderCodeEntryPoint? ShaderCodeEntryPoint;
        public FShaderCodeUniformBuffers? ShaderCodeUniformBuffers;
        public FShaderCodeVendorExtension? ShaderCodeVendorExtension;
        public FShaderCodeValidationData? ShaderCodeValidationData;
        public FShaderCodeBindless? ShaderCodeBindless;
        public bool? IsSm6Shader;
    }

    public struct FShaderCodePackedResourceCounts
    {
        public const byte Key = (byte)'p';
        public byte UsageFlags;
        public byte NumSamplers;
        public byte NumSRVs;
        public byte NumCBs;
        public byte NumUAVs;
    }

    public struct FShaderCodeResourceMasks
    {
        public const byte Key = (byte)'m';
        public uint UAVMask;
    }

    public struct FShaderCodeFeatures
    {
        public const byte Key = (byte)'x';
        public ushort CodeFeatures;
    }

    public sealed class FShaderCodeName
    {
        public const byte Key = (byte)'n';
        public string Value { get; set; } = string.Empty;
    }

    public sealed class FShaderCodeEntryPoint
    {
        public const byte Key = (byte)'e';
        public string Value { get; set; } = string.Empty;
    }

    public sealed class FShaderCodeUniformBuffers
    {
        public const byte Key = (byte)'u';
        public List<string> Names { get; set; } = new();
    }

    public sealed class FShaderCodeVendorExtension
    {
        public const byte Key = (byte)'v';
        public byte[] RawData { get; set; } = Array.Empty<byte>();
    }

    public sealed class FShaderCodeValidationData
    {
        public const byte Key = (byte)'V';
        public byte[] RawData { get; set; } = Array.Empty<byte>();
    }

    public struct FShaderCodeBindless
    {
        public const byte Key = (byte)'s';
        public uint Value;
    }

    public struct FShaderCodeSm6Flag
    {
        public const byte Key = (byte)'6';
        public byte Value;
    }

    private static void ParseOptionalDataFromShaderTail(byte[] shaderCode, UnrealMetadata metadata)
    {
        if (shaderCode.Length < sizeof(int))
        {
            return;
        }

        int optionalDataSize = BitConverter.ToInt32(shaderCode, shaderCode.Length - sizeof(int));
        if (optionalDataSize <= 0 || optionalDataSize > shaderCode.Length)
        {
            return;
        }

        int optionalDataStart = shaderCode.Length - optionalDataSize;
        int optionalDataPayloadLength = optionalDataSize - sizeof(int);
        if (optionalDataPayloadLength <= 0)
        {
            return;
        }

        try
        {
            using var stream = new MemoryStream(shaderCode, optionalDataStart, optionalDataPayloadLength, false);
            using var reader = new BinaryReader(stream);

            while (stream.Position < stream.Length)
            {
                byte key = reader.ReadByte();
                int size = reader.ReadInt32();

                if (size < 0 || stream.Position + size > stream.Length)
                {
                    break;
                }

                long nextPos = stream.Position + size;
                metadata.OptionalDataKeys.Add(DescribeOptionalDataKey(key, size));

                if (key == FShaderCodePackedResourceCounts.Key && size >= 5)
                {
                    metadata.ShaderCodePackedResourceCounts = new FShaderCodePackedResourceCounts
                    {
                        UsageFlags = reader.ReadByte(),
                        NumSamplers = reader.ReadByte(),
                        NumSRVs = reader.ReadByte(),
                        NumCBs = reader.ReadByte(),
                        NumUAVs = reader.ReadByte()
                    };
                }
                else if (key == FShaderCodeResourceMasks.Key && size == 4)
                {
                    metadata.ShaderCodeResourceMasks = new FShaderCodeResourceMasks
                    {
                        UAVMask = reader.ReadUInt32()
                    };
                }
                else if (key == FShaderCodeFeatures.Key && size >= 1)
                {
                    metadata.ShaderCodeFeatures = new FShaderCodeFeatures
                    {
                        CodeFeatures = size >= 2 ? reader.ReadUInt16() : reader.ReadByte()
                    };
                }
                else if (key == FShaderCodeUniformBuffers.Key)
                {
                    if (size < sizeof(int))
                    {
                        stream.Position = nextPos;
                        continue;
                    }
                    metadata.UniformBufferNames ??= new List<string>();
                    metadata.ShaderCodeUniformBuffers ??= new FShaderCodeUniformBuffers();

                    int count = reader.ReadInt32();
                    for (int i = 0; i < count && nextPos - stream.Position >= sizeof(int); i++)
                    {
                        if (!TryReadFString(reader, nextPos, out string s))
                        {
                            break;
                        }
                        metadata.UniformBufferNames.Add(s);
                        metadata.ShaderCodeUniformBuffers.Names.Add(s);
                    }
                }
                else if (key == FShaderCodeName.Key)
                {
                    if (size > 0)
                    {
                        byte[] nameBytes = reader.ReadBytes(size);
                        int stringLength = Array.IndexOf(nameBytes, (byte)0);
                        if (stringLength < 0)
                        {
                            stringLength = nameBytes.Length;
                        }

                        metadata.ShaderName = System.Text.Encoding.ASCII.GetString(nameBytes, 0, stringLength);
                        metadata.ShaderCodeName = new FShaderCodeName { Value = metadata.ShaderName };
                    }
                }
                else if (key == FShaderCodeEntryPoint.Key)
                {
                    if (TryReadFString(reader, nextPos, out string entryPoint))
                    {
                        metadata.ShaderCodeEntryPoint = new FShaderCodeEntryPoint { Value = entryPoint };
                        if (string.IsNullOrEmpty(metadata.ShaderName))
                        {
                            metadata.ShaderName = entryPoint;
                        }
                    }
                }
                else if (key == FShaderCodeVendorExtension.Key)
                {
                    metadata.ShaderCodeVendorExtension = new FShaderCodeVendorExtension
                    {
                        RawData = reader.ReadBytes(size)
                    };
                }
                else if (key == FShaderCodeValidationData.Key)
                {
                    metadata.ShaderCodeValidationData = new FShaderCodeValidationData
                    {
                        RawData = reader.ReadBytes(size)
                    };
                }
                else if (key == FShaderCodeBindless.Key && size == 4)
                {
                    metadata.ShaderCodeBindless = new FShaderCodeBindless
                    {
                        Value = reader.ReadUInt32()
                    };
                }
                else if (key == FShaderCodeSm6Flag.Key && size >= 1)
                {
                    metadata.IsSm6Shader = reader.ReadByte() != 0;
                }
                else
                {
                    stream.Seek(size, SeekOrigin.Current);
                }

                stream.Position = nextPos;
            }
        }
        catch
        {
            // Optional data tail is malformed or truncated; keep any records already parsed.
        }
    }

    private static bool TryReadFString(BinaryReader reader, long limit, out string value)
    {
        value = string.Empty;
        Stream stream = reader.BaseStream;
        if (limit - stream.Position < sizeof(int))
        {
            return false;
        }

        int strLen = reader.ReadInt32();
        if (strLen == 0)
        {
            return true;
        }

        long remaining = limit - stream.Position;
        bool unicode = strLen < 0;
        // Preserve legacy positive UTF-16 lengths without mistaking a one-character ASCII string for UTF-16.
        if (strLen > 2 && strLen * 2L <= remaining)
        {
            byte[] peek = reader.ReadBytes(2);
            stream.Position -= peek.Length;
            unicode = peek.Length == 2 && peek[0] != 0 && peek[1] == 0;
        }

        long byteCount = unicode ? Math.Abs((long)strLen) * 2 : strLen;
        if (byteCount > remaining || byteCount > int.MaxValue)
        {
            return false;
        }
        byte[] bytes = reader.ReadBytes((int)byteCount);
        if (bytes.Length != byteCount)
        {
            return false;
        }
        var encoding = unicode ? System.Text.Encoding.Unicode : System.Text.Encoding.ASCII;
        value = encoding.GetString(bytes, 0, bytes.Length - (unicode ? 2 : 1));
        return true;
    }

    private static bool PeekAtMagic(BinaryReader reader)
    {
        Stream stream = reader.BaseStream;
        if (stream.Length - stream.Position < 4)
        {
            return false;
        }

        long pos = stream.Position;
        byte b0 = reader.ReadByte();
        byte b1 = reader.ReadByte();
        byte b2 = reader.ReadByte();
        byte b3 = reader.ReadByte();
        stream.Position = pos;

        return (b0 == 0x44 && b1 == 0x58 && b2 == 0x42 && b3 == 0x43) // DXBC
            || (b0 == 0x44 && b1 == 0x58 && b2 == 0x49 && b3 == 0x4C) // DXIL
            || (b0 == 0x42 && b1 == 0x43 && b2 == 0xC0 && b3 == 0xDE) // LLVM bitcode
            || (b0 == 0x53 && b1 == 0x48 && b2 == 0x45 && b3 == 0x58); // SHEX
    }

    private static bool TryReadUInt32Array(BinaryReader reader, out List<uint> list)
    {
        Stream stream = reader.BaseStream;
        long start = stream.Position;
        if (stream.Length - start < sizeof(int))
        {
            list = [];
            return false;
        }

        int count = reader.ReadInt32();
        if (count < 0 || count > 10000 || stream.Position + (long)count * sizeof(uint) > stream.Length)
        {
            stream.Position = start;
            list = [];
            return false;
        }

        list = new List<uint>(count);
        for (int i = 0; i < count; i++)
        {
            list.Add(reader.ReadUInt32());
        }
        return true;
    }

    private static List<uint> ReadUInt32Array(BinaryReader reader)
    {
        if (!TryReadUInt32Array(reader, out List<uint> list))
        {
            throw new Exception("Invalid array count");
        }
        return list;
    }

    private static bool IsDxbc(byte[] data)
        => data.Length >= 4 && data[0] == 0x44 && data[1] == 0x58 && data[2] == 0x42 && data[3] == 0x43;

    private static bool IsDxbcWrappedDxil(byte[] data)
    {
        if (!IsDxbc(data) || data.Length < 32) return false;
        int count = BitConverter.ToInt32(data, 28);
        if (count <= 0 || count > 256 || 32 + (count * 4) > data.Length) return false;
        for (int i = 0; i < count; i++)
        {
            int offset = BitConverter.ToInt32(data, 32 + (i * 4));
            if (offset < 0 || offset + 4 > data.Length) continue;
            if (data[offset] == 0x44 && data[offset + 1] == 0x58 && data[offset + 2] == 0x49 && data[offset + 3] == 0x4C) return true;
            if (data[offset] == 0x49 && data[offset + 1] == 0x4C && data[offset + 2] == 0x44 &&
                (data[offset + 3] == 0x42 || data[offset + 3] == 0x4E)) return true;
        }
        return false;
    }

    private static bool IsDxil(byte[] data)
    {
        if (data.Length < 4) return false;
        if (data[0] == 0x44 && data[1] == 0x58 && data[2] == 0x49 && data[3] == 0x4C) return true;
        if (data[0] == 0x42 && data[1] == 0x43 && data[2] == 0xC0 && data[3] == 0xDE) return true;
        return false;
    }

    private static int FindSequence(byte[] haystack, byte[] needle)
    {
        for (int i = 0; i <= haystack.Length - needle.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j])
                {
                    match = false;
                    break;
                }
            }
            if (match)
            {
                return i;
            }
        }
        return -1;
    }

    private static string DescribeOptionalDataKey(byte key, int size)
    {
        string name = key switch
        {
            FShaderCodePackedResourceCounts.Key => "FShaderCodePackedResourceCounts",
            FShaderCodeResourceMasks.Key => "FShaderCodeResourceMasks",
            FShaderCodeFeatures.Key => "FShaderCodeFeatures",
            FShaderCodeName.Key => "FShaderCodeName",
            FShaderCodeEntryPoint.Key => "FShaderCodeEntryPoint",
            FShaderCodeUniformBuffers.Key => "FShaderCodeUniformBuffers",
            FShaderCodeVendorExtension.Key => "FShaderCodeVendorExtension",
            FShaderCodeValidationData.Key => "FShaderCodeValidationData",
            FShaderCodeBindless.Key => "FShaderCodeBindless",
            FShaderCodeSm6Flag.Key => "SM6Flag",
            _ => $"unknown('{(char)key}')"
        };

        return $"{name}[{(char)key}] Size={size}";
    }
}

public struct FShaderResourceTable
{
    public uint ResourceTableBits;
    public List<uint> ShaderResourceViewMap;
    public List<uint> SamplerMap;
    public List<uint> UnorderedAccessViewMap;
    public List<uint> ResourceTableLayoutHashes;
    public List<uint> TextureMap;
    public List<uint> ResourceCollectionMap;
}
