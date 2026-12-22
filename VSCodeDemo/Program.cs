Console.WriteLine("Age    BrokenPrice    Price");
foreach (int age in new[] { 11, 12, 13 })
    Console.WriteLine($"{age,3}    {Tickets.BrokenPrice(age),11}    {Tickets.Price(age),5}");

Console.WriteLine($"Three adults pay ${Tickets.GroupPrice(3)}.");

int[] prices = { -5, 8, 24, 50 };
BatchPricing.ApplyLimits(prices, 5, 30);
Console.WriteLine($"Adjusted prices: {string.Join(", ", prices)}");
Console.WriteLine($"Largest deviation from 12: {BatchPricing.LargestDeviation(prices, 12)}");
