namespace Ruri.RipperHook.AzureNihilEngine;

internal static class InputActionReferenceDecoder
{
    private const string ClassName = "InputActionReference";
    private const string Component = "Ruri.ComponentSpace.InputActionReferenceSC";

    public static ObjectValue Decode(ObjectValue source, AzureNihilEngineMapping mapping, GapReport gaps, string file)
    {
        FieldReader reference = new(source, ClassName, string.Empty, mapping, gaps, file);
        ObjectValue row = new();
        row.Add("asset", reference.Any("m_Asset"));
        row.Add("actionId", ScalarValue.FromText(reference.Text("m_ActionId")));
        reference.Done();
        ObjectValue components = new();
        components.Add(Component, row);
        return components;
    }
}
