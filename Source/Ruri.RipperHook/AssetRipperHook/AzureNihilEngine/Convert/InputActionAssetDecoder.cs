namespace Ruri.RipperHook.AzureNihilEngine;

internal static class InputActionAssetDecoder
{
    private const string ClassName = "InputActionAsset";
    private const string AssetComponent = "Ruri.ComponentSpace.InputActionAssetSC";
    private const string MapsComponent = "Ruri.ComponentSpace.InputActionMapsSC";
    private const string SchemesComponent = "Ruri.ComponentSpace.InputControlSchemesSC";
    private const long InitialStateCheckFlag = 1;
    private const long CompositeFlag = 4;
    private const long PartOfCompositeFlag = 8;
    private const long OptionalDeviceFlag = 1;
    private const long OrDeviceFlag = 2;
    private static readonly string[] ActionTypes = ["Value", "Button", "PassThrough"];

    public static ObjectValue Decode(string name, ObjectValue source, AzureNihilEngineMapping mapping, GapReport gaps, string file)
    {
        FieldReader asset = new(source, ClassName, string.Empty, mapping, gaps, file);
        ArrayValue maps = new();
        foreach (FieldReader map in asset.Records("m_ActionMaps"))
        {
            ObjectValue row = new();
            row.Add("name", ScalarValue.FromText(map.Text("m_Name")));
            row.Add("id", ScalarValue.FromText(map.Text("m_Id")));
            ArrayValue actions = new();
            foreach (FieldReader action in map.Records("m_Actions"))
            {
                actions.Items.Add(ActionOf(action, gaps, file));
            }
            row.Add("actions", actions);
            ArrayValue bindings = new();
            foreach (FieldReader binding in map.Records("m_Bindings"))
            {
                bindings.Items.Add(BindingOf(binding));
            }
            row.Add("bindings", bindings);
            map.Done();
            maps.Items.Add(row);
        }
        ArrayValue schemes = new();
        foreach (FieldReader scheme in asset.Records("m_ControlSchemes"))
        {
            schemes.Items.Add(SchemeOf(scheme));
        }
        ObjectValue assetRow = new();
        assetRow.Add("name", ScalarValue.FromText(name));
        assetRow.Add("isProjectWide", ScalarValue.FromBoolean(asset.Boolean("m_IsProjectWide")));
        asset.Done();
        ObjectValue mapsRow = new();
        mapsRow.Add("maps", maps);
        ObjectValue components = new();
        components.Add(AssetComponent, assetRow);
        components.Add(MapsComponent, mapsRow);
        if (schemes.Items.Count > 0)
        {
            ObjectValue schemesRow = new();
            schemesRow.Add("controlSchemes", schemes);
            components.Add(SchemesComponent, schemesRow);
        }
        return components;
    }

    private static ObjectValue ActionOf(FieldReader action, GapReport gaps, string file)
    {
        ObjectValue row = new();
        row.Add("name", ScalarValue.FromText(action.Text("m_Name")));
        long type = action.Integer("m_Type");
        row.Add("type", ScalarValue.FromText(type >= 0 && type < ActionTypes.Length ? ActionTypes[type] : throw new InvalidDataException($"{file}: input action type {type} is not a known action type")));
        row.Add("id", ScalarValue.FromText(action.Text("m_Id")));
        row.Add("expectedControlType", ScalarValue.FromText(action.Text("m_ExpectedControlType")));
        row.Add("processors", ScalarValue.FromText(action.Text("m_Processors")));
        row.Add("interactions", ScalarValue.FromText(action.Text("m_Interactions")));
        row.Add("initialStateCheck", ScalarValue.FromBoolean((action.Integer("m_Flags") & InitialStateCheckFlag) != 0));
        row.Add("priority", ScalarValue.FromInteger(0));
        foreach (FieldReader singleton in action.Records("m_SingletonActionBindings"))
        {
            gaps.Add(GapCategories.UnsupportedLayout, "input action with singleton bindings", file);
            singleton.Done();
        }
        action.Done();
        return row;
    }

    private static ObjectValue BindingOf(FieldReader binding)
    {
        ObjectValue row = new();
        row.Add("name", ScalarValue.FromText(binding.Text("m_Name")));
        row.Add("id", ScalarValue.FromText(binding.Text("m_Id")));
        row.Add("path", ScalarValue.FromText(binding.Text("m_Path")));
        row.Add("interactions", ScalarValue.FromText(binding.Text("m_Interactions")));
        row.Add("processors", ScalarValue.FromText(binding.Text("m_Processors")));
        row.Add("groups", ScalarValue.FromText(binding.Text("m_Groups")));
        row.Add("action", ScalarValue.FromText(binding.Text("m_Action")));
        long flags = binding.Integer("m_Flags");
        row.Add("isComposite", ScalarValue.FromBoolean((flags & CompositeFlag) != 0));
        row.Add("isPartOfComposite", ScalarValue.FromBoolean((flags & PartOfCompositeFlag) != 0));
        binding.Done();
        return row;
    }

    private static ObjectValue SchemeOf(FieldReader scheme)
    {
        ObjectValue row = new();
        row.Add("name", ScalarValue.FromText(scheme.Text("m_Name")));
        row.Add("bindingGroup", ScalarValue.FromText(scheme.Text("m_BindingGroup")));
        ArrayValue devices = new();
        foreach (FieldReader device in scheme.Records("m_DeviceRequirements"))
        {
            ObjectValue entry = new();
            entry.Add("devicePath", ScalarValue.FromText(device.Text("m_ControlPath")));
            long flags = device.Integer("m_Flags");
            entry.Add("isOptional", ScalarValue.FromBoolean((flags & OptionalDeviceFlag) != 0));
            entry.Add("isOR", ScalarValue.FromBoolean((flags & OrDeviceFlag) != 0));
            device.Done();
            devices.Items.Add(entry);
        }
        row.Add("devices", devices);
        scheme.Done();
        return row;
    }
}
