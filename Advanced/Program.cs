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
        for (int start = 0; start <= length; start++)
        {
            foreach (int key in values)
                Check(Recursion.FindFirst(a, start, key) == Array.IndexOf(a, key, start));
            if (start > 0) Check(Recursion.PrefixMaximum(a, start) == a.Take(start).Max());
            for (int end = start+1; end <= length; end++)
                Check(Recursion.RangeMaximum(a,start,end) == a[start..end].Max());
        }
        var copy = a.ToArray();
        Collections.Fill(copy, int.MinValue);
        Check(copy.All(x => x == int.MinValue));
        var queue = new Queue<int>(a);
        if (length > 0)
        {
            copy = a.ToArray();
            Collections.Swap(copy, 0, length-1);
            Check(copy[0] == a[^1] && copy[^1] == a[0] && copy.Skip(1).Take(length-2).SequenceEqual(a.Skip(1).Take(length-2)));
            Check(Collections.Rotate(queue) == a[0] && queue.SequenceEqual(a.Skip(1).Append(a[0])));
        }
        Check(Collections.DrainQueue(queue) == length && queue.Count == 0);
        var items = a.ToList();
        Collections.Append(items, int.MaxValue);
        Check(items.SequenceEqual(a.Append(int.MaxValue)));
        Check(Collections.Replace(items, length, 0) == int.MaxValue && items.SequenceEqual(a.Append(0)));
        Check(Collections.RemoveFirst(items) == a.Append(0).First() && items.SequenceEqual(a.Append(0).Skip(1)));
        var stack = new Stack<int>(a);
        Check(Collections.PushPop(stack, int.MinValue) == int.MinValue && stack.SequenceEqual(a.Reverse()));
        int[] sorted = a.Order().ToArray();
        foreach (int key in values)
            Check(Partitions.LowerBound(sorted, key) == sorted.Count(x => x < key));
    }
    Visit(0);
}

foreach (int key in values)
foreach (int value in values)
{
    var map = new Dictionary<int,int>();
    Check(Collections.GetOrAdd(map, key, value) == value && map[key] == value);
    Check(Collections.GetOrAdd(map, key, ~value) == value && map.Count == 1);
    Collections.Put(map, ~key, ~value, key);
    Check(map[~key] == ~value && map[key] == value);
    Check(Collections.Take(map, key) == value && !map.ContainsKey(key) && map[~key] == ~value);
}

int product = 1;
for (int n = 0; n <= 12; n++)
{
    if (n > 0) product *= n;
    Check(Recursion.Factorial(n) == product);
}
for (int n = 0; n <= 1000; n++)
{
    Check(Recursion.FloorHalf(n) == n/2);
    Check(Recursion.CeilHalf(n) == (n+1)/2);
    Check(Recursion.SplitCount(n) == n);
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
