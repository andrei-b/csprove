using MiniRattle;

// Each pair uses the same contract. Compare the counterexample with the fix.
public static class Everyday
{
    // Standard shipping costs 500 cents. Orders of exactly $50 qualify too.
    [Requires("subtotal >= 0")]
    [Ensures("(subtotal >= 5000 && result == 0) || (subtotal < 5000 && result == 500)")]
    public static int BrokenShipping(int subtotal) => subtotal > 5000 ? 0 : 500;

    [Requires("subtotal >= 0")]
    [Ensures("(subtotal >= 5000 && result == 0) || (subtotal < 5000 && result == 500)")]
    public static int Shipping(int subtotal) => subtotal >= 5000 ? 0 : 500;

    // Fill as much of an order as possible without taking stock below zero.
    [Requires("stock >= 0 && requested >= 0")]
    [Ensures("result >= 0")]
    [Ensures("(requested <= stock && result == stock - requested) || (requested > stock && result == 0)")]
    public static int BrokenStockLeft(int stock, int requested) => stock - requested;

    [Requires("stock >= 0 && requested >= 0")]
    [Ensures("result >= 0")]
    [Ensures("(requested <= stock && result == stock - requested) || (requested > stock && result == 0)")]
    public static int StockLeft(int stock, int requested) => requested > stock ? 0 : stock - requested;

    // Zero-based playlist positions wrap at the last track.
    [Requires("0 <= index && index < count")]
    [Ensures("0 <= result && result < count")]
    [Ensures("result == index + 1 || (index + 1 == count && result == 0)")]
    public static int BrokenNextTrack(int index, int count) => index + 1;

    [Requires("0 <= index && index < count")]
    [Ensures("0 <= result && result < count")]
    [Ensures("result == index + 1 || (index + 1 == count && result == 0)")]
    public static int NextTrack(int index, int count) => index == count - 1 ? 0 : index + 1;

    // A partial page still needs space. Subtract before dividing to avoid overflow.
    [Requires("items >= 0")]
    [Ensures("result * 10 >= items && (result - 1) * 10 < items")]
    public static int BrokenPages(int items) => items / 10;

    [Requires("items >= 0")]
    [Ensures("result * 10 >= items && (result - 1) * 10 < items")]
    public static int Pages(int items) => items == 0 ? 0 : 1 + (items - 1) / 10;

    // Convert whole minutes to seconds, saturating at the largest Int32.
    [Requires("minutes >= 0")]
    [Ensures("(minutes * 60 <= int.MaxValue && result == minutes * 60) || (minutes * 60 > int.MaxValue && result == int.MaxValue)")]
    public static int BrokenSeconds(int minutes) => checked(minutes * 60);

    [Requires("minutes >= 0")]
    [Ensures("(minutes * 60 <= int.MaxValue && result == minutes * 60) || (minutes * 60 > int.MaxValue && result == int.MaxValue)")]
    public static int Seconds(int minutes) => minutes > int.MaxValue / 60 ? int.MaxValue : checked(minutes * 60);
}
