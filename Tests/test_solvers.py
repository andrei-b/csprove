"""Run after a Release build. Optional external tools are opt-in for portable CI."""
import argparse
import json
from pathlib import Path
import subprocess
import tempfile

root = Path(__file__).resolve().parents[1]
cli = ["dotnet", root / "Verifier/bin/Release/net8.0/Verifier.dll"]
samples = root / "Samples/bin/Release/net8.0/Samples.dll"
advanced = root / "Advanced/bin/Release/net8.0/Advanced.dll"
parser = argparse.ArgumentParser()
parser.add_argument("--native", action="store_true")
parser.add_argument("--cross-check", action="store_true")
parser.add_argument("--signature", type=Path)
opts = parser.parse_args()


def run(*cmd, expected=0):
    p = subprocess.run(cmd, cwd=root, text=True, capture_output=True, timeout=120)
    assert p.returncode == expected, (cmd, p.returncode, p.stdout[-1000:], p.stderr[-1000:])
    return p.stdout


def verify(method, *args, expected=0):
    return json.loads(run(*cli, samples, "--method", method, "--json", *args, expected=expected))[0]


with tempfile.TemporaryDirectory(prefix="proof evidence ") as td:
    folder = Path(td)
    whole = folder / "max.smt2"
    core = verify("Examples.Abs", "--core", "--profile")
    assert core["SolverProfile"]["Checks"] == 2
    assert "requires x != int.MinValue" in core["UnsatCore"]
    query = verify("Examples.Max", "--export-smt2", whole)
    assert whole.read_text() == query["SmtQuery"]
    assert run("z3", whole).strip() == "unsat"
    run(*cli, samples, "--method", "Examples.Abs", "--export-smt2", whole, expected=2)
    assert whole.read_text() == query["SmtQuery"]
    bad = folder / "bad.smt2"
    failure = verify("Everyday.BrokenShipping", "--profile", "--export-smt2", bad, expected=1)
    assert failure["SolverProfile"]["ModelQueries"] > 0
    assert run("z3", bad).strip() == "sat"
    single = folder / "one.smt2"
    verify("Examples.Max", "--obligation", "1", "--export-smt2", single)
    assert run("z3", single).strip() == "unsat" and whole.read_text() != single.read_text()
    run(*cli, samples, "--method", "Examples.Max", "--obligation", "999", "--export-smt2", folder/"absent", expected=2)
    assert not (folder/"absent").exists()
    run(*cli, samples, "--method", "Everyday.BrokenShipping", "--core", expected=2)

    if opts.native:
        native = json.loads(run(*cli,advanced,"--solver","native","--profile","--json"))
        assert all(r["Status"] == "PROVED" for r in native)
        assert any(r["SolverProfile"]["ReusedContext"] for r in native)
        model = verify("Everyday.BrokenShipping","--solver","native",expected=1)
        assert model["Inputs"] == failure["Inputs"] and model["Result"] == failure["Result"]
        assert verify("Loops.ViaSum","--solver","native")["Status"] == "PROVED"

    if opts.cross_check:
        for method in ["Examples.Max", "Algorithms.Maximum"]:
            checked = verify(method, "--cross-check", "--profile")
            assert checked["SolverProfile"]["CrossCheck"] and checked["SolverProfile"]["Checks"] == 2
        assert verify("Everyday.BrokenShipping","--cross-check",expected=1)["Inputs"] == failure["Inputs"]

    if opts.signature:
        cert = folder / "checked"
        sig = opts.signature.resolve()
        r = verify("Examples.Max", "--certificate", cert, "--signature", sig)
        assert Path(r["CheckedCertificate"]) == cert
        assert (cert/"query.smt2").read_text() == whole.read_text()
        # A proof of Max cannot be reused for a different assertion set.
        rejected = subprocess.run(["ethos", f"--include={sig}", f"--reference={bad}",
                                   "--require-proof-of-false", cert/"proof.cpc"],
                                  capture_output=True, text=True, timeout=30)
        assert rejected.returncode != 0 and rejected.stdout.strip() != "correct"
        run(*cli, samples, "--method", "Everyday.BrokenShipping", "--certificate", folder/"unsafe",
            "--signature", sig, expected=2)
        assert not (folder/"unsafe").exists()

print("Solver verification passed", vars(opts))
