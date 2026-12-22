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
