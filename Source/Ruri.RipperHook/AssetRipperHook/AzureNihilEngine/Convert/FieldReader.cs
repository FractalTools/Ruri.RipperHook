namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed class FieldReader(ObjectValue source, string className, string path, AzureNihilEngineMapping mapping, GapReport gaps, string file)
{
    private readonly HashSet<string> used = new(StringComparer.Ordinal);

    public string Text(string name)
    {
        return Take(name) is ScalarValue { Kind: ScalarKind.Text } text ? text.Text : string.Empty;
    }

    public long Integer(string name)
    {
        return Take(name) is ScalarValue { IsIntegral: true } number ? number.Signed : 0;
    }

    public bool Boolean(string name)
    {
        return Take(name) is ScalarValue scalar && scalar.AsBoolean;
    }

    public float Single(string name)
    {
        return Take(name) is ScalarValue { IsNumber: true } number ? (float)number.AsDouble : 0f;
    }

    public Value Any(string name)
    {
        return Take(name) ?? NullValue.Instance;
    }

    public IEnumerable<FieldReader> Records(string name)
    {
        if (Take(name) is not ArrayValue list)
        {
            yield break;
        }
        for (int index = 0; index < list.Items.Count; index++)
        {
            if (list.Items[index] is ObjectValue item)
            {
                yield return new FieldReader(item, className, $"{path}{name}[].", mapping, gaps, file);
            }
        }
    }

    public FieldReader? Record(string name)
    {
        return Take(name) is ObjectValue item ? new FieldReader(item, className, $"{path}{name}.", mapping, gaps, file) : null;
    }

    public void Done()
    {
        foreach (KeyValuePair<string, Value> field in source.Fields)
        {
            if (!used.Contains(field.Key) && !mapping.IsBookkeeping(field.Key))
            {
                gaps.AddUnclaimed(mapping, className, path + field.Key, field.Value, file);
            }
        }
    }

    private Value? Take(string name)
    {
        used.Add(name);
        return source.TryGet(name, out Value? value) ? value : null;
    }
}
