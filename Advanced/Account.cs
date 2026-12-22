using MiniRattle;

[Invariant("Balance >= 0")]
public sealed class Account
{
    public int Balance;

    [Requires("balance >= 0")]
    [Modifies("Balance")]
    [Ensures("Balance == balance")]
    public Account(int balance) => Balance = balance;

    [Requires("from != null && to != null && from != to && amount > 0")]
    [Modifies("from.Balance", "to.Balance")]
    [Ensures("result == (old(from.Balance) >= amount && old(to.Balance) <= int.MaxValue - amount)")]
    [Ensures("result implies (from.Balance == old(from.Balance) - amount && to.Balance == old(to.Balance) + amount)")]
    [Ensures("!result implies (from.Balance == old(from.Balance) && to.Balance == old(to.Balance))")]
    [Ensures("from.Balance + to.Balance == old(from.Balance + to.Balance)")]
    public static bool TryTransfer(Account from, Account to, int amount)
    {
        if (from.Balance < amount || to.Balance > int.MaxValue - amount) return false;
        from.Balance -= amount;
        to.Balance += amount;
        return true;
    }
}
