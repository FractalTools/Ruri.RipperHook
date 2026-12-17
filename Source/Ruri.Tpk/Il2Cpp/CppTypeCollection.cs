using System.ComponentModel;
using System.Text.RegularExpressions;

namespace Ruri.Tpk.Il2Cpp;

internal sealed partial class CppTypeCollection
{
    private const string FUNCTION_POINTER_PATTERN = @"(\S+)\s*\(\s*\*\s*(\S+?)\s*?\)\s*\(\s*(.*)\s*\)";

    public CppTypeCollection(int wordSize)
    {
        WordSize = wordSize;
        foreach ((string name, int size) in new[]
        {
            ("uint8_t", 8), ("uint16_t", 16), ("uint32_t", 32), ("uint64_t", 64), ("int8_t", 8), ("int16_t", 16),
            ("int32_t", 32), ("int64_t", 64), ("char", 8), ("int", 32), ("float", 32), ("double", 64), ("bool", 8),
            ("void", 0), ("long", wordSize), ("intptr_t", wordSize), ("uintptr_t", wordSize), ("size_t", wordSize),
        })
        {
            Types.Add(name, new CppType(CppTypeKind.Primitive, name, size));
        }
    }

    public int WordSize { get; }

    public Dictionary<string, CppType> Types { get; } = new();

    public Dictionary<string, CppType> TypedefAliases { get; } = new();

