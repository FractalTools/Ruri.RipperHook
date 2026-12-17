namespace Ruri.Tpk.Il2Cpp;

internal sealed class CppField(string name, CppType type, int bitfieldSize = 0, long? value = null)
{
    public string Name { get; } = name;

    public CppType Type { get; } = type;

    public int BitfieldSize { get; } = bitfieldSize;

    public long? Value { get; } = value;

    public int Offset { get; set; }

    public int OffsetBytes => Offset / 8;

    public int Size => BitfieldSize > 0 ? BitfieldSize : Type.Size;
}
