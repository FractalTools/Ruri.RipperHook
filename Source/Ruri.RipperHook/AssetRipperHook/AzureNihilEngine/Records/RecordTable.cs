using System.Reflection;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Serialization;
using AssetRipper.Assets;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;

namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed class RecordField
{
    public string Name { get; init; } = string.Empty;

    public string Kind { get; init; } = string.Empty;

    public string Type { get; init; } = string.Empty;

    public int Capacity { get; init; }

    public string? Struct { get; init; }

    public string? Member { get; init; }

    public string? Declared { get; init; }

    public string? Owner { get; init; }

    public int? Slot { get; init; }
}

internal sealed class StructOverride
{
    public string[] Ignore { get; init; } = [];

    public Dictionary<string, RecordField> Fields { get; init; } = new();
}

internal sealed class RecordStruct
{
    public string Assembly { get; init; } = string.Empty;

    public bool Enableable { get; init; }

    public string[] Ignore { get; init; } = [];

    public RecordField[] Fields { get; init; } = [];
}

internal sealed class FieldSource
{
    public string? From { get; init; }

    public JsonElement? Default { get; init; }

    public JsonElement? Const { get; init; }

    public bool Record { get; init; }

    public bool HostName { get; init; }

    public bool Index { get; init; }

    public bool Enabled { get; init; }

    public string? Child { get; init; }

    public Dictionary<string, JsonElement>? Map { get; init; }

    public Dictionary<string, FieldSource>? Object { get; init; }
}

internal sealed class RecordBuffer
{
    public string Member { get; init; } = string.Empty;

    public string Element { get; init; } = string.Empty;

    public string? Slot { get; init; }
}

internal sealed class ElementGroup
{
    public string Element { get; init; } = string.Empty;

    public Dictionary<string, FieldSource>[] Items { get; init; } = [];
}

internal sealed class ChildBuffer
{
    public string Element { get; init; } = string.Empty;

    public string Role { get; init; } = string.Empty;
}

internal sealed class FlattenLevel
{
    public string List { get; init; } = string.Empty;

    public Dictionary<string, FieldSource> Fields { get; init; } = new();
}

internal sealed class FlattenBuffer
{
    public string Member { get; init; } = string.Empty;

    public string Element { get; init; } = string.Empty;

    public FlattenLevel[] Levels { get; init; } = [];
}

internal sealed class ExtraComponent
{
    public string Component { get; init; } = string.Empty;

    public Dictionary<string, FieldSource> Fields { get; init; } = new();
}

internal sealed class RecordClass
{
    public string Class { get; init; } = string.Empty;

    public string Namespace { get; init; } = string.Empty;

    public string Assembly { get; init; } = string.Empty;

    public string? Component { get; init; }

    public bool TargetOnly { get; init; }

    public bool Dropped { get; init; }

    public bool AlwaysEnabled { get; init; }

    public string[] Ignore { get; init; } = [];

    public string[] IgnoreReferences { get; init; } = [];

    public Dictionary<string, string> Actions { get; init; } = new();

    public Dictionary<string, string> Events { get; init; } = new();

    public Dictionary<string, Dictionary<string, string>> Names { get; init; } = new();

    public string? Note { get; init; }

    public Dictionary<string, FieldSource> Fields { get; init; } = new();

    public ExtraComponent[] Extra { get; init; } = [];

    public RecordBuffer[] Buffers { get; init; } = [];

    public ElementGroup[] Elements { get; init; } = [];

    public FlattenBuffer[] Flatten { get; init; } = [];

    public ChildBuffer[] Children { get; init; } = [];

    public Dictionary<string, Dictionary<string, FieldSource>> Roles { get; init; } = new();

    public string? OwnerType()
    {
        List<string> types = OutputTypes();
        return types.Count == 0 ? null : types[0];
    }

    public List<string> OutputTypes()
    {
        List<string> types = new();
        if (Component is { } component && !TargetOnly)
        {
            types.Add(component);
        }
        types.AddRange(Extra.Select(static extra => extra.Component));
        types.AddRange(Buffers.Select(static buffer => buffer.Element));
        types.AddRange(Elements.Select(static group => group.Element));
        types.AddRange(Flatten.Select(static buffer => buffer.Element));
        types.AddRange(Children.Select(static buffer => buffer.Element));
        return types;
    }
}

internal sealed class RecordTable
{
    private const string RecordsResourceName = "AzureNihilEngineRecords.json";
    private const string OverridesResourceName = "AzureNihilEngineStructOverrides.json";

