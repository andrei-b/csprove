using MiniRattle;

[Invariant("0 <= Level && Level <= 100")]
[Invariant("Active implies Level > 0")]
public sealed class Meter
{
    public int Level;
    public bool Active;

    [Modifies("Level")]
    [Ensures("Level == start")]
    public Meter(int start) => Level = start;

    [Requires("Level == 0")]
    [Modifies("Level")]
    [Ensures("true")]
    public void Underflow() => Level--;

    [Modifies("Level")]
    [Ensures("Level == 50")]
    public void UndeclaredWrite()
    {
        Level = 50;
        Active = false;
    }

    [Ensures("Level == old(this.Level)")]
    public void RestoredWrite()
    {
        int initial = Level;
        Level = 42;
        Level = initial;
    }

    [Requires("Level < 98")]
    [Modifies("this.Level")]
    [Ensures("Level == old(Level) + 1")]
    public void WrongDelta() => Level += 2;

    [Modifies("Level")]
    [Ensures("true")]
    public void BadBranch(bool drain)
    {
        if (drain) Level = 0;
    }

    [Modifies("Unknown")]
    [Ensures("true")]
    public void TypoField() { }

    [Requires("old(Level) == 1")]
    [Ensures("true")]
    public void OldInRequires() { }

    [Ensures("result == this")]
    public Meter? WrongIdentity() => null;

    [Ensures("result == Level")]
    public int ReadLevel() => Level;

    [Requires("other != null")]
    [Modifies("other.Level")]
    [Ensures("Level == old(Level)")]
    public void AliasBug(Meter other) => other.Level = 100;

    [Requires("other != null && other != this")]
    [Modifies("other.Level")]
    [Ensures("Level == old(Level) && other.Level == 100")]
    public void Separate(Meter other)
    {
        var alias = other;
        alias.Level = 100;
    }

    [Requires("other != null && other != this")]
    [Modifies("Level")]
    [Ensures("true")]
    public void WrongObject(Meter other) => other.Level = 100;

    [Ensures("true")]
    public static int NullRead(Meter meter) => meter.Level;

    [Ensures("meter == null implies result == 0")]
    [Ensures("meter != null implies result == meter.Level")]
    public static int SafeRead(Meter? meter) => meter == null ? 0 : meter.Level;

    [Requires("Level < 0")]
    [Ensures("true")]
    public void ContradictsInvariant() { }

    [Requires("Active && Level == 1")]
    [Modifies("Level", "Active")]
    [Ensures("Level == 0 && !Active")]
    public void TemporarilyInvalid()
    {
        Level = 0;
        Active = false;
    }

    [Ensures("true")]
    public int ObjectCall() => ReadLevel();

    [Modifies("Level")]
    [Ensures("true")]
    public void NegativeLoop(int n)
    {
        while (n > 0) n--;
    }
}

[Invariant("Reading > 0")]
public sealed class Gauge
{
    public int Reading = 1;
    public int CurrentReading() => Reading;
    public void SilentWrite() => Reading = 2;
}

[Invariant("Ready")]
public sealed class Uninitialized
{
    public bool Ready;
}
