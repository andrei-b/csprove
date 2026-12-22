namespace MiniRattle;

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor, AllowMultiple = true, Inherited = false)]
public sealed class RequiresAttribute(string expression) : Attribute
{
    public string Expression { get; } = expression;
}

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor, AllowMultiple = true, Inherited = false)]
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

[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class InvariantAttribute(string predicate) : Attribute
{
    public string Predicate { get; } = predicate;
}

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor, AllowMultiple = true, Inherited = false)]
public sealed class ModifiesAttribute(params string[] fields) : Attribute
{
    public string[] Fields { get; } = fields;
}

/// <summary>Nonnegative integer measure that must strictly decrease on every recursive call.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class DecreasesAttribute(string measure) : Attribute
{
    public string Measure { get; } = measure;
}