    public void AddFromDeclarationText(string text)
    {
        using StringReader lines = new(text);
        Stack<CppType> currentType = new();
        bool falseIfBlock = false;
        bool inComment = false;
        bool inMethod = false;
        bool inTypedef = false;
        long nextEnumValue = 0;
        string? rawLine;
        while ((rawLine = lines.ReadLine()) is not null)
        {
            string line = rawLine;
            if (line.Contains("//"))
            {
                line = line[..line.IndexOf("//", StringComparison.Ordinal)];
            }
            if (line.Contains("*/") && inComment)
            {
                inComment = false;
                line = line[(line.IndexOf("*/", StringComparison.Ordinal) + 2)..];
            }
            if (inComment)
            {
                continue;
            }
            line = SingleLineComment().Replace(line, "");
            if (line.Contains("/*") && !inComment)
            {
                inComment = true;
                line = line[..line.IndexOf("/*", StringComparison.Ordinal)];
            }
            if (line.StartsWith("const ") && currentType.Count == 0)
            {
                continue;
            }
            if (line != "}" && inMethod)
            {
                continue;
            }
            if (line == "}" && inMethod)
            {
                inMethod = false;
                continue;
            }
            if (line.StartsWith("static inline "))
            {
                inMethod = true;
                continue;
            }
            line = StripKeywords().Replace(line, "");
            line = CompressPointers().Replace(line, "**");
            int alignment = 0;
            Match alignmentMatch = Alignment().Match(line);
            if (alignmentMatch.Success)
            {
                alignment = int.Parse(alignmentMatch.Groups[1].Captures[0].ToString());
                line = Alignment().Replace(line, "");
            }
            line = line.Trim();
            if (line.Length == 0 || line.StartsWith("#define"))
            {
                continue;
            }
            Match ifdef = IsBitDirective().Match(line);
            if (ifdef.Success)
            {
                if (int.Parse(ifdef.Groups[1].Captures[0].ToString()) != WordSize)
                {
                    falseIfBlock = true;
                }
                continue;
            }
            if (line.StartsWith("#ifdef") || line.StartsWith("#if "))
            {
                falseIfBlock = true;
                continue;
            }
            if (line.StartsWith("#ifndef"))
            {
                falseIfBlock = false;
                continue;
            }
            if (line == "#else")
            {
                falseIfBlock = !falseIfBlock;
                continue;
            }
            if (line == "#endif")
            {
                falseIfBlock = false;
                continue;
            }
            if (falseIfBlock)
            {
                continue;
            }
            Match forward = ForwardDeclaration().Match(line);
            if (forward.Success)
            {
                string declared = forward.Groups[2].Captures[0].ToString();
                _ = forward.Groups[1].Captures[0].ToString() == "struct" ? Struct(declared) : Union(declared);
                continue;
            }
            Match typedef = TypedefAlias().Match(line);
            if (typedef.Success)
            {
                TypedefAliases.TryAdd(typedef.Groups[3].Captures[0].ToString(), GetType(typedef.Groups[2].Captures[0].ToString()));
                continue;
            }
            typedef = TypedefFunctionPointer().Match(line);
            if (typedef.Success)
            {
                TypedefAliases.Add(typedef.Groups[2].Captures[0].ToString(), FunctionPointerFromSignature(line));
                continue;
            }
            Match definition = Definition().Match(line);
            if (definition.Success && !line.Contains(';') && currentType.Count == 0)
            {
                string[] split = line.Split(' ');
                if (split[0] == "typedef")
                {
                    split = split[1..];
                }
                string name = split.Length > 1 && split[1] != "{" ? split[1] : "";
                currentType.Push(split[0] switch
                {
                    "struct" => Struct(name),
                    "union" => Union(name),
                    "enum" => Enum(name),
                    _ => throw new InvalidOperationException("Unknown complex type"),
                });
                inTypedef = line.StartsWith("typedef ");
                nextEnumValue = 0;
                continue;
            }
            string[] words = line.Split(' ');
            if ((words[0] == "union" || words[0] == "struct") && words.Length <= 2)
            {
                currentType.Push(words[0] == "struct" ? Struct() : Union());
                continue;
            }
            if (line == "};" && currentType.Count == 1)
            {
                CppType ended = currentType.Pop();
                if (!Types.TryGetValue(ended.Name, out CppType? existing))
                {
                    Types.Add(ended.Name, ended);
                }
                else
                {
                    existing.Fields = ended.Fields;
                }
                continue;
            }
            if (line.StartsWith('}') && line.EndsWith(';'))
            {
                string fieldNameOrTypedefAlias = line[1..^1].Trim();
                CppType ended = currentType.Pop();
                if (currentType.Count == 0)
                {
                    if (inTypedef)
                    {
                        TypedefAliases.TryAdd(fieldNameOrTypedefAlias, ended);
                    }
                    if (inTypedef && string.IsNullOrEmpty(ended.Name))
                    {
                        ended.Name = fieldNameOrTypedefAlias;
                    }
                    if (!Types.TryGetValue(ended.Name, out CppType? existing))
                    {
                        Types.Add(ended.Name, ended);
                    }
                    else
                    {
                        existing.Fields = ended.Fields;
                    }
                }
                else
                {
                    currentType.Peek().AddField(new CppField(fieldNameOrTypedefAlias, ended), alignment);
                }
                continue;
            }
            Match functionPointerField = FunctionPointerField().Match(line);
            if (functionPointerField.Success)
            {
                CppType functionPointer = FunctionPointerFromSignature(line);
                currentType.Peek().AddField(new CppField(functionPointerField.Groups[2].Captures[0].ToString(), functionPointer), alignment);
                continue;
            }
            Match field = Field().Match(line);
            if (field.Success)
            {
                string typeName = field.Groups[1].Captures[0].ToString().Trim();
                foreach (string fieldName in field.Groups[2].Captures[0].ToString().Split(','))
                {
                    string name = fieldName.Trim();
                    Match array = ArrayField().Match(name);
                    int arraySize = 0;
                    if (array.Success && array.Groups[2].Captures.Count > 0)
                    {
                        arraySize = int.Parse(array.Groups[2].Captures[0].ToString());
                        name = array.Groups[1].Captures[0].ToString();
                    }
                    int bitfield = field.Groups[3].Captures.Count > 0 ? int.Parse(field.Groups[3].Captures[0].ToString()) : 0;
                    CppType type = GetType(typeName);
                    CppType declaring = currentType.Peek();
                    if (arraySize > 0)
                    {
                        type = type.AsArray(arraySize);
                    }
                    declaring.AddField(new CppField(name, type, bitfield), alignment);
                }
                continue;
            }
            Match enumValue = EnumValue().Match(line);
            if (enumValue.Success)
            {
                long value = nextEnumValue++;
                if (enumValue.Groups[2].Captures.Count > 0)
                {
                    Int64Converter converter = new();
                    long[] values = enumValue.Groups[2].Captures[0].ToString().Split("<<")
                        .Select(part => (long)converter.ConvertFromInvariantString(part.Trim())!).ToArray();
                    value = values.Length == 1 ? values[0] : values[0] << (int)values[1];
                    nextEnumValue = value + 1;
                }
                CppType declaring = currentType.Peek();
                declaring.AddField(new CppField(enumValue.Groups[1].Captures[0].ToString(), declaring.Element!, value: value));
                continue;
            }
            if (line == "{" || line.StartsWith("static") || line.StartsWith("#pragma") || line.StartsWith("extern"))
            {
                continue;
            }
            throw new InvalidOperationException("Could not understand C++ code: " + line);
        }
    }

    public CppType GetType(string typeName)
    {
        string baseName = typeName.Replace("*", "");
        int indirectionCount = typeName.Length - baseName.Length;
        baseName = baseName.Trim();
        CppType type;
        if (TypedefAliases.TryGetValue(baseName, out CppType? aliasType))
        {
            type = aliasType.AsAlias(baseName);
        }
        else
        {
            if (!Types.ContainsKey(baseName))
            {
                Struct(baseName);
            }
            type = Types[baseName];
        }
        for (int i = 0; i < indirectionCount; i++)
        {
            type = type.AsPointer(WordSize);
        }
        return type;
    }

    private CppType Struct(string name = "") => Complex(CppTypeKind.Struct, name, null);

