"""Exercise the actual compiler, targets and CLI after a Release solution build."""
from pathlib import Path
import subprocess
import tempfile
from xml.sax.saxutils import escape

root = Path(__file__).resolve().parents[1]
verifier = root / "Verifier/bin/Release/net8.0/Verifier.dll"
fixtures = root / "Tests/bin/Release/net8.0/Tests.dll"


def run(*args, expected=0):
    p = subprocess.run(["dotnet", *args], cwd=root, capture_output=True, text=True, timeout=120)
    output = p.stdout + p.stderr
    assert p.returncode == expected, (args, output)
    return output


for name, code in [("Fixtures.Typo", "CSP102"), ("Fixtures.Loop", "CSP103"), ("Absent", "CSP100")]:
    out = run(verifier, fixtures, "--msbuild", "--method", name, expected=2)
    assert f"error {code}:" in out, out

assert "error CSP100:" in run(verifier, fixtures, "--msbuild", "--json", expected=2)

with tempfile.TemporaryDirectory(prefix="contract tests ") as directory:
    work = Path(directory)
    project = work / "Check.csproj"
    project.write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
  <ItemGroup><ProjectReference Include="{escape(str(root / 'Contracts/Contracts.csproj'))}" /></ItemGroup>
  <Import Project="{escape(str(root / 'build/CSProve.targets'))}" />
</Project>""", encoding="utf-8")
    (work / "Check.cs").write_text("""using MiniRattle;
public static class Check {
    [Ensures("result == n")] public static int Good(int n) => n;
    [Ensures("result == n")] public static int Bug(int n) => 0;
    [Ensures("result == typo")] public static int Typo(int n) => n;
    [Ensures("result == (n")] public static int Syntax(int n) => n;
    [Requires("n >= 0")] public static int Missing(int n) => n;
}
""", encoding="utf-8")
    restore = ["restore", project]
    if (root / "tools/NuGet.Config").exists():
        restore.extend(["--configfile", root / "tools/NuGet.Config", "--source", root / "tools/packages"])
    run(*restore)
    build = ["build", project, "-c", "Release", "--no-restore", "-m:1"]
    out = run(*build)
    for line, code in [(5, "CSP002"), (6, "CSP001"), (7, "CSP003")]:
        assert f"Check.cs({line},6): warning {code}" in out, out
    assert "CSP101" not in out and "AD0001" not in out, out
    build.append("-p:CSProveVerifyOnBuild=true")
    out = run(*build, "-p:CSProveMethod=Check.Good")
    assert "CSProve proved 1 of 1" in out, out
    out = run(*build, "-p:CSProveMethod=Check.Bug", expected=1)
    assert "Check.cs(4," in out and "error CSP101: Check.Bug" in out and '"n":' in out, out
    out = run(*build, expected=1)
    assert "CSP101" in out and "CSP102" in out, out
    dll = work / "bin/Release/net8.0/Check.dll"
    dll.with_suffix(".pdb").unlink()
    out = run(verifier, dll, "--msbuild", "--method", "Check.Bug", expected=1)
    assert "Check.dll: error CSP101" in out, out

print("Passed compiler diagnostics, proof builds, method selection and PDB fallback")
