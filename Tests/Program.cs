using MiniRattle.Verification;

int count = 0;
void Assert(bool condition, string label)
{
    if (!condition) throw new Exception($"Test failed: {label}");
    count++;
}

var samples = Checker.Verify(typeof(Examples).Assembly.Location);
string file = typeof(Fixtures).Assembly.Location;
var fixtures = Checker.Verify(file);
var results = samples.Concat(fixtures).ToDictionary(r => r.Method.Split('.').Last());
void Expect(string status, string methods)
{
    foreach (string method in methods.Split(' '))
    {
        var r = results[method];
        Assert(r.Status == status, $"{method}: expected {status}, got {r.Status} ({r.Detail})");
    }
}
Expect("PROVED", "Long SafeAdd Max Abs Clamp Guard Multiply Local Reassign Constant Fifth Range");
Expect("FAILED", "BrokenAdd BrokenAbs CheckedIncrement Divide DivideOverflow Subtract Square WrongConstant WrongBranch Neg");
Expect("INVALID", "Vacuous Typo Malformed Future WrongType Missing");
Expect("UNKNOWN", "Call Loop");
Assert(results["SafeAdd"].Requires.Length == 2 && results["SafeAdd"].Ensures.Length == 2, "Export contracts");
Assert(results["Clamp"].Parameters.SequenceEqual(new[]{"x","lo","hi"}), "Export signature");
Expect("PROVED", "Shipping StockLeft NextTrack Pages Seconds");
Expect("FAILED", "BrokenShipping BrokenStockLeft BrokenNextTrack BrokenPages BrokenSeconds");
Expect("PROVED", "Max3 Magnitude RemainingBattery Weak");
Expect("FAILED", "BrokenMagnitude");
Expect("UNKNOWN", "CycleA CycleB BadDependency NeedsMore Unspecified");
Assert(results["BrokenMagnitude"].Inputs!["x"] == int.MinValue, "Call precondition witness");
Assert(results["NeedsMore"].Detail.Contains("callee contracts"), "Abstract witness");
Assert(results["BadDependency"].Detail.Contains("FAILED"), "Failed dependency");
Assert(results["CycleA"].Detail.Contains("Recursive"), "Cycle diagnosis");
var isolated = Checker.Verify(typeof(Calls).Assembly.Location, "Calls.Max3").Single();
Assert(isolated.Status == "PROVED" && isolated.Dependencies.Single().Contains("Examples::Max("), "Filtered dependency");
var keys = samples.Where(r => r.ProofKey != null).Select(r => r.ProofKey!).ToHashSet();
Assert(Checker.Verify(typeof(Calls).Assembly.Location, "Calls.Max3", keys).Single().Reused, "Proof reuse");
Assert(!Checker.Verify(typeof(Calls).Assembly.Location, "Calls.Max3", new HashSet<string> { "stale" }).Single().Reused, "Cache miss");
Expect("PROVED", "CanMove Ready WideSum Increment64 Larger Countdown Combine CodeUnit IsDigit Widen SignedLimit Relay LongIdentity");
Expect("FAILED", "BrokenToggle BrokenWideSum BrokenIncrement64 BrokenCounter BrokenByte CheckedByte UnsignedOverflow");
Expect("INVALID", "BadBool BadNumber");
Expect("UNKNOWN", "Floating");
Expect("PROVED", "SignedBounds UnsignedBounds TinyBounds ByteBounds DivideNegative FifthUnsigned DivThree");
Expect("PROVED", "Sum Count Drain ViaSum Sequential");
Expect("FAILED", "BadInit");
Expect("UNKNOWN", "BadStep WeakExit FlatRank NegativeRank NoRank Stalled Wrapped");
Expect("INVALID", "BoolRank");
Assert(results["BadInit"].Detail.Contains("initialization") && results["BadInit"].Inputs!["n"] < 0, "Initialization witness");
Assert(results["BadStep"].Detail.Contains("preservation"), "Preservation failure");
Assert(results["WeakExit"].Detail.Contains("loop exit"), "Exit needs stronger invariant");
Assert(results["NegativeRank"].Detail.Contains("negative measure"), "Nonnegative variant");
Assert(results["FlatRank"].Detail.Contains("strict decrease"), "Constant variant");
Assert((int)results["Stalled"].LoopHead!["n"] == 7, "Hypothetical stalled loop head");
Assert(results["Stalled"].Detail.Contains("strict decrease"), "Check every branch");
Assert(results["Sum"].Loops.Single().Invariants.Length == 2, "Discover named locals");
Assert(results["Sequential"].Loops.Length == 2, "Two loops");
Assert(results["Sum"].Obligations.Count(x => x.Contains("Int32 range")) == 2, "Integer safety checks");
Assert(Loops.Sum(0) == 0 && Loops.Sum(10000) == 50005000, "Sum endpoints");
Assert(results.Count == 94, "Only annotated methods");
var counter = results["BrokenCounter"];
Assert((ulong)counter.Values!["n"] == ulong.MaxValue && (ulong)counter.ReturnValue! == Typed.BrokenCounter(ulong.MaxValue), "Unsigned 64 replay");
var inc = results["BrokenIncrement64"];
Assert((long)inc.Values!["x"] == long.MaxValue && (long)inc.ReturnValue! == long.MinValue, "Signed 64 replay");
var toggle = results["BrokenToggle"];
Assert((bool)toggle.ReturnValue! == Typed.BrokenToggle((bool)toggle.Values!["enabled"]), "Boolean replay");
Assert((uint)results["UnsignedOverflow"].Values!["x"] == uint.MaxValue, "Unsigned 32 overflow");
Assert(results["BrokenByte"].Inputs!["x"] == 255 && results["BrokenByte"].Result == 0, "Byte wrap");
ReplayException<OverflowException>("CheckedByte", p => Typed.CheckedByte((byte)p["x"]));
Assert(Checker.Verify(file, "Fixtures.Ignored").Count == 0, "Empty filter");
Assert(Checker.Verify(file, "Fixtures.Constant").Single().Status == "PROVED", "Exact filter");

