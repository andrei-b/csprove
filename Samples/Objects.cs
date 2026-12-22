using MiniRattle;

[Invariant("0 <= Battery && Battery <= 100")]
[Invariant("Charging implies !Moving")]
[Invariant("Moving implies Online")]
public sealed class Robot
{
    public int Battery;
    public bool Online, Moving, Charging;

    [Requires("0 <= level && level <= 100")]
    [Modifies("Battery", "Online")]
    [Ensures("Battery == level && Online && !Charging && !Moving")]
    public Robot(int level)
    {
        Battery = level;
        Online = true;
    }

    [Requires("amount > 0 && Battery >= amount")]
    [Modifies("Battery")]
    [Ensures("Battery == old(Battery) - amount")]
    public void ConsumeEnergy(int amount) => Battery -= amount;

    [Modifies("Charging", "Moving")]
    [Ensures("Charging && !Moving && Battery == old(Battery)")]
    public void StartCharging()
    {
        Charging = true;
        Moving = false;
    }

    [Modifies("Moving")]
    [Ensures("Moving == (Online && !Charging && Battery > 0)")]
    [Ensures("result == Moving")]
    public bool TryMove()
    {
        if (Online && !Charging && Battery > 0) Moving = true;
        else Moving = false;
        return Moving;
    }
}

[Invariant("Reserved == (Owner != null)")]
public sealed class Station
{
    public Robot? Owner;
    public bool Reserved;

    [Requires("Owner == null && robot != null && robot.Online")]
    [Modifies("Owner", "Reserved")]
    [Ensures("Owner == robot && Reserved")]
    public void Reserve(Robot robot)
    {
        Owner = robot;
        Reserved = true;
    }

    [Ensures("result == Owner")]
    [Ensures("Reserved == (result != null)")]
    public Robot? GetOwner() => Owner;

    [Requires("Reserved")]
    [Modifies("Owner", "Reserved")]
    [Ensures("old(Owner) != null && Owner == null && !Reserved")]
    public void Release()
    {
        Owner = null;
        Reserved = false;
    }
}

public static class Fleet
{
    [Requires("source != null && target != null && source != target")]
    [Requires("source.Battery > 0 && target.Battery < 100")]
    [Modifies("source.Battery", "target.Battery")]
    [Ensures("source.Battery == old(source.Battery) - 1")]
    [Ensures("target.Battery == old(target.Battery) + 1")]
    [Ensures("source.Battery + target.Battery == old(source.Battery + target.Battery)")]
    public static void Transfer(Robot source, Robot target)
    {
        source.Battery--;
        target.Battery++;
    }

    [Requires("a != null && a == b")]
    [Modifies("a.Battery")]
    [Ensures("a.Battery == 100 && b.Battery == 100")]
    public static void ChargeAlias(Robot a, Robot b) => b.Battery = 100;
}
