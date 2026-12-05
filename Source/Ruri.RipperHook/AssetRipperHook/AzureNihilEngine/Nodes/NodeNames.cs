namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed class NodeNames
{
    private const char NumberSeparator = '_';
    private const int MaxNumberDigits = 10;

    private readonly Dictionary<long, SiblingScope> scopes = new();

    public string Unique(long scopeKey, string name)
    {
        if (!scopes.TryGetValue(scopeKey, out SiblingScope? scope))
        {
            scopes[scopeKey] = scope = new SiblingScope();
        }
        if (scope.Used.Add(name))
        {
            return name;
        }
        string baseName = BaseOf(name);
        scope.Suffix.TryGetValue(baseName, out int index);
        string candidate;
        do
        {
            candidate = baseName + NumberSeparator + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            index++;
        }
        while (!scope.Used.Add(candidate));
        scope.Suffix[baseName] = index;
        return candidate;
    }

    private static string BaseOf(string name)
    {
        int digits = 0;
        for (int position = name.Length - 1; position >= 0 && name[position] is >= '0' and <= '9'; position--)
        {
            digits++;
        }
        int firstDigit = name.Length - digits;
        bool numbered = digits != 0 && digits < name.Length && name[firstDigit - 1] == NumberSeparator && digits <= MaxNumberDigits && (digits == 1 || name[firstDigit] != '0') && long.Parse(name.AsSpan(firstDigit), System.Globalization.CultureInfo.InvariantCulture) < int.MaxValue;
        return numbered ? name[..(firstDigit - 1)] : name;
    }

    private sealed class SiblingScope
    {
        public HashSet<string> Used { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, int> Suffix { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
