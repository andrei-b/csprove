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
var results = samples.Concat(fixtures).ToDictionary(r => r.Method.EndsWith("..ctor")
    ? r.Method : r.Method.Split('.').Last());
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
Expect("UNKNOWN", "UnsupportedMath Loop");
Expect("FAILED", "Call InvalidLimits");
Expect("PROVED", "NestedLimits LongLimits ApplyLimits LargestDeviation");
ReplayException<OverflowException>("Call", p => Fixtures.Call(p["x"]));
ReplayException<ArgumentException>("InvalidLimits", p => Fixtures.InvalidLimits(p["x"], p["lo"], p["hi"]));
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
Expect("PROVED", "CountBack CountWrapper GoodLeft GoodRight");
Expect("UNKNOWN", "Unranked BadStepResult PairLeft UsesBrokenPair RecursiveMutation");
Expect("FAILED", "Stuck LeavesDomain NegativeMeasure BadBase PairRight StuckSuffix CircularAssumption UndefinedRank");
Expect("INVALID", "BooleanMeasure");
Assert(results["BadBase"].Inputs!["n"] == 0 && RecursionBugs.BadBase(0) == 1, "Recursive base case replay");
Assert(results["Stuck"].Detail.Contains("strict decrease") && results["Stuck"].Inputs!["n"] > 0, "Recursive strict decrease");
Assert(results["StuckSuffix"].Detail.Contains("strict decrease"), "Suffix structural decrease");
Assert(results["CircularAssumption"].Detail.Contains("strict decrease"), "Impossible hypothesis cannot hide a circular call");
Assert(results["LeavesDomain"].Detail.Contains("requires") && results["LeavesDomain"].Inputs!["n"] == 1, "Recursive domain");
Assert(results["NegativeMeasure"].Inputs!["n"] < 0 && results["NegativeMeasure"].Detail.Contains("negative"), "Rank bounded below");
Assert(results["UndefinedRank"].Detail.Contains("undefined"), "Measure array access safety");
Assert(results["CountBack"].Dependencies.Single() == results["CountBack"].Signature, "Self dependency");
Assert(results["GoodLeft"].Decreases == "n" && results["GoodLeft"].RecursiveGroup.Length == 2, "Mutual group metadata");
Assert(Checker.Verify(file,"RecursionBugs.PairLeft").Single().Status == "UNKNOWN", "Filtered verification checks the entire group");
Assert(Checker.Verify(file,"RecursionBugs.UsesBrokenPair").Single().Status == "UNKNOWN", "No leaked conditional proof");
var inductionKeys = new HashSet<string> { results["GoodLeft"].ProofKey!, results["GoodRight"].ProofKey! };
Assert(Checker.Verify(file,"RecursionBugs.GoodRight",inductionKeys).Single().Reused, "Recursive cache reuse");
Assert(Checker.Verify(file,"RecursionBugs.PairLeft",inductionKeys).Single().Status == "UNKNOWN", "Invalid group cannot reuse a proof");
Assert(Checker.Infer(file,"RecursionBugs.CountBack","result == n").Candidates.Single().Status == "PROVED", "Recursive candidate");
Assert(Checker.Infer(file,"RecursionBugs.CountBack","result == 0").Candidates.Single().Status != "PROVED", "Reject bad induction step");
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
Expect("PROVED", "Factorial LinearSearch BinarySearch Maximum ReadAt EmptyRange");
Expect("FAILED", "PastEnd BeforeStart MissingNullCheck FirstAsMax NotMember InvalidContractRead MissedMatch UnsortedBinary");
Expect("INVALID", "BadPredicate");
Expect("FAILED", "Writes LostValue BadStore RemovedIndex EmptyPop WrongOrder MissingKey DuplicateKey UnlistedWrite NullWrite WrongValue");
Expect("UNKNOWN", "MaybeAliased UnsupportedSort");
Expect("INVALID", "InvalidFrame");
Assert(results["Writes"].Detail.Contains("outside Modifies") && results["UnlistedWrite"].Detail.Contains("outside Modifies"), "Default empty collection frame");
Assert(results["BadStore"].Bounds == new BoundsWitness("a",2,2), "Array write bounds");
Assert(results["RemovedIndex"].Bounds == new BoundsWitness("items",0,0), "Updated list size");
Assert(results["NullWrite"].Detail.Contains("NullReferenceException"), "Null store");
Assert(results["EmptyPop"].Detail.Contains("InvalidOperationException"), "Empty stack");
Assert(results["DuplicateKey"].Detail.Contains("ArgumentException") && results["MissingKey"].Detail.Contains("KeyNotFoundException"), "Dictionary exceptions");
var lost = results["LostValue"];
var originalPair = ((ArrayWitness)lost.Values!["a"]).Prefix;
var actualPair = originalPair.ToArray();
CollectionBugs.LostValue(actualPair);
Assert(originalPair[0] != originalPair[1] && actualPair.SequenceEqual(((ArrayWitness)lost.CollectionsAtCheck!["a"]!).Prefix), "Array write witness");
Assert(lost.Modifies.SequenceEqual(new[]{"a"}), "Export collection frame");
var mapBug = results["WrongValue"];
var mapView = (DictionaryWitness)mapBug.CollectionsAtCheck!["map"]!;
Assert(mapView.Truncated && mapView.SampledKeys[(int)mapBug.Values!["key"]] == 18, "Map snapshot");
var queueBug = results["WrongOrder"];
var replayQueue = new Queue<int>(((ArrayWitness)queueBug.Values!["queue"]).Prefix);
Assert(CollectionBugs.WrongOrder(replayQueue) == queueBug.Result && replayQueue.SequenceEqual(((ArrayWitness)queueBug.CollectionsAtCheck!["queue"]!).Prefix), "FIFO replay");
Assert(results["PastEnd"].Bounds == new BoundsWitness("a",2,2), "Upper bound witness");
Assert(results["BeforeStart"].Bounds?.Index == -1, "Negative index witness");
Assert(results["MissingNullCheck"].Values!["a"] == null, "Null witness");
var wrong = (ArrayWitness)results["FirstAsMax"].Values!["a"];
Assert(!wrong.Truncated && wrong.Prefix.Max() != ArrayTests.FirstAsMax(wrong.Prefix), "Array model replay");
Assert(results["BinarySearch"].Blocks.Any(b => b.Successors.Any(t => t < b.Start)), "Loop CFG");
Assert(results["Maximum"].Obligations.Any(o => o.Contains("IndexOutOfRangeException")), "Bounds checks");
Assert(results["Maximum"].Obligations.Any(o => o.Contains("exists(")), "Membership checks");
Assert(Algorithms.Factorial(0)==1 && Algorithms.Factorial(12)==479001600, "Factorial limits");
int[] values = [int.MinValue,-7,-7,0,int.MaxValue];
Assert(Algorithms.LinearSearch(values,-7)==1 && Algorithms.LinearSearch([],3)==-1, "First occurrence and empty input");
Assert(Algorithms.Maximum(values)==int.MaxValue && Algorithms.Maximum([-9,-12])==-9, "Extreme and negative maxima");
Assert(Algorithms.BinarySearch([],0)==-1 && Algorithms.BinarySearch(values,2)==-1, "Absent keys");
foreach (int key in values) Assert(values[Algorithms.BinarySearch(values,key)]==key, "Binary search member");
Expect("FAILED", "LargeBounds WrongFactorial WrongMaximum");
Assert(results["WrongMaximum"].Detail.Contains("initialization"), "Cannot assume membership of an empty prefix");
Assert(results["LargeBounds"].Values!["a"] is ArrayWitness { Length:20, Truncated:true, Prefix.Length:16 }, "Limit array display");
Expect("PROVED", "Robot..ctor ConsumeEnergy StartCharging TryMove Reserve GetOwner Release Transfer ChargeAlias");
Expect("PROVED", "ReadLevel Separate SafeRead TemporarilyInvalid");
Expect("FAILED", "Meter..ctor Underflow UndeclaredWrite RestoredWrite WrongDelta BadBranch AliasBug WrongObject NullRead WrongIdentity");
Expect("INVALID", "TypoField OldInRequires ContradictsInvariant");
Expect("UNKNOWN", "ObjectCall NegativeLoop");
Assert(results["Meter..ctor"].Detail.Contains("invariant"), "Constructor must establish invariants");
Assert(results["Underflow"].Detail.Contains("invariant"), "Invariant failure");
Assert(results["UndeclaredWrite"].Detail.Contains("outside Modifies"), "Undeclared write");
Assert(results["RestoredWrite"].Detail.Contains("outside Modifies"), "Temporary write");
Assert(results["WrongObject"].Detail.Contains("outside Modifies"), "Write permission checks identity");
Assert(results["NullRead"].Detail.Contains("NullReferenceException"), "Null dereference");
Assert(results["BadBranch"].Values!["drain"] is true, "Failing branch witness");
Assert(results["ConsumeEnergy"].Modifies.SequenceEqual(new[]{"this.Battery"}), "Normalized effects");
Assert(results["Reserve"].ClassInvariants["robot"].Length == 3, "Argument invariants");
var aliased = results["AliasBug"].State!;
Assert(aliased.Entry["this"]!.Identity == aliased.Entry["other"]!.Identity, "Same object witness");
Assert((int)aliased.AtCheck["this"]!.Fields["Level"] == 100, "Aliased state updated");
var delta = results["WrongDelta"].State!;
var meter = new Meter((int)delta.Entry["this"]!.Fields["Level"]);
meter.WrongDelta();
Assert((int)delta.AtCheck["this"]!.Fields["Level"] == meter.Level, "State replay");
var source = new Robot(20);
var target = new Robot(70);
Fleet.Transfer(source,target);
Assert(source.Battery == 19 && target.Battery == 71, "Energy transfer");
var station = new Station();
station.Reserve(source);
Assert(ReferenceEquals(station.Owner,source) && station.Reserved, "Reference identity");
station.Release();
Assert(station.Owner == null && !station.Reserved, "Release");
Expect("PROVED", "Station..ctor Gauge..ctor CurrentReading");
Expect("FAILED", "Uninitialized..ctor SilentWrite");
Assert(results["SilentWrite"].Detail.Contains("outside Modifies"), "Default empty frame");
Assert(results["Uninitialized..ctor"].Detail.Contains("invariant"), "Implicit constructor check");
Assert(results["WrongIdentity"].ReturnValue is 0u, "Null identity witness");
Assert(results.Count == 185, "Contract and invariant method discovery");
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
        Assert(Checker.Verify(temp, "Algorithms.BinarySearch").Single().Status == "PROVED", "Binary search without symbols");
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
// Inference must never promote a hypothesis into the declared registry or depend on a sibling proposal.
string sampleFile = typeof(Discovery).Assembly.Location;
Inference Discover(string name, string? expression = null) => Checker.Infer(sampleFile, name, expression);
bool Found(Inference r, string property, string? guard = null) =>
    r.Candidates.Any(c => c.Status == "PROVED" && c.Ensures == property && c.AdditionalRequires == guard);