// Independently replay the model on the CLR. Only the test suite calls the fixtures.
var add = results["BrokenAdd"];
int a = add.Inputs!["a"], b = add.Inputs["b"];
Assert(a >= 0 && b >= 0 && add.Result == Examples.BrokenAdd(a, b) && add.Result != (long)a + b, "Add replay");
var abs = results["BrokenAbs"];
int x = abs.Inputs!["x"];
Assert(x == int.MinValue && abs.Result == Examples.BrokenAbs(x) && abs.Result < 0, "Abs replay");
Assert(results["WrongConstant"].Result == Fixtures.WrongConstant(), "Constant replay");
var branch = results["WrongBranch"];
int arg = branch.Inputs!["x"];
Assert(branch.Result == Fixtures.WrongBranch(arg) && branch.Result != (long)arg - 1, "Branch replay");
Assert(results["Neg"].Inputs!["x"] == int.MinValue, "Exact spec negation");

void ReplayException<T>(string name, Func<Dictionary<string,int>,int> call) where T : Exception
{
    var report = results[name];
    Assert(report.Result == null && report.Detail.Contains(typeof(T).Name), $"{name} diagnosis");
    try { call(report.Inputs!); }
    catch (T) { count++; return; }
    throw new Exception($"Exception not reproduced: {name}");
}
ReplayException<OverflowException>("CheckedIncrement", p => Examples.CheckedIncrement(p["x"]));
ReplayException<DivideByZeroException>("Divide", p => Fixtures.Divide(p["a"], p["b"]));
ReplayException<OverflowException>("DivideOverflow", p => Fixtures.DivideOverflow(p["a"], p["b"]));
ReplayException<OverflowException>("Subtract", p => Fixtures.Subtract(p["x"]));
ReplayException<OverflowException>("Square", p => Fixtures.Square(p["x"]));
// Replay each Everyday counterexample and check the repair on the same input.
int subtotal = results["BrokenShipping"].Inputs!["subtotal"];
Assert(subtotal == 5000 && Everyday.BrokenShipping(subtotal) == 500 && Everyday.Shipping(subtotal) == 0, "Free shipping threshold");
var order = results["BrokenStockLeft"].Inputs!;
int stock = order["stock"], requested = order["requested"];
Assert(Everyday.BrokenStockLeft(stock, requested) < 0 && Everyday.StockLeft(stock, requested) == 0, "Short order");
var playlist = results["BrokenNextTrack"].Inputs!;
int index = playlist["index"], tracks = playlist["count"];
Assert(Everyday.BrokenNextTrack(index, tracks) == tracks && Everyday.NextTrack(index, tracks) == 0, "Playlist wrap");
int items = results["BrokenPages"].Inputs!["items"];
Assert(Everyday.BrokenPages(items) * 10L < items && Everyday.Pages(items) == (items + 9L) / 10, "Partial page");
ReplayException<OverflowException>("BrokenSeconds", p => Everyday.BrokenSeconds(p["minutes"]));
Assert(Everyday.Seconds(results["BrokenSeconds"].Inputs!["minutes"]) == int.MaxValue, "Saturated seconds");
// Alter a copy in memory. An unchanged interface permits reuse only after the new body proves.
using (var copy = Mono.Cecil.ModuleDefinition.ReadModule(typeof(Calls).Assembly.Location))
{
    var max = copy.GetType("Examples").Methods.Single(m => m.Name == "Max");
    var temp = Path.Combine(Path.GetTempPath(), $"minirattle-{Guid.NewGuid():N}.dll");
    Report ModifiedCaller()
    {
        copy.Write(temp);
        return Checker.Verify(temp, "Calls.Max3", keys).Single();
    }
    try
    {
        var il = max.Body.GetILProcessor();
        il.InsertBefore(max.Body.Instructions[0], il.Create(Mono.Cecil.Cil.OpCodes.Nop));
        Assert(ModifiedCaller().Reused, "Unchanged interface");
        Assert(Checker.Verify(temp, "Loops.Count").Single().Status == "PROVED", "Explicit binding without symbols");
        Assert(Checker.Verify(temp, "Loops.Sum").Single().Status == "UNKNOWN", "No guessing stripped local names");
        var clause = max.CustomAttributes.First(a => a.AttributeType.Name == "EnsuresAttribute");
        var original = clause.ConstructorArguments[0];
        clause.ConstructorArguments[0] = new(original.Type, "true");
        var weak = ModifiedCaller();
        Assert(!weak.Reused && weak.Status == "UNKNOWN", "Weakened dependency invalidates caller");
        clause.ConstructorArguments[0] = original;
        il.InsertBefore(max.Body.Instructions[0], il.Create(Mono.Cecil.Cil.OpCodes.Ret));
        il.InsertBefore(max.Body.Instructions[0], il.Create(Mono.Cecil.Cil.OpCodes.Ldc_I4_0));
        var broken = ModifiedCaller();
        Assert(!broken.Reused && broken.Status == "UNKNOWN" && broken.Detail.Contains("FAILED"), "Broken dependency blocks reuse");
    }
    finally { File.Delete(temp); }
}
Console.WriteLine($"PASS: {count} assertions, {results.Count} annotated methods");




