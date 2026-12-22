int checks = 0;
void Check(bool ok)
{
    if (!ok) throw new Exception($"Advanced example check {checks + 1} failed");
    checks++;
}

int[] values = [int.MinValue, -1, 0, 1, int.MaxValue];
for (int length = 0; length <= 5; length++)
{
    int[] a = new int[length];
    void Visit(int i)
    {
        if (i < length)
        {
            foreach (int value in values)
            {
                a[i] = value;
                Visit(i + 1);
            }
            return;
        }
        if (length > 0) Check(Partitions.FirstMaximum(a) == Array.IndexOf(a, a.Max()));
        int[] sorted = a.Order().ToArray();
        foreach (int key in values)
            Check(Partitions.LowerBound(sorted, key) == sorted.Count(x => x < key));
    }
    Visit(0);
}

int[] balances = [0, 1, 2, int.MaxValue - 1, int.MaxValue];
foreach (int x in balances)
foreach (int y in balances)
foreach (int amount in balances.Skip(1))
{
    var from = new Account(x);
    var to = new Account(y);
    bool expected = x >= amount && (long)y + amount <= int.MaxValue;
    Check(Account.TryTransfer(from, to, amount) == expected);
    Check(from.Balance == (expected ? x - amount : x));
    Check(to.Balance == (expected ? y + amount : y));
}
Console.WriteLine($"Passed {checks} advanced example checks");
