namespace Ruri.Tpk.Il2Cpp;

internal enum CppTypeKind
{
    Primitive,
    Pointer,
    Array,
    FunctionPointer,
    Alias,
    Struct,
    Union,
    Enum,
}

internal sealed class CppType
{
    private int _size;

    public CppType(CppTypeKind kind, string name, int size)
    {
        Kind = kind;
        Name = name;
        _size = size;
    }

    public CppTypeKind Kind { get; }

    public string Name { get; set; }

    public CppType? Element { get; init; }

    public int Length { get; init; }

    public int AlignmentBytes { get; init; }

    public SortedDictionary<int, List<CppField>> Fields { get; set; } = new();

    public bool IsComplex => Kind is CppTypeKind.Struct or CppTypeKind.Union or CppTypeKind.Enum;

    public int Size => Kind switch
    {
        CppTypeKind.Array => SizeBytes * 8,
        CppTypeKind.Alias => Element!.Size,
        CppTypeKind.Enum => Element!.Size,
        _ => _size,
    };

    public int SizeBytes => Kind switch
    {
        CppTypeKind.Array => Element!.SizeBytes * Length,
        CppTypeKind.Alias => Element!.SizeBytes,
        _ => Size / 8 + (Size % 8 > 0 ? 1 : 0),
    };

    public string TypeName => Kind switch
    {
        CppTypeKind.Pointer => Element!.TypeName + " *",
        CppTypeKind.Array => Element!.TypeName + "[" + Length + "]",
        _ => Name,
    };

    public CppType AsPointer(int wordSize) => new(CppTypeKind.Pointer, string.Empty, wordSize) { Element = this };

    public CppType AsArray(int length) => new(CppTypeKind.Array, string.Empty, 0) { Element = this, Length = length };

    public CppType AsAlias(string name) => new(CppTypeKind.Alias, name, 0) { Element = this };

    public void AddField(CppField field, int alignmentBytes = 0)
    {
        field.Offset = Kind == CppTypeKind.Struct ? (Fields.Count > 0 ? _size : 0) : 0;
        if (field.BitfieldSize == 0 && field.Offset % 8 != 0)
        {
            field.Offset = field.Offset / 8 * 8 + 8;
        }
        if (field.BitfieldSize == 0)
        {
            CppType? simple = field.Type;
            bool found = false;
            while (!found)
            {
                CppType? next = simple switch
                {
                    { Kind: CppTypeKind.Alias } alias => alias.Element,
                    { Kind: CppTypeKind.Struct } complex => complex.Fields.Count > 0 ? complex.Fields.First().Value[0].Type : null,
                    { Kind: CppTypeKind.Array } array => array.Element,
                    _ => simple,
                };
                found = ReferenceEquals(next, simple);
                simple = next;
            }
            if (simple is not null && field.OffsetBytes % simple.SizeBytes != 0)
            {
                field.Offset += (simple.SizeBytes - field.OffsetBytes % simple.SizeBytes) * 8;
            }
        }
        if (alignmentBytes > 0 && field.OffsetBytes % alignmentBytes != 0)
        {
            field.Offset += (alignmentBytes - field.OffsetBytes % alignmentBytes) * 8;
        }
        if (field.Type.AlignmentBytes > 0 && field.OffsetBytes % field.Type.AlignmentBytes != 0)
        {
            field.Offset += (field.Type.AlignmentBytes - field.OffsetBytes % field.Type.AlignmentBytes) * 8;
        }
        if (!Fields.TryGetValue(field.Offset, out List<CppField>? atOffset))
        {
            Fields.Add(field.Offset, atOffset = new List<CppField>());
        }
        atOffset.Add(field);
        if (Kind == CppTypeKind.Union && field.Size > _size)
        {
            _size = field.Size;
        }
        if (Kind == CppTypeKind.Struct)
        {
            _size = field.Offset + field.Size;
        }
    }
}