var larger = Discover("Discovery.Larger");
Assert(larger.DeclaredStatus == "UNANNOTATED" && Found(larger,"result >= a") && Found(larger,"result >= b")
    && Found(larger,"result == a || result == b"), "Infer maximum");
Assert(!Found(larger,"result == a") && !Found(larger,"result == b"), "Reject conflicting hypotheses");
var clamp = Discover("Discovery.Clamp");
Assert(Found(clamp,"lo <= result && result <= hi","lo <= hi"), "Conditional interval");
Assert(!Found(clamp,"lo <= result && result <= hi"), "No hidden domain restriction");
var badClamp = clamp.Candidates.Single(c => c.Ensures=="lo <= result && result <= hi" && c.AdditionalRequires==null);
Assert(badClamp.Status=="FAILED" && (int)badClamp.Inputs!["lo"] > (int)badClamp.Inputs["hi"], "Reversed bounds witness");
Assert(Found(Discover("Discovery.Toggle"),"result == !enabled"), "Boolean discovery");
Assert(Found(Discover("Discovery.Magnitude"),"result >= 0","x != int.MinValue"), "Absolute value guard");
Assert(Found(Discover("Discovery.Size"),"result == items.Length","items != null"), "Array guard");
Assert(Found(Discover("Robot.ConsumeEnergy"),"this.Battery == old(this.Battery) - amount"), "State change");
var scaled = Discover("Discovery.Scale");
Assert(scaled.Candidates.Any(c => c.Ensures == "result == (3 * x) + 7" && c.AdditionalRequires!=null &&
    c.Status=="PROVED"), "Inferred arithmetic from CIL");