    private static readonly Regex SlotNamePattern = new(@"^(?:[A-Z][A-Za-z0-9]*|\{[a-z][A-Za-z0-9]*\})(?:\[\])?(?:\.(?:[A-Z][A-Za-z0-9]*|\{[a-z][A-Za-z0-9]*\})(?:\[\])?)*$", RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private Dictionary<string, List<RecordClass>>? byClass;
    private Dictionary<string, Dictionary<string, string>>? actionsByComponent;
    private Lazy<Dictionary<string, RecordStruct>> structs = new(static () => throw new InvalidOperationException("record table not loaded"));

    public int Format { get; init; }

    public string PersistentEventBuffer { get; init; } = string.Empty;

    public Dictionary<string, string> Tags { get; init; } = new();

    public string[] IgnoredTags { get; init; } = [];

    public RecordClass[] Classes { get; init; } = [];

    [JsonIgnore]
    public Dictionary<string, RecordStruct> Structs => structs.Value;

    public static RecordTable Load(string? engineDataDirectory)
    {
        RecordTable table = Parse(ReadResource(RecordsResourceName), $"embedded:{RecordsResourceName}");
        Dictionary<string, StructOverride> overrides = JsonSerializer.Deserialize<Dictionary<string, StructOverride>>(ReadResource(OverridesResourceName), Options)
            ?? throw new InvalidDataException($"[AzureNihilEngine] embedded:{OverridesResourceName} holds no struct overrides.");
        table.structs = new Lazy<Dictionary<string, RecordStruct>>(() => table.PlanStructs(engineDataDirectory, overrides));
        table.CheckSlotOwners();
        return table;
    }

    private Dictionary<string, RecordStruct> PlanStructs(string? engineDataDirectory, IReadOnlyDictionary<string, StructOverride> overrides)
    {
        if (engineDataDirectory is not { Length: > 0 })
        {
            throw new InvalidOperationException("[AzureNihilEngine] the record struct plans are read from the engine assemblies: name the player data directory with --source-option azurenihil.engine=<directory>.");
        }
        using EngineAssemblySet engine = EngineAssemblySet.Open(engineDataDirectory);
        IEnumerable<string> roots = Classes.SelectMany(static row => row.OutputTypes()).Append(PersistentEventBuffer).Where(static name => name.Length > 0).Distinct(StringComparer.Ordinal);
        return StructPlans.Build(engine, roots, overrides);
    }

    private void CheckSlotOwners()
    {
        Dictionary<(string Owner, string Slot), HashSet<string>> claims = new();
        foreach (RecordClass row in Classes)
        {
            if (row.OwnerType() is not { } owner)
            {
                continue;
            }
            foreach (KeyValuePair<string, string> entry in row.Events)
            {
                Claim(claims, owner, entry.Value, entry.Key);
            }
            foreach (RecordBuffer buffer in row.Buffers)
            {
                if (buffer.Slot is { } slot)
                {
                    Claim(claims, owner, slot, buffer.Member);
                }
            }
        }
        List<string> collisions = [.. claims.Where(static claim => claim.Value.Count > 1).Select(static claim => $"{claim.Key.Owner}.{claim.Key.Slot} <- {string.Join(", ", claim.Value.Order(StringComparer.Ordinal))}")];
        if (collisions.Count > 0)
        {
            throw new InvalidDataException($"[AzureNihilEngine] {collisions.Count} slot names are claimed by different original fields under one owner component: {string.Join("; ", collisions)}");
        }
    }

    private static void Claim(Dictionary<(string Owner, string Slot), HashSet<string>> claims, string owner, string slot, string field)
    {
        if (!claims.TryGetValue((owner, slot), out HashSet<string>? fields))
        {
            claims[(owner, slot)] = fields = new HashSet<string>(StringComparer.Ordinal);
        }
        fields.Add(field);
    }

    private static byte[] ReadResource(string name)
    {
        Assembly assembly = typeof(RecordTable).Assembly;
        using Stream stream = assembly.GetManifestResourceStream(name)
            ?? throw new FileNotFoundException($"[AzureNihilEngine] {name} is not embedded in {assembly.GetName().Name}.");
        using MemoryStream buffer = new();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static RecordTable Parse(byte[] json, string origin)
    {
        RecordTable table = JsonSerializer.Deserialize<RecordTable>(json, Options)
            ?? throw new InvalidDataException($"[AzureNihilEngine] {origin} holds no record table.");
        foreach (RecordClass row in table.Classes)
        {
            CheckSlots(row, origin);
        }
        return table;
    }

    private static void CheckSlots(RecordClass row, string origin)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> entry in row.Events)
        {
            if (!SlotNamePattern.IsMatch(entry.Value))
            {
                throw new InvalidDataException($"[AzureNihilEngine] {origin}: {row.Class}.{entry.Key} maps to slot name {entry.Value}, slot names are PascalCase segments joined by dots with optional [] list marks.");
            }
            if (!seen.Add(entry.Value))
            {
                throw new InvalidDataException($"[AzureNihilEngine] {origin}: {row.Class} maps two event fields to the slot name {entry.Value}.");
            }
        }
        foreach (KeyValuePair<string, Dictionary<string, string>> table in row.Names)
        {
            foreach (KeyValuePair<string, string> name in table.Value)
            {
                if (!SlotNamePattern.IsMatch(name.Value) || name.Value.Contains('{') || name.Value.Contains('.'))
                {
                    throw new InvalidDataException($"[AzureNihilEngine] {origin}: {row.Class} name {name.Value} for {table.Key} {name.Key} is not a single PascalCase word.");
                }
            }
        }
        foreach (RecordBuffer buffer in row.Buffers)
        {
            if (buffer.Slot is { } slot && (!SlotNamePattern.IsMatch(slot) || !seen.Add(slot)))
            {
                throw new InvalidDataException($"[AzureNihilEngine] {origin}: {row.Class} buffer {buffer.Member} slot name {slot} is not PascalCase or collides with another slot of the class.");
            }
        }
    }

