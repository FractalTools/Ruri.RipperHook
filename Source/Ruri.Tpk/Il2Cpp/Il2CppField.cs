namespace Ruri.Tpk.Il2Cpp;

internal sealed record Il2CppField(string Name, string Type, int Offset, int Size, List<Il2CppField>? Fields = null, long? Value = null);