var brokenContract = Discover("Examples.BrokenAdd");
Assert(brokenContract.DeclaredStatus=="FAILED" && brokenContract.Candidates.All(c => c.AdditionalRequires==null),
    "No automatic strengthening of handwritten preconditions");
Assert(Discover("Discovery.Larger","result == missing").Candidates.Single().Status=="INVALID", "Invalid proposal");
Assert(Checker.Infer(file,"Fixtures.Vacuous","true").Candidates.Single().Status=="INVALID", "No vacuous proof");
Assert(Checker.Infer(file,"Fixtures.Loop","true").Candidates.Single().Status=="UNKNOWN", "No unsupported proof");
Assert(Checker.Verify(sampleFile,"Discovery.Larger").Count==0, "Inference is isolated");
Assert(Checker.Verify(sampleFile,"Examples.BrokenAdd").Single().Status=="FAILED", "Original failure preserved");
var proved = CSProve.ContractVerifier.Verify(sampleFile, "Examples.Max");
Assert(proved.Succeeded && proved.Methods.Single().Verdict == CSProve.Verdict.Proved, "Public API success");
var failed = CSProve.ContractVerifier.Verify(sampleFile, "Everyday.BrokenShipping");
Assert(!failed.Succeeded && failed.ExitCode == 1 && failed.Methods.Single().Evidence.Inputs!["subtotal"] == 5000,
    "Public API counterexample");
