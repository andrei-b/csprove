using MiniRattle;

public static class Examples
{
    [Requires("a >= 0 && b >= 0")]
    [Requires("a <= int.MaxValue - b")]
    [Ensures("result == a + b")]
    [Ensures("result >= a && result >= b")]
    public static int SafeAdd(int a, int b) => a + b;

    [Requires("a >= 0 && b >= 0")]
    [Ensures("result == a + b")]
    public static int BrokenAdd(int a, int b) => unchecked(a + b);

    [Ensures("result >= a && result >= b")]
    [Ensures("result == a || result == b")]
    public static int Max(int a, int b) => a >= b ? a : b;

    [Ensures("result >= 0")]
    public static int BrokenAbs(int x) => x < 0 ? unchecked(-x) : x;

    [Requires("x != int.MinValue")]
    [Ensures("result >= 0 && (result == x || result == -x)")]
    public static int Abs(int x) => x < 0 ? -x : x;

    [Requires("lo <= hi")]
    [Ensures("lo <= result && result <= hi")]
    [Ensures("x < lo || x > hi || result == x")]
    [Ensures("x >= lo || result == lo")]
    [Ensures("x <= hi || result == hi")]
    public static int Clamp(int x, int lo, int hi)
    {
        if (x < lo) return lo;
        if (x > hi) return hi;
        return x;
    }

    [Ensures("result == x + 1")]
    public static int CheckedIncrement(int x) => checked(x + 1);
}
