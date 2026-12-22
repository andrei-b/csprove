using MiniRattle;

public static class Tickets
{
    // Children through age 12 enter free. Everyone else pays 10 dollars.
    // Start here. Find the counterexample, then fix the comparison.
    [Requires("0 <= age && age <= 120")]
    [Ensures("(age <= 12 && result == 0) || (age > 12 && result == 10)")]
    public static int BrokenPrice(int age) => age < 12 ? 0 : 10;

    [Requires("0 <= age && age <= 120")]
    [Ensures("(age <= 12 && result == 0) || (age > 12 && result == 10)")]
    public static int Price(int age) => age <= 12 ? 0 : 10;

    // The precondition also keeps the multiplication within Int32.
    [Requires("0 <= adults && adults <= 100")]
    [Ensures("result == adults * 10")]
    [Ensures("0 <= result && result <= 1000")]
    public static int GroupPrice(int adults) => checked(adults * 10);
}
