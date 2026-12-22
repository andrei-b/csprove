using MiniRattle;

public static class Fixtures
{
    [Requires("x < 0")]
    [Requires("x >= 0")]
    [Ensures("result == 12")]
    public static int Vacuous(int x) => 12;

    [Ensures("result == y")]
    public static int Typo(int x) => x;

    [Ensures("result == (x + 1")]
    public static int Malformed(int x) => x;

    [Requires("result > 0")]
    [Ensures("true")]
    public static int Future(int x) => x;

    [Ensures("x + 1")]
    public static int WrongType(int x) => x;

    [Requires("x == 0")]
    public static int Missing(int x) => x;

    [Ensures("result >= 0")]
    public static int Call(int x) => Math.Abs(x);

    [Ensures("result == 0")]
    public static int UnsupportedMath(int x) => Math.Sign(x);

    [Ensures("true")]
    public static int InvalidLimits(int x, int lo, int hi) => Math.Clamp(x, lo, hi);

    [Ensures("result >= lo && result <= hi")]
    [Requires("lo <= hi")]
    public static int NestedLimits(int x, int lo, int hi) => Math.Min(hi, Math.Max(lo, x));

    [Requires("x != long.MinValue")]
    [Ensures("result >= 0 && result <= 100")]
    public static long LongLimits(long x) => Math.Clamp(Math.Abs(x), 0L, 100L);

    [Ensures("result == 0")]
    public static int Loop(int n)
    {
        while (n > 0) n--;
        return n;
    }

    [Ensures("true")]
    public static long Long(long x) => x;

    [Ensures("true")]
    [Requires("a != int.MinValue")]
    public static int Divide(int a, int b) => a / b;

    [Requires("a == int.MinValue && b == -1")]
    [Ensures("true")]
    public static int DivideOverflow(int a, int b) => a / b;

    [Ensures("result == x || result == 0")]
    public static int Guard(int x, int d) => d == 1 ? x / d : 0;

    [Requires("x == -2147483648")]
    [Ensures("true")]
    public static int Subtract(int x) => checked(x - 1);

    [Requires("x == 50000")]
    [Ensures("true")]
    public static int Square(int x) => checked(x * x);

    [Requires("x >= -100 && x <= 100")]
    [Ensures("result == 2 + x * 3")]
    public static int Multiply(int x) => checked(2 + x * 3);

    [Ensures("result == 0")]
    public static int Local(int x)
    {
        int copy = x;
        x = unchecked(x + 1);
        return unchecked(x - copy - 1);
    }

    [Requires("x != int.MaxValue")]
    [Ensures("result == x + 1")]
    public static int Reassign(int x) { x++; return x; }

    [Ensures("!(result < 0) && result <= 8")]
    public static int Constant() => 8;

    [Ensures("result == 7")]
    public static int WrongConstant() => -17;

    [Ensures("result == e - a")]
    [Requires("a == 7 && e > 0")]
    public static int Fifth(int a, int b, int c, int d, int e) => e - a;

    [Ensures("result == 1 || result == 0")]
    [Ensures("result != 1 || (x >= 0 && x < 5)")]
    [Ensures("(x >= 0 && x < 5) || result == 0")]
    [Ensures("x < 0 || x >= 5 || result == 1")]
    public static int Range(int x) => (uint)x < 5u ? 1 : 0;

    [Ensures("result == x - 1")]
    [Requires("x > int.MinValue")]
    public static int WrongBranch(int x) => x == 42 ? x + 1 : unchecked(x - 1);

    [Ensures("result == -x")]
    public static int Neg(int x) => unchecked(-x);

    public static int Ignored(int x) => x;
}

