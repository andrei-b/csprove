using MiniRattle;

public static class Collections
{
    [Requires("a != null && 0 <= i && i < a.Length && 0 <= j && j < a.Length")]
    [Modifies("a")]
    [Ensures("a[i] == old(a[j]) && a[j] == old(a[i])")]
    [Ensures("forall(k, 0, a.Length, k == i || k == j || a[k] == old(a[k]))")]
    public static void Swap(int[] a, int i, int j)
    {
        int saved = a[i];
        a[i] = a[j];
        a[j] = saved;
    }

    [Requires("a != null")]
    [Modifies("a")]
    [Ensures("forall(j, 0, a.Length, a[j] == value)")]
    public static void Fill(int[] a, int value)
    {
        int i = 0;
        while (i < a.Length)
        {
            Contract.Bind("i", i);
            Contract.Invariant("0 <= i && i <= a.Length");
            Contract.Invariant("forall(j, 0, i, a[j] == value)");
            Contract.Decreases("a.Length - i");
            a[i] = value;
            i++;
        }
    }

    [Requires("items != null && items.Count > 0")]
    [Modifies("items")]
    [Ensures("result == old(items[0]) && items.Count == old(items.Count) - 1")]
    [Ensures("forall(j, 0, items.Count, items[j] == old(items[j + 1]))")]
    public static int RemoveFirst(List<int> items)
    {
        int first = items[0];
        items.RemoveAt(0);
        return first;
    }

    [Requires("items != null && items.Count < int.MaxValue")]
    [Modifies("items")]
    [Ensures("items.Count == old(items.Count) + 1 && items[items.Count - 1] == value")]
    [Ensures("forall(j, 0, old(items.Count), items[j] == old(items[j]))")]
    public static void Append(List<int> items, int value) => items.Add(value);

    [Requires("stack != null && stack.Count < int.MaxValue")]
    [Modifies("stack")]
    [Ensures("result == value && stack.Count == old(stack.Count)")]
    [Ensures("forall(j, 0, stack.Count, stack[j] == old(stack[j]))")]
    public static int PushPop(Stack<int> stack, int value)
    {
        stack.Push(value);
        return stack.Pop();
    }

    [Requires("queue != null && queue.Count > 0")]
    [Modifies("queue")]
    [Ensures("queue.Count == old(queue.Count) && result == old(queue[0])")]
    [Ensures("queue[queue.Count - 1] == result")]
    [Ensures("forall(j, 1, queue.Count, queue[j - 1] == old(queue[j]))")]
    public static int Rotate(Queue<int> queue)
    {
        int front = queue.Dequeue();
        queue.Enqueue(front);
        return front;
    }

    [Requires("map != null")]
    [Modifies("map")]
    [Ensures("contains(map, key) && result == map[key]")]
    [Ensures("old(contains(map, key)) implies result == old(map[key])")]
    [Ensures("!old(contains(map, key)) implies result == fallback")]
    public static int GetOrAdd(Dictionary<int,int> map, int key, int fallback)
    {
        if (!map.ContainsKey(key)) map.Add(key, fallback);
        return map[key];
    }

    [Requires("map != null && contains(map, key)")]
    [Modifies("map")]
    [Ensures("!contains(map, key) && result == old(map[key])")]
    public static int Take(Dictionary<int,int> map, int key)
    {
        int value = map[key];
        map.Remove(key);
        return value;
    }

    [Requires("queue != null")]
    [Modifies("queue")]
    [Ensures("queue.Count == 0 && result == old(queue.Count)")]
    public static int DrainQueue(Queue<int> queue)
    {
        int removed = 0;
        while (queue.Count > 0)
        {
            Contract.Bind("removed", removed);
            Contract.Invariant("removed >= 0 && removed + queue.Count == old(queue.Count)");
            Contract.Decreases("queue.Count");
            queue.Dequeue();
            removed++;
        }
        return removed;
    }

    [Requires("items != null && 0 <= i && i < items.Count")]
    [Modifies("items")]
    [Ensures("result == old(items[i]) && items[i] == value && items.Count == old(items.Count)")]
    [Ensures("forall(j, 0, items.Count, i == j || items[j] == old(items[j]))")]
    public static int Replace(List<int> items, int i, int value)
    {
        int previous = items[i];
        items[i] = value;
        return previous;
    }

    [Requires("map != null && key != other && contains(map, other)")]
    [Modifies("map")]
    [Ensures("contains(map, key) && map[key] == value")]
    [Ensures("contains(map, other) && map[other] == old(map[other])")]
    public static void Put(Dictionary<int,int> map, int key, int value, int other) => map[key] = value;
}
