using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed class RecordConverter(RecordTable table, AzureNihilEngineMapping mapping, GapReport gaps, string file)
{
    private const char SiblingPrefix = '$';
    private const string PersistentCallsMember = "PersistentCalls";
    private const string CallsMember = "Calls";
    private const string ModeMember = "Mode";
    private const string ValueMember = "Value";
    private const string AssetMember = "assetId";
    private const string EntityMember = "entity";
    private const string ComponentTypeMember = "componentType";
    private static readonly Regex IndexMark = new(@"\[\d+\]", RegexOptions.CultureInvariant);
    private static readonly Regex EmptyMark = new(@"\[\]", RegexOptions.CultureInvariant);
    private static readonly Regex Placeholder = new(@"\{(\w+)\}", RegexOptions.CultureInvariant);
    private const string TextHashUnion = "(all text hash fields)";

    private static readonly Func<IReadOnlyList<IReadOnlyList<ChildRecord>>> NoChildren = static () => [];

    private static readonly Func<string, ObjectValue?> NoSibling = static _ => null;

    private sealed class State(RecordEntry entry, RecordClass row)
    {
        public RecordEntry Entry { get; } = entry;

        public RecordClass Row { get; } = row;

        public string MemberSlot { get; init; } = string.Empty;

        public List<string>? Slots { get; init; }

        public bool IsListElement { get; init; }

        public bool AllowPersistentEvents { get; init; } = true;

        public long? CallMode { get; set; }

        public List<PersistentEventUse> PersistentEvents { get; init; } = new();

        public HashSet<string> Exact { get; init; } = new(StringComparer.Ordinal);

        public HashSet<string> Containers { get; init; } = new(StringComparer.Ordinal);

        public State ForListElements(string memberSlot) => new(Entry, Row) { MemberSlot = memberSlot, Slots = Slots, IsListElement = true, AllowPersistentEvents = AllowPersistentEvents, PersistentEvents = PersistentEvents };

        public State ForElements(string memberSlot) => new(Entry, Row) { MemberSlot = memberSlot, Slots = Slots, AllowPersistentEvents = false };
    }

    private sealed record PersistentEventUse(string Path, ObjectValue Record, ObjectValue Parent);

    private sealed record SourceContext(ObjectValue Fields, ReferenceValue? Record, string HostName, Func<IReadOnlyList<IReadOnlyList<ChildRecord>>> Children, long Index, bool Enabled, Func<string, ObjectValue?> Sibling);

    public ObjectValue Convert(RecordEntry entry, RecordClass row, List<string> disabled, List<string>? slots = null)
    {
        State state = new(entry, row) { Slots = slots };
        foreach (string path in ClaimedPaths(row))
        {
            state.Exact.Add(path);
            for (int separator = path.LastIndexOf('.'); separator > 0; separator = path.LastIndexOf('.', separator - 1))
            {
                state.Containers.Add(path[..separator]);
            }
        }
        foreach (string path in row.Ignore.Except(row.IgnoreReferences))
        {
            if (Navigate(entry.Fields, path) is { } dropped)
            {
                gaps.AuditListed($"{entry.ClassName}.{path}", dropped, file);
            }
        }

        SourceContext root = new(entry.Fields, null, entry.HostName, entry.Children, 0, entry.Enabled, entry.Sibling);
        ObjectValue components = new();
        if (row.Component is { } componentType && !row.TargetOnly)
        {
            ObjectValue component = MapPlan(table.Structs[componentType], row.Fields, root, state);
            if (!entry.Enabled && !row.AlwaysEnabled)
            {
                if (table.Structs[componentType].Enableable)
                {
                    disabled.Add(componentType);
                }
                else
                {
                    gaps.Add(GapCategories.ShapeMismatch, $"{entry.ClassName}: disabled record, {componentType} is not enableable", file);
                }
            }
            components.Add(componentType, component);
        }
        foreach (ExtraComponent extra in row.Extra)
        {
            components.Add(extra.Component, MapPlan(table.Structs[extra.Component], extra.Fields, root, state));
        }
        ReportUnclaimed(entry.Fields, string.Empty, null, state);

        foreach (RecordBuffer buffer in row.Buffers)
        {
            List<Value> elements = new();
            if (Navigate(entry.Fields, buffer.Member) is { } member)
            {
                MapElements(table.Structs[buffer.Element], member, buffer.Member, state.ForListElements(buffer.Slot is null ? string.Empty : SlotKey(row.OwnerType(), buffer.Slot) ?? string.Empty), elements);
            }
            Merge(components, buffer.Element, elements);
        }
        foreach (ElementGroup group in row.Elements)
        {
            RecordStruct plan = table.Structs[group.Element];
            List<Value> elements = new();
            foreach (Dictionary<string, FieldSource> item in group.Items)
            {
                elements.Add(MapPlan(plan, item, root, new State(entry, row) { Slots = slots }));
            }
            Merge(components, group.Element, elements);
        }
        foreach (FlattenBuffer buffer in row.Flatten)
        {
            List<Value> elements = new();
            if (Navigate(entry.Fields, buffer.Member) is ObjectValue start)
            {
                Flatten(buffer, 0, start, new Dictionary<string, Value>(), elements, state);
            }
            Merge(components, buffer.Element, elements);
        }
        foreach (ChildBuffer buffer in row.Children)
        {
            RecordStruct plan = table.Structs[buffer.Element];
            List<Value> elements = new();
            foreach (IReadOnlyList<ChildRecord> node in entry.Children())
            {
                if (node.FirstOrDefault(record => record.Row.Roles.ContainsKey(buffer.Role)) is { } chosen)
                {
                    elements.Add(MapPlan(plan, chosen.Row.Roles[buffer.Role], new SourceContext(chosen.Fields, chosen.Reference, string.Empty, NoChildren, 0, true, NoSibling), new State(entry, row) { Slots = slots }));
                }
            }
            Merge(components, buffer.Element, elements);
        }
        if (state.PersistentEvents.Count > 0)
        {
            Merge(components, table.PersistentEventBuffer, MapPersistentEvents(state));
        }
        return components;
    }

    private static IEnumerable<string> ClaimedPaths(RecordClass row)
    {
        IEnumerable<FieldSource> sources = row.Fields.Values
            .Concat(row.Extra.SelectMany(static extra => extra.Fields.Values))
            .Concat(row.Elements.SelectMany(static group => group.Items.SelectMany(static item => item.Values)));
        return row.Ignore
            .Concat(row.Buffers.Select(static buffer => buffer.Member))
            .Concat(row.Flatten.Select(static buffer => buffer.Member))
            .Concat(sources.SelectMany(FromPaths));
    }

    private static IEnumerable<string> FromPaths(FieldSource source)
    {
        if (source.From is { Length: > 0 } path && path[0] != SiblingPrefix)
        {
            yield return path;
        }
        if (source.Object is { } members)
        {
            foreach (FieldSource member in members.Values)
            {
                foreach (string nested in FromPaths(member))
                {
                    yield return nested;
                }
            }
        }
    }

    private static void Merge(ObjectValue components, string elementType, List<Value> elements)
    {
        if (elements.Count == 0)
        {
            return;
        }
        if (components.TryGet(elementType, out Value? known) && known is ArrayValue existing)
        {
            existing.Items.AddRange(elements);
            return;
        }
        ArrayValue array = new();
        array.Items.AddRange(elements);
        components.Add(elementType, array);
    }

    private static Value? Navigate(ObjectValue root, string path)
    {
        Value current = root;
        foreach (string part in path.Split('.'))
        {
            if (current is not ObjectValue holder || !holder.TryGet(part, out Value? next))
            {
                return null;
            }
            current = next;
        }
        return current;
    }

    private ObjectValue MapPlan(RecordStruct plan, Dictionary<string, FieldSource> sources, SourceContext context, State state)
    {
        ObjectValue result = new();
        foreach (RecordField field in plan.Fields)
        {
            if (IsReserved(field.Kind))
            {
                AssignReserved(result, field, state, state.MemberSlot, string.Empty);
                continue;
            }
            if (!sources.TryGetValue(field.Name, out FieldSource? source) || SourceValue(source, context) is not { } value)
            {
                continue;
            }
            if (ConvertField(field, value, field.Name, state) is { } converted)
            {
                result.Add(field.Name, converted);
            }
        }
        return result;
    }

    private static Value? SourceValue(FieldSource source, SourceContext context)
    {
        if (source.Const is { } constant)
        {
            return Literal(constant);
        }
        if (source.Record)
        {
            return context.Record;
        }
        if (source.HostName)
        {
            return ScalarValue.FromText(context.HostName);
        }
        if (source.Index)
        {
            return ScalarValue.FromInteger(context.Index);
        }
        if (source.Enabled)
        {
            return ScalarValue.FromBoolean(context.Enabled);
        }
        if (source.Object is { } members)
        {
            ObjectValue result = new();
            foreach (KeyValuePair<string, FieldSource> member in members)
            {
                if (SourceValue(member.Value, context) is { } value)
                {
                    result.Add(member.Key, value);
                }
            }
            return result;
        }
        if (source.Child is { } role)
        {
            return context.Children().SelectMany(static node => node).FirstOrDefault(record => record.Row.Roles.ContainsKey(role))?.Reference;
        }
        if (source.From is { } path && Resolve(path, context) is { } found && Translate(found, source.Map) is { } translated)
        {
            return translated;
        }
        return source.Default is { } fallback ? Literal(fallback) : null;
    }

    private static Value? Resolve(string path, SourceContext context)
    {
        if (path.Length == 0 || path[0] != SiblingPrefix)
        {
            return Navigate(context.Fields, path);
        }
        int dot = path.IndexOf('.');
        ObjectValue? sibling = context.Sibling(dot < 0 ? path[1..] : path[1..dot]);
        return sibling is null || dot < 0 ? sibling : Navigate(sibling, path[(dot + 1)..]);
    }

    private static Value? Translate(Value found, Dictionary<string, JsonElement>? map)
    {
        if (map is null)
        {
            return found;
        }
        string? key = found switch
        {
            ScalarValue { Kind: ScalarKind.Text } text => text.Text,
            ScalarValue { Kind: ScalarKind.Boolean } flag => flag.AsBoolean ? "1" : "0",
            ScalarValue { Kind: ScalarKind.Unsigned } unsigned => unsigned.Unsigned.ToString(CultureInfo.InvariantCulture),
            ScalarValue { IsIntegral: true } integer => integer.Signed.ToString(CultureInfo.InvariantCulture),
            _ => null,
        };
        return key is not null && map.TryGetValue(key, out JsonElement mapped) ? Literal(mapped) : null;
    }

    private static Value Literal(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.True => ScalarValue.FromBoolean(true),
            JsonValueKind.False => ScalarValue.FromBoolean(false),
            JsonValueKind.String => ScalarValue.FromText(element.GetString() ?? string.Empty),
            JsonValueKind.Number when element.TryGetInt64(out long integer) => ScalarValue.FromInteger(integer),
            JsonValueKind.Number when element.TryGetUInt64(out ulong unsigned) => ScalarValue.FromUnsigned(unsigned),
            JsonValueKind.Number => ScalarValue.FromDouble(element.GetDouble()),
            _ => NullValue.Instance,
        };
    }

    private void Flatten(FlattenBuffer buffer, int depth, ObjectValue holder, Dictionary<string, Value> carried, List<Value> elements, State state)
    {
        FlattenLevel level = buffer.Levels[depth];
        if (!holder.TryGet(level.List, out Value? list) || list is not ArrayValue items)
        {
            return;
        }
        RecordStruct plan = table.Structs[buffer.Element];
        for (int index = 0; index < items.Items.Count; index++)
        {
            if (items.Items[index] is not ObjectValue item)
            {
                continue;
            }
            Dictionary<string, Value> row = new(carried);
            SourceContext context = new(item, null, string.Empty, NoChildren, index, true, state.Entry.Sibling);
            foreach (KeyValuePair<string, FieldSource> field in level.Fields)
            {
                if (SourceValue(field.Value, context) is { } value)
                {
                    row[field.Key] = value;
                }
            }
            bool leaf = depth + 1 == buffer.Levels.Length || !(item.TryGet(buffer.Levels[depth + 1].List, out Value? next) && next is ArrayValue { Items.Count: > 0 });
            if (!leaf)
            {
                Flatten(buffer, depth + 1, item, row, elements, state);
                continue;
            }
            ObjectValue element = new();
            foreach (RecordField field in plan.Fields)
            {
                if (row.TryGetValue(field.Name, out Value? value) && ConvertField(field, value, field.Name, state) is { } converted)
                {
                    element.Add(field.Name, converted);
                }
            }
            elements.Add(element);
        }
    }

    private ObjectValue MapStruct(RecordStruct plan, ObjectValue source, string path, State state, bool strict, out int claimed)
    {
        ObjectValue result = new();
        HashSet<string> used = new(StringComparer.Ordinal);
        string memberSlot = MemberSlotOf(source, path, state);
        foreach (RecordField field in plan.Fields)
        {
            if (IsReserved(field.Kind))
            {
                AssignReserved(result, field, state, memberSlot, path);
                continue;
            }
            if (field.Kind == "Action")
            {
                if (ResolveAction(field, source, result, path, used) is { } action)
                {
                    result.Add(field.Name, action);
                }
                continue;
            }
            if (field.Member is not { } member)
            {
                continue;
            }
            if (field.Slot is { } slot && state.CallMode is { } mode && mode != slot)
            {
                used.Add(member);
                continue;
            }
            if (!source.TryGet(member, out Value? value))
            {
                continue;
            }
            if (!used.Add(member))
            {
                gaps.Add(GapCategories.ShapeMismatch, $"{Combine(path, member)}: claimed by two fields", file);
                continue;
            }
            Value? converted = ConvertField(field, value, Combine(path, member), state);
            if (converted is not null)
            {
                result.Add(field.Name, converted);
            }
        }
        claimed = used.Count;
        if (strict)
        {
            foreach (string member in plan.Ignore)
            {
                if (source.TryGet(member, out Value? dropped))
                {
                    gaps.AuditListed($"{state.Entry.ClassName}.{Combine(path, member)}", dropped, file);
                }
            }
            used.UnionWith(plan.Ignore);
            ReportUnclaimed(source, path, used, state);
        }
        return result;
    }

    private static bool IsReserved(string kind) => kind is "MemberKey" or "Self" or "Name";

    private void AssignReserved(ObjectValue result, RecordField field, State state, string memberSlot, string path)
    {
        switch (field.Kind)
        {
            case "MemberKey":
                if (memberSlot.Length == 0)
                {
                    gaps.Add(GapCategories.UnmappedEventSlot, $"{state.Entry.ClassName}.{Combine(path, field.Name)} (element row without a slot name)", file);
                    break;
                }
                result.Add(field.Name, ScalarValue.FromText(memberSlot));
                state.Slots?.Add(memberSlot);
                break;
            case "Self":
                result.Add(field.Name, ScalarValue.FromText(state.Entry.Self.ToString("N", CultureInfo.InvariantCulture)));
                break;
            case "Name":
                if (Encoding.UTF8.GetByteCount(state.Entry.Name) > field.Capacity)
                {
                    gaps.Add(GapCategories.ShapeMismatch, $"{state.Entry.ClassName}.{field.Name}: name longer than {field.Capacity} bytes", file);
                    break;
                }
                result.Add(field.Name, ScalarValue.FromText(state.Entry.Name));
                break;
        }
    }

    private Value? ResolveAction(RecordField field, ObjectValue source, ObjectValue result, string path, HashSet<string> used)
    {
        string method = TextOf(source, field.Member, used);
        string typeName = RecordTable.TypeNameOf(TextOf(source, field.Declared, used));
        string key = typeName + "." + method;
        string where = $"{file}: {Combine(path, field.Name)}";
        if (typeName.Length == 0 || method.Length == 0)
        {
            gaps.Add(GapCategories.UnmappedAction, key, where);
            return null;
        }
        string? targetType = TargetComponentType(result, field.Owner);
        string? action;
        if (mapping.TryAction(typeName, method, out ActionRow? row))
        {
            if (row.TargetComponent && targetType is null)
            {
                gaps.Add(GapCategories.NoEngineType, $"{key} (target class has no engine component)", where);
                return null;
            }
            action = row.Action;
        }
        else
        {
            string? componentType = targetType ?? table.ComponentTypeOfName(typeName);
            action = componentType is null ? null : table.ActionOf(componentType, method);
        }
        if (action is null)
        {
            gaps.Add(GapCategories.UnmappedAction, key, where);
            return null;
        }
        return ScalarValue.FromText(action);
    }

    private static string TextOf(ObjectValue source, string? member, HashSet<string> used)
    {
        if (member is null)
        {
            return string.Empty;
        }
        used.Add(member);
        return source.TryGet(member, out Value? value) && value is ScalarValue { Kind: ScalarKind.Text } text ? text.Text : string.Empty;
    }

    private static string? TargetComponentType(ObjectValue result, string? pointerField)
    {
        return pointerField is not null
            && result.TryGet(pointerField, out Value? pointer)
            && pointer is ObjectValue holder
            && holder.TryGet(ComponentTypeMember, out Value? type)
            && type is ScalarValue { Kind: ScalarKind.Text, Text.Length: > 0 } text
            ? text.Text
            : null;
    }

    private static string Combine(string path, string name) => path.Length == 0 ? name : path + "." + name;

    private string MemberSlotOf(ObjectValue source, string path, State state)
    {
        if (!state.IsListElement || !state.AllowPersistentEvents)
        {
            return state.MemberSlot;
        }
        string? found = null;
        foreach (KeyValuePair<string, Value> entry in source.Fields)
        {
            if (entry.Value is not ObjectValue record || !IsPersistentEvent(record))
            {
                continue;
            }
            if (found is not null)
            {
                return state.MemberSlot;
            }
            found = entry.Key;
        }
        return found is null ? state.MemberSlot : SlotKey(state, Combine(path, found), source) ?? string.Empty;
    }

    private static string? SlotKey(string? owner, string slot) => owner is null ? null : owner + "." + slot;

    private string? SlotKey(State state, string path, ObjectValue parent)
    {
        string pattern = IndexMark.Replace(path, "[]");
        string? owner = state.Row.OwnerType();
        if (owner is null || !state.Row.Events.TryGetValue(pattern, out string? template))
        {
            gaps.Add(GapCategories.UnmappedEventSlot, $"{state.Entry.ClassName}.{pattern}", file);
            return null;
        }
        string? slot = ExpandSlot(template, state, pattern, parent);
        if (slot is null)
        {
            return null;
        }
        MatchCollection marks = IndexMark.Matches(path);
        int wanted = EmptyMark.Matches(slot).Count;
        if (wanted != 0 && marks.Count != wanted)
        {
            gaps.Add(GapCategories.ShapeMismatch, $"{state.Entry.ClassName}.{pattern}: slot name {slot} has a different number of list marks than the field path", file);
            return null;
        }
        int next = 0;
        return owner + "." + EmptyMark.Replace(slot, _ => marks[next++].Value);
    }

    private string? ExpandSlot(string template, State state, string pattern, ObjectValue parent)
    {
        bool failed = false;
        string slot = Placeholder.Replace(template, match =>
        {
            string field = match.Groups[1].Value;
            if (parent.TryGet(field, out Value? value) && value is ScalarValue { IsIntegral: true } number
                && state.Row.Names.TryGetValue(field, out Dictionary<string, string>? names)
                && names.TryGetValue(number.Signed.ToString(CultureInfo.InvariantCulture), out string? name))
            {
                return name;
            }
            gaps.Add(GapCategories.UnmappedEventSlot, $"{state.Entry.ClassName}.{pattern}: no name for {field} {(value is ScalarValue scalar ? scalar.Signed : -1)}", file);
            failed = true;
            return string.Empty;
        });
        return failed ? null : slot;
    }

    private static bool IsPersistentEvent(ObjectValue record)
    {
        return record.Count == 1
            && record.TryGet(PersistentCallsMember, out Value? calls)
            && calls is ObjectValue holder
            && holder.Fields.All(static entry => entry.Key == CallsMember);
    }

    private void ReportUnclaimed(ObjectValue source, string path, HashSet<string>? used, State state)
    {
        foreach (KeyValuePair<string, Value> entry in source.Fields)
        {
            if (used is not null && used.Contains(entry.Key))
            {
                continue;
            }
            string child = Combine(path, entry.Key);
            if (state.Exact.Contains(child))
            {
                continue;
            }
            if (entry.Value is ObjectValue record)
            {
                if (state.AllowPersistentEvents && table.PersistentEventBuffer.Length > 0 && IsPersistentEvent(record))
                {
                    state.PersistentEvents.Add(new PersistentEventUse(child, record, source));
                    continue;
                }
                if (state.Containers.Contains(child))
                {
                    ReportUnclaimed(record, child, null, state);
                    continue;
                }
            }
            gaps.AddUnclaimed(mapping, state.Entry.ClassName, child, entry.Value, file);
        }
    }

    private Value? ConvertField(RecordField field, Value value, string where, State state)
    {
        switch (field.Kind)
        {
            case "Boolean":
                return value is ScalarValue { Kind: ScalarKind.Boolean or ScalarKind.Integer or ScalarKind.Unsigned } flag
                    ? ScalarValue.FromBoolean(flag.AsBoolean)
                    : Mismatch(where, value, "boolean");
            case "Integer":
            case "Enumeration":
                ScalarValue? whole = value is ScalarValue { Kind: ScalarKind.Boolean } flagged ? ScalarValue.FromInteger(flagged.AsBoolean ? 1 : 0) : value as ScalarValue;
                return whole is { IsIntegral: true } integer && FitsInteger(field.Type, integer)
                    ? integer
                    : Mismatch(where, value, field.Type);
            case "Number":
                return value is ScalarValue { IsNumber: true } number
                    ? field.Type == "Single" ? ScalarValue.FromSingle((float)number.AsDouble) : ScalarValue.FromDouble(number.AsDouble)
                    : Mismatch(where, value, "number");
            case "Text":
                return value is ScalarValue { Kind: ScalarKind.Text } text && Encoding.UTF8.GetByteCount(text.Text) <= field.Capacity
                    ? text
                    : Mismatch(where, value, $"text up to {field.Capacity} bytes");
            case "TextHash":
                if (value is not ScalarValue { Kind: ScalarKind.Text } hashed)
                {
                    return Mismatch(where, value, "text");
                }
                NameCaseGuard.Observe(TextHashUnion, hashed.Text);
                NameCaseGuard.Observe($"{state.Entry.ClassName}.{field.Name}", hashed.Text);
                return hashed;
            case "HashedName":
                if (value is not ScalarValue { Kind: ScalarKind.Text } name)
                {
                    return Mismatch(where, value, "text");
                }
                return name.Text.Length == 0 ? null : name;
            case "Structure":
                RecordStruct nested = table.Structs[field.Struct!];
                ObjectValue? mapped = value switch
                {
                    ObjectValue record => MapStruct(nested, record, where, state, true, out _),
                    ReferenceValue pointer => MapPointer(nested, pointer, where, state),
                    _ => null,
                };
                if (mapped is null)
                {
                    return Mismatch(where, value, "object");
                }
                return mapped.Count == 0 ? null : mapped;
            case "NodeReference":
            case "AssetReference":
                return value switch
                {
                    ReferenceValue reference => TargetOf(reference),
                    ScalarValue { Kind: ScalarKind.Text } or NullValue => value,
                    _ => Mismatch(where, value, "reference"),
                };
            default:
                return Mismatch(where, value, field.Kind);
        }
    }

    private static Value TargetOf(ReferenceValue reference)
    {
        return reference.IsNull ? NullValue.Instance : ScalarValue.FromText(reference.Target.ToString("N", CultureInfo.InvariantCulture));
    }

    private ObjectValue MapPointer(RecordStruct plan, ReferenceValue pointer, string where, State state)
    {
        ObjectValue members = new();
        if (!pointer.IsNull)
        {
            members.Add(AssetMember, TargetOf(pointer));
            members.Add(EntityMember, TargetOf(pointer));
            members.Add(ComponentTypeMember, ScalarValue.FromText(pointer.ComponentType));
        }
        ObjectValue mapped = MapStruct(plan, members, where, state, false, out int claimed);
        if (!pointer.IsNull && claimed == 0)
        {
            gaps.Add(GapCategories.ShapeMismatch, $"{where}: pointer struct has no field reading {AssetMember}, {EntityMember} or {ComponentTypeMember}", file);
        }
        return mapped;
    }

    private void MapElements(RecordStruct plan, Value value, string path, State state, List<Value> elements)
    {
        switch (value)
        {
            case ArrayValue list:
                for (int index = 0; index < list.Items.Count; index++)
                {
                    elements.Add(MapElement(plan, list.Items[index], $"{path}[{index}]", state));
                }
                break;
            case ObjectValue or ReferenceValue:
                elements.Add(MapElement(plan, value, path, state));
                break;
            case ScalarValue { Kind: ScalarKind.Text } text:
                byte[] bytes = Encoding.UTF8.GetBytes(text.Text);
                for (int index = 0; index < bytes.Length; index++)
                {
                    elements.Add(MapElement(plan, ScalarValue.FromInteger(bytes[index]), $"{path}[{index}]", state));
                }
                break;
            default:
                elements.Add(MapElement(plan, value, path, state));
                break;
        }
    }

    private Value MapElement(RecordStruct plan, Value element, string path, State state)
    {
        switch (element)
        {
            case ObjectValue record:
                return MapStruct(plan, record, path, state, true, out _);
            case ReferenceValue pointer:
                return MapPointer(plan, pointer, path, state);
            default:
                ObjectValue wrapper = new();
                wrapper.Add(ValueMember, element);
                return MapStruct(plan, wrapper, path, state, false, out _);
        }
    }

    private List<Value> MapPersistentEvents(State state)
    {
        RecordStruct plan = table.Structs[table.PersistentEventBuffer];
        List<Value> elements = new();
        foreach (PersistentEventUse use in state.PersistentEvents)
        {
            if (!use.Record.TryGet(PersistentCallsMember, out Value? holder) || holder is not ObjectValue calls
                || !calls.TryGet(CallsMember, out Value? list) || list is not ArrayValue items)
            {
                continue;
            }
            if (SlotKey(state, use.Path, use.Parent) is not { } slot)
            {
                continue;
            }
            State callState = state.ForElements(slot);
            string callsPath = $"{use.Path}.{PersistentCallsMember}.{CallsMember}";
            for (int index = 0; index < items.Items.Count; index++)
            {
                if (items.Items[index] is ObjectValue call)
                {
                    callState.CallMode = call.TryGet(ModeMember, out Value? mode) && mode is ScalarValue { IsIntegral: true } integral ? integral.Signed : null;
                    elements.Add(MapStruct(plan, call, $"{callsPath}[{index}]", callState, true, out _));
                }
            }
        }
        return elements;
    }

    private static bool FitsInteger(string type, ScalarValue value)
    {
        Int128 number = value.Kind == ScalarKind.Unsigned ? value.Unsigned : value.Signed;
        return type switch
        {
            "SByte" => number >= sbyte.MinValue && number <= sbyte.MaxValue,
            "Byte" => number >= byte.MinValue && number <= byte.MaxValue,
            "Int16" => number >= short.MinValue && number <= short.MaxValue,
            "UInt16" => number >= ushort.MinValue && number <= ushort.MaxValue,
            "Int32" => number >= int.MinValue && number <= int.MaxValue,
            "UInt32" => number >= uint.MinValue && number <= uint.MaxValue,
            "Int64" => number >= long.MinValue && number <= long.MaxValue,
            "UInt64" => number >= 0 && number <= ulong.MaxValue,
            _ => false,
        };
    }

    private Value? Mismatch(string where, Value value, string wanted)
    {
        gaps.Add(GapCategories.ShapeMismatch, $"{where}: expected {wanted}, found {value.GetType().Name}", file);
        return null;
    }
}
