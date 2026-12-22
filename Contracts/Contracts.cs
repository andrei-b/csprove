namespace MiniRattle;

[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class RequiresAttribute(string expression) : Attribute
{
    public string Expression { get; } = expression;
}

[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class EnsuresAttribute(string expression) : Attribute
{
    public string Expression { get; } = expression;
}

// Verification markers. They carry no runtime assertion semantics.
public static class Contract
{
    public static void Invariant(string predicate) { }
    public static void Decreases(string measure) { }
    public static void Bind(string name, int local) { }
}
