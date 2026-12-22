using MiniRattle;

public static class Calls
{
    [Ensures("result >= a && result >= b && result >= c")]
    [Ensures("result == a || result == b || result == c")]
    public static int Max3(int a, int b, int c) => Examples.Max(Examples.Max(a, b), c);

    [Ensures("result >= 0")]
    public static int Magnitude(int x) => x == int.MinValue ? int.MaxValue : Examples.Abs(x);

    [Ensures("result >= 0")]
    public static int BrokenMagnitude(int x) => Examples.Abs(x);

    [Requires("0 <= battery && battery <= 100 && cost >= 0")]
    [Ensures("0 <= result && result <= battery")]
    public static int RemainingBattery(int battery, int cost) => Everyday.StockLeft(battery, cost);
}
