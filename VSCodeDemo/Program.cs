using CSProve.Runtime;

if (args.Contains("--checked") || typeof(Tickets).Assembly.IsDefined(typeof(InstrumentedAttribute), false))
{
    int[] sample = [-5, 8, 24, 50];
    BatchPricing.ApplyLimits(sample, 5, 30);
    Console.WriteLine($"Checked deviation: {BatchPricing.LargestDeviation(sample, 12)}");
    Console.WriteLine($"Checked price: {Tickets.Price(12)}");
    try { Tickets.BrokenPrice(12); }
    catch (ContractViolationException e) when (e.Kind == ContractKind.Postcondition)
    {
        Console.WriteLine($"Caught generated check: {e.Message}");
        return;
    }
    throw new InvalidOperationException("Run the instrumented copy for --checked.");
}

Console.WriteLine("Age    BrokenPrice    Price");
foreach (int age in new[] { 11, 12, 13 })
    Console.WriteLine($"{age,3}    {Tickets.BrokenPrice(age),11}    {Tickets.Price(age),5}");

Console.WriteLine($"Three adults pay ${Tickets.GroupPrice(3)}.");

int[] prices = { -5, 8, 24, 50 };
var before = RuntimeContract.Snapshot(prices);
BatchPricing.ApplyLimits(prices, 5, 30);
for (int i = 0; i < prices.Length; i++)
    RuntimeContract.Ensure(prices[i] == Math.Clamp(before[i], 5, 30));
Console.WriteLine($"Adjusted prices: {string.Join(", ", prices)}");
Console.WriteLine($"Largest deviation from 12: {BatchPricing.LargestDeviation(prices, 12)}");

// Replay the boundary case with an executable contract. Catch only the demo failure.
try
{
    int price = Tickets.BrokenPrice(12);
    RuntimeContract.Ensure(price == 0, "A twelve-year-old should enter free");
}
catch (ContractViolationException e)
{
    Console.WriteLine($"Expected demo violation: {e.Message}");
}
