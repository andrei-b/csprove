using MiniRattle;

public static class Recursion
{
    [Requires("0 <= n && n <= 12")]
    [Decreases("n")]
    [Ensures("result == factorial(n)")]
    public static int Factorial(int n) => n == 0 ? 1 : checked(n * Factorial(n - 1));

    // Structural induction on a nonempty prefix. Removing the last element leaves a smaller prefix.
    [Requires("a != null && 1 <= count && count <= a.Length")]
    [Decreases("count")]
    [Ensures("forall(j, 0, count, a[j] <= result)")]
    [Ensures("exists(j, 0, count, a[j] == result)")]
    public static int PrefixMaximum(int[] a, int count)
    {
        if (count == 1) return a[0];
        int previous = PrefixMaximum(a, count - 1);
        int last = a[count - 1];
        return previous > last ? previous : last;
    }

    // Structural induction on the suffix a[start..]. No new array is allocated.
    [Requires("a != null && 0 <= start && start <= a.Length")]
    [Decreases("a.Length - start")]
    [Ensures("result == -1 || (start <= result && result < a.Length && a[result] == key)")]
    [Ensures("result != -1 || forall(j, start, a.Length, a[j] != key)")]
    [Ensures("forall(j, start, result, a[j] != key)")]
    public static int FindFirst(int[] a, int start, int key)
    {
        if (start == a.Length) return -1;
        if (a[start] == key) return start;
        return FindFirst(a, start + 1, key);
    }

    [Requires("n >= 0")]
    [Decreases("n")]
    [Ensures("2 * result <= n && n <= 2 * result + 1")]
    public static int FloorHalf(int n) => n == 0 ? 0 : CeilHalf(n - 1);

    [Requires("size >= 0")]
    [Decreases("size")]
    [Ensures("2 * result - 1 <= size && size <= 2 * result")]
    public static int CeilHalf(int size) => size == 0 ? 0 : 1 + FloorHalf(size - 1);

    [Requires("n >= 0 && n <= 1000")]
    [Decreases("n")]
    [Ensures("result == n")]
    public static int SplitCount(int n)
    {
        if (n <= 1) return n;
        int left = n / 2;
        return SplitCount(left) + SplitCount(n - left);
    }

    // Divide a nonempty interval into two strictly shorter nonempty children.
    [Requires("a != null && 0 <= lo && lo < hi && hi <= a.Length")]
    [Decreases("hi - lo")]
    [Ensures("forall(j, lo, hi, a[j] <= result)")]
    [Ensures("exists(j, lo, hi, a[j] == result)")]
    public static int RangeMaximum(int[] a, int lo, int hi)
    {
        if (hi - lo == 1) return a[lo];
        int mid = lo + (hi - lo) / 2;
        int left = RangeMaximum(a, lo, mid);
        int right = RangeMaximum(a, mid, hi);
        return left > right ? left : right;
    }
}
