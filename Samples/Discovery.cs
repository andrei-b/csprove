// No handwritten contracts. The normal verification registry skips these methods.
public static class Discovery
{
    public static int Larger(int a, int b) => a > b ? a : b;

    public static int Clamp(int x, int lo, int hi)
    {
        if (x < lo) return lo;
        if (x > hi) return hi;
        return x;
    }

    public static int Add(int a, int b) => unchecked(a + b);
    public static int Magnitude(int x) => x < 0 ? unchecked(-x) : x;
    public static int Scale(int x) => unchecked(3 * x + 7);
    public static bool Toggle(bool enabled) => !enabled;
    public static int Size(int[] items) => items.Length;
}
