using MiniRattle;

public static class RecursionBugs
{
    [Ensures("true")]
    public static int Unranked(int n) => n <= 0 ? 0 : Unranked(n - 1);

    [Requires("n >= 0"), Decreases("n"), Ensures("result == n")]
    public static int Stuck(int n) => n == 0 ? 0 : Stuck(n);

    [Requires("n >= 0"), Decreases("n"), Ensures("true")]
    public static int LeavesDomain(int n) => n == 0 ? 0 : LeavesDomain(n - 2);

    [Decreases("n"), Ensures("true")]
    public static int NegativeMeasure(int n) => n <= 0 ? 0 : NegativeMeasure(n - 1);

    [Requires("n >= 0"), Decreases("n"), Ensures("result == n")]
    public static int BadBase(int n) => n == 0 ? 1 : 1 + BadBase(n - 1);

    [Requires("n >= 0"), Decreases("n"), Ensures("result == n")]
    public static int BadStepResult(int n) => n == 0 ? 0 : BadStepResult(n - 1);

    [Requires("n >= 0"), Decreases("n > 0"), Ensures("true")]
    public static int BooleanMeasure(int n) => n == 0 ? 0 : BooleanMeasure(n - 1);

    [Requires("n >= 0"), Decreases("n"), Ensures("result == n")]
    public static int PairLeft(int n) => n == 0 ? 0 : 1 + PairRight(n - 1);

    [Requires("n >= 0"), Decreases("n"), Ensures("result == n")]
    public static int PairRight(int n) => n == 0 ? 7 : 1 + PairLeft(n - 1);

    [Requires("n >= 0"), Ensures("result == n")]
    public static int UsesBrokenPair(int n) => PairLeft(n);

    [Requires("a != null && 0 <= i && i <= a.Length")]
    [Decreases("a.Length - i")]
    [Ensures("true")]
    public static int StuckSuffix(int[] a, int i) => i == a.Length ? 0 : StuckSuffix(a, i);

    [Requires("a != null && 0 <= n && n <= a.Length")]
    [Decreases("n"), Modifies("a"), Ensures("true")]
    public static int RecursiveMutation(int[] a, int n)
    {
        if (n == 0) return 0;
        a[n - 1] = 0;
        return RecursiveMutation(a, n - 1);
    }

    [Requires("n >= 0"), Decreases("n"), Ensures("result == n")]
    public static int CountBack(int n) => n == 0 ? 0 : 1 + CountBack(n - 1);

    [Requires("n >= 0"), Ensures("result == n")]
    public static int CountWrapper(int n) => CountBack(n);

    [Requires("n >= 0"), Decreases("n"), Ensures("false")]
    public static int CircularAssumption(int n) => CircularAssumption(n);

    [Requires("a != null"), Decreases("a[a.Length]"), Ensures("true")]
    public static int UndefinedRank(int[] a) => a.Length == 0 ? 0 : UndefinedRank(a);

    [Requires("n >= 0"), Decreases("n"), Ensures("result == n")]
    public static int GoodLeft(int n) => n == 0 ? 0 : 1 + GoodRight(n - 1);

    [Requires("n >= 0"), Decreases("n"), Ensures("result == n")]
    public static int GoodRight(int n) => n == 0 ? 0 : 1 + GoodLeft(n - 1);
}