public static class CallTests
{
    [MiniRattle.Ensures("true")]
    public static int CycleA(int x) => CycleB(x);
    [MiniRattle.Ensures("true")]
    public static int CycleB(int x) => CycleA(x);
    [MiniRattle.Ensures("true")]
    public static int BadDependency(int x) => Fixtures.WrongConstant();
    [MiniRattle.Ensures("true")]
    public static int Weak(int x) => x;
    [MiniRattle.Ensures("result == x")]
    public static int NeedsMore(int x) => Weak(x);
    [MiniRattle.Ensures("result == x")]
    public static int Unspecified(int x) => Identity(x);
    static int Identity(int x) => x;
}

public static class TypeFixtures
{
    [MiniRattle.Ensures("result == 1")]
    public static bool BadBool(bool x) => x;
    [MiniRattle.Ensures("result")]
    public static int BadNumber(int x) => x;
    [MiniRattle.Ensures("true")]
    public static double Floating(double x) => x;
    [MiniRattle.Ensures("result == x")]
    public static ulong Widen(uint x) => x;
    [MiniRattle.Ensures("true")]
    public static uint UnsignedOverflow(uint x) => checked(x + 1);
    [MiniRattle.Ensures("result >= short.MinValue && result <= short.MaxValue")]
    public static short SignedLimit(short x) => x;
    [MiniRattle.Ensures("result == x")]
    public static long Relay(long x) => LongIdentity(x);
    [MiniRattle.Ensures("result == x")]
    public static long LongIdentity(long x) => x;
}

public static class Boundaries
{
    [MiniRattle.Ensures("result >= long.MinValue && result <= long.MaxValue")]
    public static long SignedBounds(long x) => x;
    [MiniRattle.Ensures("result <= ulong.MaxValue && result >= ulong.MinValue && result <= 18446744073709551615")]
    public static ulong UnsignedBounds(ulong x) => x;
    [MiniRattle.Ensures("result >= sbyte.MinValue && result <= sbyte.MaxValue")]
    public static sbyte TinyBounds(sbyte x) => x;
    [MiniRattle.Ensures("result <= byte.MaxValue && result >= byte.MinValue")]
    public static byte ByteBounds(byte x) => x;
    [MiniRattle.Requires("x != long.MinValue")]
    [MiniRattle.Ensures("result == -x")]
    public static long DivideNegative(long x) => x / -1L;
    [MiniRattle.Ensures("result <= n")]
    public static ulong FifthUnsigned(ulong n) => n / 5UL;
    [MiniRattle.Ensures("result >= 0")]
    public static ulong DivThree(ulong n) => n / 3UL;
}

public static class LoopTests
{
    [Ensures("true")]
    public static int BadInit(int n)
    {
        while (n > 0)
        {
            Contract.Invariant("n >= 0");
            Contract.Decreases("n");
            n--;
        }
        return n;
    }

    [Requires("n >= 0"), Ensures("true")]
    public static int BadStep(int n)
    {
        while (n > 0)
        {
            Contract.Invariant("n >= 0");
            Contract.Decreases("n");
            n -= 2;
        }
        return n;
    }

    [Requires("n >= 0"), Ensures("result == 0")]
    public static int WeakExit(int n)
    {
        while (n > 0)
        {
            Contract.Invariant("true");
            Contract.Decreases("n");
            n--;
        }
        return n;
    }

    [Requires("n >= 0"), Ensures("true")]
    public static int FlatRank(int n)
    {
        while (n > 0)
        {
            Contract.Invariant("n >= 0");
            Contract.Decreases("1");
            n--;
        }
        return n;
    }

    [Requires("n >= 0"), Ensures("true")]
    public static int NegativeRank(int n)
    {
        while (n > 0)
        {
            Contract.Invariant("n >= 0");
            Contract.Decreases("n - 2");
            n--;
        }
        return n;
    }

    [Ensures("true")]
    public static int NoRank(int n)
    {
        while (n > 0)
        {
            Contract.Invariant("true");
            n--;
        }
        return n;
    }

    [Ensures("true")]
    public static int BoolRank(int n)
    {
        while (n > 0)
        {
            Contract.Invariant("true");
            Contract.Decreases("n > 0");
            n--;
        }
        return n;
    }

