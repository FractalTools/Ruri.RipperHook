namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed record RecordEntry(string ClassName, bool Enabled, string Name, string HostName, ObjectValue Fields, Guid Self, Func<IReadOnlyList<IReadOnlyList<ChildRecord>>> Children, Func<string, ObjectValue?> Sibling);

internal sealed record ChildRecord(RecordClass Row, ObjectValue Fields, ReferenceValue Reference);
