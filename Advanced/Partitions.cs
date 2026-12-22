using MiniRattle;

public static class Partitions
{
    // First insertion position, including when key is absent or repeated.
    [Requires("a != null")]
    [Requires("forall(j, 0, a.Length, forall(k, j, a.Length, a[j] <= a[k]))")]
    [Ensures("0 <= result && result <= a.Length")]
    [Ensures("forall(j, 0, result, a[j] < key)")]
    [Ensures("forall(j, result, a.Length, a[j] >= key)")]
    public static int LowerBound(int[] a, int key)
    {
        int lo = 0, hi = a.Length;
        while (lo < hi)
        {
            Contract.Bind("lo", lo);
            Contract.Bind("hi", hi);
            Contract.Invariant("0 <= lo && lo <= hi && hi <= a.Length");
            Contract.Invariant("forall(j, 0, lo, a[j] < key)");
            Contract.Invariant("forall(j, hi, a.Length, a[j] >= key)");
            Contract.Decreases("hi - lo");
            int mid = lo + (hi - lo) / 2;
            if (a[mid] < key) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    [Requires("a != null && a.Length > 0")]
    [Ensures("0 <= result && result < a.Length")]
    [Ensures("forall(j, 0, a.Length, a[j] <= a[result])")]
    [Ensures("forall(j, 0, result, a[j] < a[result])")]
    public static int FirstMaximum(int[] a)
    {
        int best = 0, i = 1;
        while (i < a.Length)
        {
            Contract.Bind("best", best);
            Contract.Bind("i", i);
            Contract.Invariant("1 <= i && i <= a.Length && 0 <= best && best < i");
            Contract.Invariant("forall(j, 0, i, a[j] <= a[best])");
            Contract.Invariant("forall(j, 0, best, a[j] < a[best])");
            Contract.Decreases("a.Length - i");
            if (a[i] > a[best]) best = i;
            i++;
        }
        return best;
    }
}
