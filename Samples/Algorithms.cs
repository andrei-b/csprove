using MiniRattle;

public static class Algorithms
{
    // 13! exceeds Int32.MaxValue.
    [Requires("0 <= n && n <= 12")]
    [Ensures("result == factorial(n)")]
    public static int Factorial(int n)
    {
        int i = 0, product = 1;
        while (i < n)
        {
            Contract.Bind("i", i);
            Contract.Bind("product", product);
            Contract.Invariant("0 <= i && i <= n");
            Contract.Invariant("product == factorial(i)");
            Contract.Decreases("n - i");
            i++;
            product = checked(product * i);
        }
        return product;
    }

    [Requires("a != null")]
    [Ensures("result == -1 || (0 <= result && result < a.Length && a[result] == key)")]
    [Ensures("result != -1 || forall(j, 0, a.Length, a[j] != key)")]
    [Ensures("forall(j, 0, result, a[j] != key)")]
    public static int LinearSearch(int[] a, int key)
    {
        int i = 0;
        while (i < a.Length)
        {
            Contract.Bind("i", i);
            Contract.Invariant("0 <= i && i <= a.Length");
            Contract.Invariant("forall(j, 0, i, a[j] != key)");
            Contract.Decreases("a.Length - i");
            if (a[i] == key) return i;
            i++;
        }
        return -1;
    }

    [Requires("a != null")]
    [Requires("forall(j, 0, a.Length, forall(k, j, a.Length, a[j] <= a[k]))")]
    [Ensures("result == -1 || (0 <= result && result < a.Length && a[result] == key)")]
    [Ensures("result != -1 || forall(j, 0, a.Length, a[j] != key)")]
    public static int BinarySearch(int[] a, int key)
    {
        int lo = 0, hi = a.Length;
        while (lo < hi)
        {
            Contract.Bind("lo", lo);
            Contract.Bind("hi", hi);
            Contract.Invariant("0 <= lo && lo <= hi && hi <= a.Length");
            Contract.Invariant("forall(j, 0, lo, a[j] < key)");
            Contract.Invariant("forall(j, hi, a.Length, a[j] > key)");
            Contract.Decreases("hi - lo");
            int mid = lo + (hi - lo) / 2;
            int value = a[mid];
            if (value == key) return mid;
            if (value < key) lo = mid + 1;
            else hi = mid;
        }
        return -1;
    }

    [Requires("a != null && a.Length > 0")]
    [Ensures("forall(j, 0, a.Length, result >= a[j])")]
    [Ensures("exists(j, 0, a.Length, result == a[j])")]
    public static int Maximum(int[] a)
    {
        int best = a[0], i = 1;
        while (i < a.Length)
        {
            Contract.Bind("i", i);
            Contract.Bind("best", best);
            Contract.Invariant("1 <= i && i <= a.Length");
            Contract.Invariant("forall(j, 0, i, best >= a[j])");
            Contract.Invariant("exists(j, 0, i, best == a[j])");
            Contract.Decreases("a.Length - i");
            if (a[i] > best) best = a[i];
            i++;
        }
        return best;
    }
}