Assert(CSProve.ContractVerifier.Verify(file, "Fixtures.Typo").Methods.Single().Verdict == CSProve.Verdict.Invalid,
    "Public API invalid");
Assert(CSProve.ContractVerifier.Verify(file, "Fixtures.Loop").Methods.Single().Verdict == CSProve.Verdict.Unknown,
    "Public API unsupported");
Assert(CSProve.ContractVerifier.Verify(file, "Absent").ExitCode == 2, "Public API empty selection");
var tie = Checker.Find(file, "TieBugs.LateMaximum", 3, true, null);
Assert(tie.Status == "FOUND" && tie.Result == 1 && tie.Expected == 0 && tie.Trace!.Count == 3, "Trace tie");
var duplicate = (int[])tie.Inputs!["a"]!;
Assert(duplicate.SequenceEqual(new[]{0,0}) && TieBugs.LateMaximum(duplicate) == tie.Result, "Replay tie");
Assert(tie.RegressionTest!.Contains("Assert.Equal(0,"), "xUnit oracle");
var repeated = System.Text.Json.JsonSerializer.SerializeToElement(new { a = new[] { 9, 9, 9 } });
Assert(Checker.Find(file, "TieBugs.LateMaximum", 3, false, repeated).Result == 2, "Fixed replay");
var shrunk = Checker.Find(file, "TieBugs.LateMaximum", 3, true, repeated);
Assert(((int[])shrunk.Inputs!["a"]!).SequenceEqual(new[]{0,0}), "Minimize supplied input");
var emptyArray = System.Text.Json.JsonSerializer.SerializeToElement(new { a = Array.Empty<int>() });
Assert(Checker.Find(file, "TieBugs.LateMaximum", 3, false, emptyArray).Status == "OUT_OF_DOMAIN", "Reject invalid replay");
var insertion = Checker.Find(file, "TieBugs.LateInsertion", 3, true, null);
Assert(insertion.Status == "FOUND" && insertion.Expected == 0 && insertion.Result == 1 &&
    TieBugs.LateInsertion((int[])insertion.Inputs!["a"]!, (int)insertion.Inputs["key"]!) == 1, "Insertion replay");
Assert(Checker.Find(file, "TieBugs.LateMaximum", 0, true, null).Status == "NOT_FOUND", "Bound is not a proof");
Assert(Checker.Find(file, "ArrayTests.PastEnd", 0, true, null).Detail.Contains("IndexOutOfRangeException"), "Exception witness");
Assert(Checker.Find(sampleFile, "Examples.Max", 3, false, null).Status == "NOT_FOUND", "No spurious failure");
RuntimeTests.Run(Assert);
Console.WriteLine($"PASS: {count} assertions, {results.Count} methods checked");




