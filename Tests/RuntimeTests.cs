using CSProve.Runtime;

internal static class RuntimeTests
{
    internal static void Run(Action<bool,string> check)
    {
        int calls = 0;
        RuntimeContract.Require(++calls == 1);
        RuntimeContract.Invariant(calls == 1);
        RuntimeContract.Assert(calls == 1);
        RuntimeContract.Ensure(calls == 1);
        check(calls == 1, "Successful checks evaluate predicates once");

        void Expect(ContractKind kind, Action operation, string expression, string? detail = null)
        {
            try { operation(); }
            catch (ContractViolationException e)
            {
                check(e.Kind == kind && e.Detail == detail, "Runtime violation kind and explanation");
                check(e.Expression == expression && e.Message.Contains(expression), "Runtime predicate text");
                check(e.MemberName == nameof(Run) && Path.GetFileName(e.FilePath) == "RuntimeTests.cs"
                    && e.LineNumber > 0, "Runtime violation call site");
                return;
            }
            throw new Exception($"Missing runtime violation for {kind}");
        }

        int age = -1;
        Expect(ContractKind.Precondition, () => RuntimeContract.Require(age >= 0, "Age must be valid"),
            "age >= 0", "Age must be valid");
        int price = Everyday.BrokenShipping(5000);
        Expect(ContractKind.Postcondition, () => RuntimeContract.Ensure(price == 0), "price == 0");
        RuntimeContract.Ensure(Everyday.Shipping(5000) == 0);
        Expect(ContractKind.Invariant, () => RuntimeContract.Invariant(age > 0), "age > 0");
        Expect(ContractKind.Assertion, () => RuntimeContract.Assert(++calls == 0), "++calls == 0");
        check(calls == 2, "Failed check evaluates its predicate once");

        int[] values = [-1, 4, 20];
        var old = RuntimeContract.Snapshot(values);
        BatchPricing.ApplyLimits(values, 0, 10);
        check(old.SequenceEqual(new[] { -1, 4, 20 }), "Snapshot survives mutation");
        for (int i = 0; i < old.Length; i++)
            RuntimeContract.Ensure(values[i] == Math.Clamp(old[i], 0, 10));
        check(RuntimeContract.Snapshot(Array.Empty<long>()).Length == 0, "Empty snapshot");
        try { RuntimeContract.Snapshot<int>(null!); }
        catch (ArgumentNullException e) when (e.ParamName == "values") { return; }
        throw new Exception("Expected a null snapshot rejection");
    }
}