    public bool TryFind(string className, string? @namespace, string? assembly, [NotNullWhen(true)] out RecordClass? row)
    {
        byClass ??= Classes.GroupBy(static item => item.Class, StringComparer.Ordinal).ToDictionary(static group => group.Key, static group => group.ToList(), StringComparer.Ordinal);
        row = null;
        if (!byClass.TryGetValue(className, out List<RecordClass>? candidates))
        {
            return false;
        }
        foreach (RecordClass candidate in candidates)
        {
            if ((@namespace is null || candidate.Namespace.Length == 0 || candidate.Namespace == @namespace)
                && (assembly is null || candidate.Assembly.Length == 0 || candidate.Assembly == assembly))
            {
                if (row is not null)
                {
                    throw new InvalidDataException($"[AzureNihilEngine] record class {className} matches two table rows.");
                }
                row = candidate;
            }
        }
        return row is not null;
    }

    public bool TryFind(IMonoScript script, [NotNullWhen(true)] out RecordClass? row)
    {
        return TryFind(script.ClassName_R.String, script.Namespace.String, AssemblyOf(script), out row);
    }

    public string ComponentTypeOf(IUnityObjectBase target)
    {
        bool found = target is IMonoBehaviour { ScriptP: { } script }
            ? TryFind(script, out RecordClass? scripted)
            : TryFind(target.ClassName, string.Empty, string.Empty, out scripted);
        return found && scripted!.Component is { } component ? component : string.Empty;
    }

    public static string TypeNameOf(string assemblyQualifiedName)
    {
        int comma = assemblyQualifiedName.IndexOf(',');
        return (comma < 0 ? assemblyQualifiedName : assemblyQualifiedName[..comma]).Trim();
    }

    public string? ComponentTypeOfName(string typeName)
    {
        int dot = typeName.LastIndexOf('.');
        string @namespace = dot < 0 ? string.Empty : typeName[..dot];
        string className = dot < 0 ? typeName : typeName[(dot + 1)..];
        return TryFind(className, @namespace, null, out RecordClass? row) && row.Component is { } component ? component : null;
    }

    public string? ActionOf(string componentType, string method)
    {
        actionsByComponent ??= IndexActions();
        return actionsByComponent.TryGetValue(componentType, out Dictionary<string, string>? methods) && methods.TryGetValue(method, out string? action) ? action : null;
    }

    private Dictionary<string, Dictionary<string, string>> IndexActions()
    {
        Dictionary<string, Dictionary<string, string>> index = new(StringComparer.Ordinal);
        foreach (RecordClass row in Classes)
        {
            if (row.Component is not { } component || row.Actions.Count == 0)
            {
                continue;
            }
            if (!index.TryGetValue(component, out Dictionary<string, string>? methods))
            {
                index[component] = methods = new Dictionary<string, string>(StringComparer.Ordinal);
            }
            foreach (KeyValuePair<string, string> entry in row.Actions)
            {
                if (!methods.TryAdd(entry.Key, entry.Value) && methods[entry.Key] != entry.Value)
                {
                    throw new InvalidDataException($"[AzureNihilEngine] {component}.{entry.Key} maps to two engine actions.");
                }
            }
        }
        return index;
    }

    private static string AssemblyOf(IMonoScript script)
    {
        const string LibrarySuffix = ".dll";
        string name = script.AssemblyName.String;
        return name.EndsWith(LibrarySuffix, StringComparison.OrdinalIgnoreCase) ? name[..^LibrarySuffix.Length] : name;
    }
}
