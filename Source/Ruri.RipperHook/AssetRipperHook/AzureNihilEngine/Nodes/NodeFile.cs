using AssetRipper.Assets;

namespace Ruri.RipperHook.AzureNihilEngine;

internal sealed class NodeFile(long rootKey, bool isScene, IReadOnlyList<NodeObject> objects, Dictionary<IUnityObjectBase, long> hosts)
{
    public long RootKey { get; } = rootKey;

    public bool IsScene { get; } = isScene;

    public IReadOnlyList<NodeObject> Objects { get; } = objects;

    public long ParentOf(NodeObject node) => node.ParentKey != 0 ? node.ParentKey : IsScene ? RootKey : 0;

    public long KeyOf(IUnityObjectBase asset) => hosts.GetValueOrDefault(asset, asset.PathID);

    public ReferenceValue Reference(Guid fileGuid, long key) => ReferenceValue.To(fileGuid, key, key == RootKey).AsLocal();

    public string NameOf(NodeObject node) => (names ??= UniqueNames()).GetValueOrDefault(node.Key, string.Empty);

    private Dictionary<long, string>? names;

    private Dictionary<long, string> UniqueNames()
    {
        NodeNames scopes = new();
        Dictionary<long, string> result = new();
        foreach (NodeObject node in Objects)
        {
            if (node.Name.Length > 0)
            {
                result[node.Key] = scopes.Unique(ParentOf(node), node.Name);
            }
        }
        return result;
    }
}
