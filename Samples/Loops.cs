using MiniRattle;

public static class Loops
{
    [Requires("n >= 0 && n <= 10000")]
    [Ensures("result * 2 == n * (n + 1)")]
    public static int Sum(int n)
    {
        int sum = 0, i = 0;
        while (i < n)
        {
            Contract.Invariant("i >= 0 && i <= n");
            Contract.Invariant("2 * sum == i * (i + 1)");
            Contract.Decreases("n - i");
            i++;
            sum += i;
        }
        return sum;
    }

    [Requires("n >= 0")]
    [Ensures("result == n")]
    public static int Count(int n)
    {
        int i = 0;
        while (i < n)
        {
            Contract.Bind("i", i);
            Contract.Invariant("0 <= i && i <= n");
            Contract.Decreases("n - i");
            i++;
        }
        return i;
    }

    [Requires("n >= 0")]
    [Ensures("result == 0")]
    public static int Drain(int n)
    {
        while (n > 0)
        {
            Contract.Invariant("n >= 0");
            Contract.Decreases("n");
            n--;
        }
        return n;
    }

    [Requires("n >= 0 && n <= 10000")]
    [Ensures("result * 2 == n * (n + 1)")]
    public static int ViaSum(int n) => Sum(n);
}
