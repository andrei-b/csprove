using MiniRattle;

public static class Typed
{
    [Ensures("result == (online && !charging && battery > 0)")]
    public static bool CanMove(bool online, bool charging, byte battery)
        => online && !charging && battery > 0;

    [Ensures("result == (connected && level > 0)")]
    public static bool Ready(bool connected, byte level) => CanMove(connected, false, level);

    [Ensures("result == !enabled")]
    public static bool BrokenToggle(bool enabled) => enabled;

    [Ensures("result == a + b")]
    public static long WideSum(int a, int b) => (long)a + b;

    [Ensures("result == a + b")]
    public static long BrokenWideSum(int a, int b) => unchecked(a + b);

    [Requires("x < long.MaxValue")]
    [Ensures("result == x + 1")]
    public static long Increment64(long x) => checked(x + 1);

    [Ensures("result == x + 1")]
    public static long BrokenIncrement64(long x) => unchecked(x + 1);

    [Ensures("result >= a && result >= b && (result == a || result == b)")]
    public static uint Larger(uint a, uint b) => a > b ? a : b;

    [Requires("n > 0")]
    [Ensures("result == n - 1")]
    public static ulong Countdown(ulong n) => checked(n - 1);

    [Ensures("result == n + 1")]
    public static ulong BrokenCounter(ulong n) => unchecked(n + 1);

    [Ensures("result == x + 1")]
    public static byte BrokenByte(byte x) => unchecked((byte)(x + 1));

    [Ensures("result == x + 1")]
    public static byte CheckedByte(byte x) => checked((byte)(x + 1));

    [Ensures("result == x + y")]
    public static short Combine(sbyte x, sbyte y) => checked((short)(x + y));

    [Ensures("result == code && result <= char.MaxValue")]
    public static ushort CodeUnit(char code) => code;

    [Ensures("result == (code >= 48 && code <= 57)")]
    public static bool IsDigit(char code) => code >= '0' && code <= '9';
}
