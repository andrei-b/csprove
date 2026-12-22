"""Run real instrumented consumers with and without portable symbols."""
from pathlib import Path
import subprocess
import tempfile
from xml.sax.saxutils import quoteattr

root = Path(__file__).resolve().parents[1]
feed = root / "tools/packages"
restore = ["--source", str(feed)] if (feed / "mono.cecil.0.11.6.nupkg").exists() else []


def run(*args, expected=0):
    p = subprocess.run(["dotnet", *args], cwd=root, capture_output=True, text=True, timeout=120)
    assert p.returncode == expected, (args, p.returncode, p.stdout, p.stderr)
    return p.stdout + p.stderr


source = """
using MiniRattle;
using CSProve.Runtime;

[Invariant("Balance >= 0")]
sealed class Wallet
{
    public int Balance;
    public Wallet(int value) => Balance = value;

    [Requires("amount > 0")]
    [Ensures("Balance == old(Balance) + amount")]
    public void Add(int amount) => Balance += amount;

    public void Break() => Balance = -1;
    public int Read() => Balance;
}

static class Probe
{
    [Requires("x >= 0")]
    [Ensures("result == x + 1")]
    public static int Increment(int x)
    {
        if (x == 0) return 0;
        if (x == 2) return 2;
        x++;
        return x;
    }

    [Ensures("result == x * x")]
    static long Square(long x) => unchecked(x * x);

    [Ensures("result implies x > 0")]
    static bool Positive(int x) => x >= 0;

    [Requires("a != null && a.Length > 0")]
    [Ensures("forall(i, 0, a.Length, a[i] == old(a[i]) + 1)")]
    static void Adjust(int[] a, bool all)
    {
        for (int i = 0; i < (all ? a.Length : 1); i++) a[i]++;
    }

    [Requires("a == null || a.Length == 0 || a[0] == 0")]
    static void Guard(int[] a) { }

    [Requires("exists(i, 0, 2, a[i] == 0)")]
    static void InvalidRead(int[] a) { }

    [Ensures("result == 1")]
    static int Throw() => DateTime.UtcNow.Ticks > 0 ? throw new ApplicationException() : 1;

    static void Violation(ContractKind kind, Action call, string expression)
    {
        try { call(); }
        catch (ContractViolationException e) when (e.Kind == kind && e.Expression == expression &&
            e.MemberName.Length > 0 && e.FilePath.EndsWith("Program.cs") && e.LineNumber > 0) { return; }
        throw new Exception("Missing violation: " + expression);
    }

    public static void Main(string[] args)
    {
        if (args.Length != 0)
        {
            if (Increment(0) != 0) throw new Exception();
            return;
        }
        var w = new Wallet(2);
        w.Add(3);
        if (w.Read() != 5 || Increment(3) != 4 || Positive(-1)) throw new Exception();
        Violation(ContractKind.Precondition, () => w.Add(-1), "amount > 0");
        if (w.Read() != 5) throw new Exception("Precondition ran too late");
        Violation(ContractKind.Invariant, () => new Wallet(-1), "Balance >= 0");
        Violation(ContractKind.Invariant, w.Break, "Balance >= 0");
        Violation(ContractKind.Invariant, () => w.Read(), "Balance >= 0");
        Violation(ContractKind.Postcondition, () => Increment(0), "result == x + 1");
        Violation(ContractKind.Postcondition, () => Increment(2), "result == x + 1");
        Violation(ContractKind.Postcondition, () => Increment(int.MaxValue), "result == x + 1");
        Violation(ContractKind.Postcondition, () => Square(long.MaxValue), "result == x * x");
        Violation(ContractKind.Postcondition, () => Positive(0), "result implies x > 0");
        Adjust([4, 9], true);
        Violation(ContractKind.Postcondition, () => Adjust([4, 9], false),
            "forall(i, 0, a.Length, a[i] == old(a[i]) + 1)");
        Guard(null);
        Guard([]);
        Violation(ContractKind.Precondition, () => InvalidRead([0]), "exists(i, 0, 2, a[i] == 0)");
        try { Throw(); }
        catch (ApplicationException) { Console.WriteLine("Instrumentation passed"); return; }
        throw new Exception("Original exception lost");
    }
}
"""

with tempfile.TemporaryDirectory(prefix="checked consumer ") as folder:
    work = Path(folder)
    project = work / "Probe.csproj"
    project.write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include={quoteattr(str(root / 'Contracts/Contracts.csproj'))} />
    <ProjectReference Include={quoteattr(str(root / 'Runtime/CSProve.Runtime.csproj'))} />
  </ItemGroup>
  <Import Project={quoteattr(str(root / 'build/CSProve.Runtime.targets'))} />
</Project>""", encoding="utf-8")
    program = work / "Program.cs"
    program.write_text(source, encoding="utf-8")
    for config in ("Debug", "Release"):
        tool = root / "Instrumentation/bin" / config / "net8.0/CSProve.Instrumentation.dll"
        out = work / "bin" / config / "net8.0"
        checked = out / "checked/Probe.dll"
        run("build", project, "-c", config, "-p:CSProveInstrument=true", *restore)
        run(out / "Probe.dll", "original")
        assert "Instrumentation passed" in run(checked)
        assert "already instrumented" in run(tool, checked, work / "again/Probe.dll", expected=2)
        assert "separate output" in run(tool, checked, checked, expected=2)
        (out / "Probe.pdb").unlink()
        run(tool, out / "Probe.dll", work / "nosymbols/Probe.dll")
        assert not (work / "nosymbols/Probe.pdb").exists()

    program.write_text(source.replace("x >= 0", "unknown(x)", 1), encoding="utf-8")
    run("build", project, "-c", "Release", *restore)
    failed = work / "invalid/Probe.dll"
    error = run(tool, out / "Probe.dll", failed, expected=2)
    assert "CSP200" in error and "unknown(x)" in error and not failed.exists(), error
print("PASS: generated contracts, snapshots, normal and exceptional exits, diagnostics, repeat protection")
