namespace Ruri.RipperHook.Humanoid;

public readonly struct GoalPlan
{
    public readonly int Tx, Ty, Tz, Qx, Qy, Qz, Qw;

    private GoalPlan(IReadOnlyDictionary<string, int> index, string goal)
    {
        static int Find(IReadOnlyDictionary<string, int> index, string attribute)
            => index.TryGetValue(attribute, out int column) ? column : -1;

        Tx = Find(index, goal + "T.x"); Ty = Find(index, goal + "T.y"); Tz = Find(index, goal + "T.z");
        Qx = Find(index, goal + "Q.x"); Qy = Find(index, goal + "Q.y"); Qz = Find(index, goal + "Q.z"); Qw = Find(index, goal + "Q.w");
    }

    internal static GoalPlan Bind(IReadOnlyDictionary<string, int> index, string goal) => new(index, goal);

    public bool IsBound => Tx >= 0 && Ty >= 0 && Tz >= 0 && Qx >= 0 && Qy >= 0 && Qz >= 0 && Qw >= 0;
}
