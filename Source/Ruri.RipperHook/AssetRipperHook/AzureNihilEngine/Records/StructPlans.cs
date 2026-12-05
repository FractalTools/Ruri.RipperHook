using System.Reflection;

namespace Ruri.RipperHook.AzureNihilEngine;

internal static class StructPlans
{
    private const string EntityType = "Ruri.ECS.Entity";
    private const string GuidType = "System.Guid";
    private const string ArrayStringType = "Ruri.Collections.ArrayString`1";
    private const string InlineArrayAttribute = "System.Runtime.CompilerServices.InlineArrayAttribute";
    private const string EnableableInterface = "IEnableableComponent";

    public static Dictionary<string, RecordStruct> Build(EngineAssemblySet engine, IEnumerable<string> roots, IReadOnlyDictionary<string, StructOverride> overrides)
    {
        Dictionary<string, RecordStruct> plans = new(StringComparer.Ordinal);
        List<string> problems = [];
        foreach (string root in roots)
        {
            if (engine.Find(root) is { } type)
            {
                Plan(engine, type, overrides, plans, problems);
            }
            else
            {
                problems.Add($"{root} is not in the engine assemblies");
            }
        }
        if (problems.Count > 0)
        {
            throw new InvalidDataException($"[AzureNihilEngine] {problems.Count} record struct plan problems: {string.Join("; ", problems.Take(12))}");
        }
        return plans;
    }

    private static void Plan(EngineAssemblySet engine, Type type, IReadOnlyDictionary<string, StructOverride> overrides, Dictionary<string, RecordStruct> plans, List<string> problems)
    {
        string fullName = type.FullName!;
        if (plans.ContainsKey(fullName))
        {
            return;
        }
        overrides.TryGetValue(fullName, out StructOverride? rule);
        List<RecordField> fields = [];
        foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public))
        {
            RecordField? fieldRule = null;
            rule?.Fields.TryGetValue(field.Name, out fieldRule);
            fields.Add(FieldOf(engine, type, field, fieldRule, overrides, plans, problems));
        }
        plans[fullName] = new RecordStruct
        {
            Assembly = type.Assembly.GetName().Name!,
            Enableable = type.GetInterfaces().Any(static item => item.Name == EnableableInterface),
            Ignore = rule?.Ignore ?? [],
            Fields = [.. fields],
        };
    }

    private static RecordField FieldOf(EngineAssemblySet engine, Type owner, FieldInfo field, RecordField? rule, IReadOnlyDictionary<string, StructOverride> overrides, Dictionary<string, RecordStruct> plans, List<string> problems)
    {
        Type type = field.FieldType;
        bool arrayString = type.IsGenericType && type.GetGenericTypeDefinition().FullName == ArrayStringType;
        string label = arrayString ? "ArrayString" : type.Name;
        string? nested = null;
        string kind;
        if (rule is { Kind.Length: > 0 })
        {
            kind = rule.Kind;
        }
        else if (type.FullName == EntityType)
        {
            kind = "NodeReference";
        }
        else if (type.FullName == GuidType)
        {
            kind = "AssetReference";
        }
        else if (type.FullName == "System.Boolean")
        {
            kind = "Boolean";
        }
        else if (IsInteger(type))
        {
            kind = "Integer";
        }
        else if (type.FullName is "System.Single" or "System.Double")
        {
            kind = "Number";
        }
        else if (type.IsEnum)
        {
            kind = "Enumeration";
            label = type.GetEnumUnderlyingType().Name;
        }
        else if (arrayString)
        {
            kind = "Text";
        }
        else if (type.IsValueType && !type.IsPrimitive)
        {
            kind = "Structure";
            nested = type.FullName!;
            Plan(engine, type, overrides, plans, problems);
        }
        else
        {
            kind = "Unsupported";
            problems.Add($"{owner.FullName}.{field.Name}: {type.FullName}");
        }
        return new RecordField
        {
            Name = field.Name,
            Kind = kind,
            Type = rule is { Type.Length: > 0 } ? rule.Type : label,
            Capacity = arrayString ? CapacityOf(type) : 0,
            Struct = nested,
            Member = rule?.Member,
            Declared = rule?.Declared,
            Owner = rule?.Owner,
            Slot = rule?.Slot,
        };
    }

    private static bool IsInteger(Type type)
    {
        return type.FullName is "System.SByte" or "System.Byte" or "System.Int16" or "System.UInt16" or "System.Int32" or "System.UInt32" or "System.Int64" or "System.UInt64";
    }

    private static int CapacityOf(Type type)
    {
        Type storage = type.GetGenericArguments()[0];
        foreach (CustomAttributeData item in storage.GetCustomAttributesData())
        {
            if (item.AttributeType.FullName == InlineArrayAttribute)
            {
                return (int)item.ConstructorArguments[0].Value!;
            }
        }
        throw new InvalidDataException($"[AzureNihilEngine] {storage.FullName} has no InlineArray length");
    }
}