    [Requires("n >= 0"), Ensures("result == 0")]
    public static int Stalled(int n)
    {
        while (n > 0)
        {
            Contract.Invariant("n >= 0");
            Contract.Decreases("n");
            if (n != 7) n--;
        }
        return n;
    }

    [Requires("n >= 0 && m >= 0"), Ensures("result == 0")]
    public static int Sequential(int n, int m)
    {
        while (n > 0)
        {
            Contract.Invariant("n >= 0");
            Contract.Decreases("n");
            n--;
        }
        while (m > 0)
        {
            Contract.Invariant("m >= 0");
            Contract.Decreases("m");
            m--;
        }
        return n + m;
    }

    [Requires("n >= 0"), Ensures("true")]
    public static int Wrapped(int n)
    {
        while (n > 0)
        {
            Contract.Invariant("n >= 0 && n * 1 == n");
            Contract.Decreases("n");
            n = unchecked(n + 1);
        }
        return n;
    }
}

public static class ArrayTests
{
    [Requires("a != null && 0 <= i && i < a.Length")]
    [Ensures("result == a[i]")]
    public static int ReadAt(int[] a, int i) => a[i];

    [Requires("a != null && a.Length == 2")]
    [Ensures("true")]
    public static int PastEnd(int[] a) => a[a.Length];

    [Requires("a != null")]
    [Ensures("true")]
    public static int BeforeStart(int[] a) => a[-1 + a.Length - a.Length];

    [Ensures("true")]
    public static int MissingNullCheck(int[] a) => a.Length;

    [Requires("a != null && a.Length == 2")]
    [Ensures("forall(k, 0, a.Length, result >= a[k])")]
    public static int FirstAsMax(int[] a) => a[0];

    [Requires("a != null && a.Length == 0")]
    [Ensures("forall(k, 0, a.Length, false) && !exists(k, 0, a.Length, true)")]
    public static int EmptyRange(int[] a) => 0;

    [Requires("a != null && a.Length == 1")]
    [Ensures("exists(k, 0, a.Length, result == a[k])")]
    public static int NotMember(int[] a) => 0;

    [Requires("a != null && a.Length == 0")]
    [Ensures("forall(k, 0, 1, a[k] == a[k])")]
    public static int InvalidContractRead(int[] a) => 0;

    [Requires("a != null")]
    [Ensures("forall(j, 0, a.Length, a[j])")]
    public static int BadPredicate(int[] a) => 0;

    [Requires("a != null && a.Length > 0")]
    [Ensures("true")]
    public static int Writes(int[] a) => a[0] = 7;

    [Requires("a != null && a.Length == 1")]
    [Ensures("result != -1 || forall(j, 0, a.Length, a[j] != key)")]
    public static int MissedMatch(int[] a, int key) => -1;

    [Requires("a != null && a.Length == 2")]
    [Ensures("result != -1 || forall(j, 0, a.Length, a[j] != key)")]
    public static int UnsortedBinary(int[] a, int key)
    {
        if (a[1] == key) return 1;
        if (a[1] > key && a[0] == key) return 0;
        return -1;
    }

    [Requires("a != null && a.Length == 20")]
    [Ensures("true")]
    public static int LargeBounds(int[] a) => a[20];

    [Requires("n == 3")]
    [Ensures("result == factorial(n)")]
    public static int WrongFactorial(int n) => n;

    [Requires("a != null && a.Length > 0")]
    [Ensures("exists(k, 0, a.Length, a[k] == result)")]
    public static int WrongMaximum(int[] a)
    {
        int i = 0, best = 0;
        while (i < a.Length)
        {
            Contract.Bind("i", i);
            Contract.Bind("best", best);
            Contract.Invariant("0 <= i && i <= a.Length");
            Contract.Invariant("exists(j, 0, i, best == a[j])");
            Contract.Decreases("a.Length - i");
            if (a[i] > best) best = a[i];
            i++;
        }
        return best;
    }
}