    private CppType Union(string name = "") => Complex(CppTypeKind.Union, name, null);

    private CppType Enum(string name) => Complex(CppTypeKind.Enum, name, Types["long"]);

    private CppType Complex(CppTypeKind kind, string name, CppType? underlying)
    {
        if (!string.IsNullOrEmpty(name) && Types.TryGetValue(name, out CppType? existing))
        {
            return existing.IsComplex && (kind != CppTypeKind.Enum || existing.Kind == CppTypeKind.Enum)
                ? existing
                : throw new InvalidCastException($"'{name}' is not a {kind}.");
        }
        CppType type = new(kind, name, 8) { Element = underlying };
        if (!string.IsNullOrEmpty(name))
        {
            Types.Add(name, type);
        }
        return type;
    }

    private CppType FunctionPointerFromSignature(string text)
    {
        if (text.StartsWith("typedef "))
        {
            text = text[8..];
        }
        if (text.EndsWith(';'))
        {
            text = text[..^1];
        }
        Match typedef = Regex.Match(text, FUNCTION_POINTER_PATTERN + "$");
        GetType(typedef.Groups[1].Captures[0].ToString());
        string name = typedef.Groups[2].Captures[0].ToString();
        string argumentText = typedef.Groups[3].Captures[0].ToString() + ")";
        List<string> arguments = new();
        while (argumentText.Length > 0)
        {
            string? argument = null;
            string originalArgumentText = argumentText;
            int depth = 0;
            while (depth >= 0)
            {
                int firstComma = argumentText.IndexOf(',');
                int firstOpenBracket = argumentText.IndexOf('(');
                int firstCloseBracket = argumentText.IndexOf(')');
                if (firstOpenBracket == -1)
                {
                    argument += argumentText[..(1 + (firstComma != -1 ? firstComma : firstCloseBracket))];
                    if (depth == 0 || firstComma == -1)
                    {
                        depth--;
                    }
                    if (firstComma != -1 && firstCloseBracket < firstComma)
                    {
                        depth -= 2;
                    }
                }
                else if (firstOpenBracket < firstCloseBracket)
                {
                    depth++;
                    argument += argumentText[..(firstOpenBracket + 1)];
                }
                else
                {
                    depth--;
                    argument += argumentText[..(firstCloseBracket + 1)];
                }
                argumentText = originalArgumentText[argument!.Length..];
            }
            if (argument.Length > 1)
            {
                arguments.Add(argument[..^1].Trim());
            }
        }
        foreach (string argument in arguments)
        {
            if (argument.Contains('('))
            {
                FunctionPointerFromSignature(argument);
                continue;
            }
            string argumentName = argument.Contains('*') ? argument[(argument.LastIndexOf('*') + 1)..].Trim()
                : argument.Contains(' ') ? argument[(argument.LastIndexOf(' ') + 1)..] : "";
            GetType(argument[..(argument.Length - argumentName.Length)]);
        }
        return new CppType(CppTypeKind.FunctionPointer, name, WordSize);
    }

    [GeneratedRegex(@"(struct|union)\s+(\S+);")]
    private static partial Regex ForwardDeclaration();

    [GeneratedRegex(@"typedef\s+(?:(struct|union)\s+)?(\S+)\s+(\S+);")]
    private static partial Regex TypedefAlias();

    [GeneratedRegex(@"typedef\s+(?:struct\s+)?" + FUNCTION_POINTER_PATTERN + ";")]
    private static partial Regex TypedefFunctionPointer();

    [GeneratedRegex(@"^(typedef\s+)?(struct|union|enum)")]
    private static partial Regex Definition();

    [GeneratedRegex(FUNCTION_POINTER_PATTERN + ";")]
    private static partial Regex FunctionPointerField();

    [GeneratedRegex(@"^(?:struct\s+|enum\s+)?(\S+?\s*\**)\s*((?:\S|\s*,\s*)+)(?:\s*:\s*([0-9]+))?;")]
    private static partial Regex Field();

    [GeneratedRegex(@"^\s*([A-Za-z0-9_]+)(?:\s*=\s*(.+?))?,?\s*$")]
    private static partial Regex EnumValue();

    [GeneratedRegex(@"\b(?:const|unsigned|volatile)\b")]
    private static partial Regex StripKeywords();

    [GeneratedRegex(@"\*\s+\*")]
    private static partial Regex CompressPointers();

    [GeneratedRegex(@"(\S+?)\[([0-9]+)\]")]
    private static partial Regex ArrayField();

    [GeneratedRegex(@"__attribute__\(\(aligned\(([0-9]+)\)\)\)\s+")]
    private static partial Regex Alignment();

    [GeneratedRegex(@"#ifdef\s+IS_(32|64)BIT")]
    private static partial Regex IsBitDirective();

    [GeneratedRegex(@"/\*.*?\*/")]
    private static partial Regex SingleLineComment();
}
