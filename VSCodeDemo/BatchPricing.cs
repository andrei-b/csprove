using MiniRattle;

public static class BatchPricing
{
    // Prove the exact change for every ticket, including prices already in range.
    [Requires("prices != null && 0 <= floor && floor <= cap")]
    [Modifies("prices")]
    [Ensures("forall(j, 0, prices.Length, floor <= prices[j] && prices[j] <= cap)")]
    [Ensures("forall(j, 0, prices.Length, (old(prices[j]) < floor && prices[j] == floor) || (old(prices[j]) > cap && prices[j] == cap) || (floor <= old(prices[j]) && old(prices[j]) <= cap && prices[j] == old(prices[j])))")]
    public static void ApplyLimits(int[] prices, int floor, int cap)
    {
        int i = 0;
        while (i < prices.Length)
        {
            Contract.Bind("i", i);
            Contract.Invariant("0 <= i && i <= prices.Length");
            Contract.Invariant("forall(j, i, prices.Length, prices[j] == old(prices[j]))");
            Contract.Invariant("forall(j, 0, i, floor <= prices[j] && prices[j] <= cap)");
            Contract.Invariant("forall(j, 0, i, (old(prices[j]) < floor && prices[j] == floor) || (old(prices[j]) > cap && prices[j] == cap) || (floor <= old(prices[j]) && old(prices[j]) <= cap && prices[j] == old(prices[j])))");
            Contract.Decreases("prices.Length - i");
            prices[i] = Math.Clamp(prices[i], floor, cap);
            i++;
        }
    }

    // Prove both an upper bound and that some ticket actually attains it.
    [Requires("prices != null && prices.Length > 0 && target >= 0")]
    [Requires("forall(j, 0, prices.Length, prices[j] >= 0)")]
    [Ensures("result >= 0")]
    [Ensures("forall(j, 0, prices.Length, prices[j] - target <= result && target - prices[j] <= result)")]
    [Ensures("exists(j, 0, prices.Length, prices[j] - target == result || target - prices[j] == result)")]
    public static int LargestDeviation(int[] prices, int target)
    {
        int best = Math.Abs(checked(prices[0] - target));
        int i = 1;
        while (i < prices.Length)
        {
            Contract.Bind("i", i);
            Contract.Bind("best", best);
            Contract.Invariant("1 <= i && i <= prices.Length && best >= 0");
            Contract.Invariant("forall(j, 0, i, prices[j] - target <= best && target - prices[j] <= best)");
            Contract.Invariant("exists(j, 0, i, prices[j] - target == best || target - prices[j] == best)");
            Contract.Decreases("prices.Length - i");
            best = Math.Max(best, Math.Abs(checked(prices[i] - target)));
            i++;
        }
        return best;
    }
}
