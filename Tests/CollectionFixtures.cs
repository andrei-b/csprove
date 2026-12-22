using MiniRattle;

public static class CollectionBugs
{
    [Requires("a != null && a.Length == 2")]
    [Modifies("a")]
    [Ensures("a[0] == old(a[1]) && a[1] == old(a[0])")]
    public static void LostValue(int[] a)
    {
        a[0] = a[1];
        a[1] = a[0];
    }

    [Requires("a != null && a.Length == 2")]
    [Modifies("a")]
    [Ensures("true")]
    public static void BadStore(int[] a) => a[a.Length] = 4;

    [Requires("a != null && b != null && a.Length > 0 && b.Length > 0")]
    [Modifies("a")]
    [Ensures("b[0] == old(b[0])")]
    public static void MaybeAliased(int[] a, int[] b) => a[0] = 42;

    [Requires("items != null && items.Count == 1")]
    [Modifies("items")]
    [Ensures("true")]
    public static int RemovedIndex(List<int> items)
    {
        items.RemoveAt(0);
        return items[0];
    }

    [Requires("stack != null && stack.Count == 0")]
    [Modifies("stack")]
    [Ensures("true")]
    public static int EmptyPop(Stack<int> stack) => stack.Pop();

    [Requires("queue != null && queue.Count == 2 && queue[0] != queue[1]")]
    [Modifies("queue")]
    [Ensures("result == old(queue[1])")]
    public static int WrongOrder(Queue<int> queue) => queue.Dequeue();

    [Requires("map != null && !contains(map, key)")]
    [Ensures("true")]
    public static int MissingKey(Dictionary<int,int> map, int key) => map[key];

    [Requires("map != null && contains(map, key)")]
    [Modifies("map")]
    [Ensures("true")]
    public static void DuplicateKey(Dictionary<int,int> map, int key) => map.Add(key, 1);

    [Requires("items != null && items.Count == 0")]
    [Ensures("true")]
    public static void UnlistedWrite(List<int> items) => items.Add(1);

    [Requires("items != null && items.Count > 0")]
    [Modifies("typo")]
    [Ensures("true")]
    public static void InvalidFrame(List<int> items) => items[0] = 0;

    [Requires("a == null")]
    [Modifies("a")]
    [Ensures("true")]
    public static void NullWrite(int[] a) => a[0] = 2;

    [Requires("map != null")]
    [Modifies("map")]
    [Ensures("map[key] == 17")]
    public static void WrongValue(Dictionary<int,int> map, int key) => map[key] = 18;

    [Requires("items != null")]
    [Ensures("true")]
    public static int UnsupportedSort(List<int> items)
    {
        items.Sort();
        return items.Count;
    }
}
