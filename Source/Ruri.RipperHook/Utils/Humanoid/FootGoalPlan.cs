namespace Ruri.RipperHook.Humanoid;

public readonly struct FootGoalPlan
{
    public readonly int Tx, Ty, Tz, Qx, Qy, Qz, Qw;

    private FootGoalPlan(IReadOnlyDictionary<string, int> index, string foot)
    {
        static int Find(IReadOnlyDictionary<string, int> index, string attribute)
            => index.TryGetValue(attribute, out int column) ? column : -1;

        Tx = Find(index, foot + "T.x"); Ty = Find(index, foot + "T.y"); Tz = Find(index, foot + "T.z");
        Qx = Find(index, foot + "Q.x"); Qy = Find(index, foot + "Q.y"); Qz = Find(index, foot + "Q.z"); Qw = Find(index, foot + "Q.w");
    }

    internal static FootGoalPlan Bind(IReadOnlyDictionary<string, int> index, string foot) => new(index, foot);

    public bool IsBound => Tx >= 0 && Ty >= 0 && Tz >= 0 && Qx >= 0 && Qy >= 0 && Qz >= 0 && Qw >= 0;
}
