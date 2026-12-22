"""Install the local packages into an isolated consumer and exercise the tool and API."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
from xml.sax.saxutils import quoteattr

root = Path(__file__).resolve().parents[1]
feed = root / "artifacts/packages"
version = "1.3.1"

with tempfile.TemporaryDirectory(prefix="csprove packages ") as folder:
    work = Path(folder)
    env = dict(os.environ, NUGET_PACKAGES=str(work / "cache"))
    env.setdefault("DOTNET_ROOT", str(Path(shutil.which("dotnet")).resolve().parent))

    def run(*cmd, expected=0):
        p = subprocess.run(cmd, cwd=root, env=env, text=True, capture_output=True, timeout=120)
        output = p.stdout + p.stderr
        assert p.returncode == expected, (cmd, p.returncode, output)
        return output

    config = work / "NuGet.Config"
    # Use the restored Cecil package offline when the repository has a local feed.
    dependencies = root / "tools/packages"
    source = str(dependencies) if (dependencies / "mono.cecil.0.11.6.nupkg").exists() else "https://api.nuget.org/v3/index.json"
    config.write_text(f"""<configuration><packageSources><clear/>
      <add key="local" value={quoteattr(str(feed))}/>
      <add key="dependencies" value={quoteattr(source)}/>
    </packageSources><packageSourceMapping>
      <packageSource key="local"><package pattern="CSProve.*"/></packageSource>
      <packageSource key="dependencies"><package pattern="Mono.Cecil"/></packageSource>
    </packageSourceMapping></configuration>""", encoding="utf-8")
    run("dotnet", "tool", "install", "CSProve.Tool", "--tool-path", work / "bin-tools",
        "--version", version, "--configfile", config)
    cli = work / "bin-tools" / ("csprove.exe" if os.name == "nt" else "csprove")
    assert run(cli, "--version").strip() == f"csprove {version}"
    run("dotnet", "tool", "install", "CSProve.Instrumentation", "--tool-path", work / "bin-tools",
        "--version", "1.4.0-preview.1", "--configfile", config)
    instrument = work / "bin-tools" / ("csprove-instrument.exe" if os.name == "nt" else "csprove-instrument")
    project = work / "Consumer.csproj"
    project.write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
      <PropertyGroup><TargetFramework>net8.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
      <ItemGroup>
        <PackageReference Include="CSProve.Contracts" Version="{version}"/>
        <PackageReference Include="CSProve.Runtime" Version="1.4.0-preview.1"/>
        <PackageReference Include="CSProve.Verification" Version="{version}"/>
      </ItemGroup>
    </Project>""", encoding="utf-8")
    (work / "Program.cs").write_text("""using MiniRattle;
using CSProve;
using CSProve.Runtime;
using System.Linq;
public static class Consumer
{
    [Ensures("result == n")] public static int Good(int n) => n;
    [Ensures("result == n")] public static int Bug(int n) => 0;
    [Ensures("result == typo")] public static int Invalid(int n) => n;
    [Requires("map != null")]
    [Modifies("map")]
    [Ensures("contains(map, key) && map[key] == value")]
    public static void Set(System.Collections.Generic.Dictionary<int,int> map, int key, int value)
        => map[key] = value;
    [Requires("n >= 0"), Decreases("n"), Ensures("result == n")]
    public static int Count(int n) => n == 0 ? 0 : 1 + Count(n - 1);
    public static int Main()
    {
        try { RuntimeContract.Require(Good(-1) >= 0); return 2; }
        catch (ContractViolationException e) when (e.Kind == ContractKind.Precondition &&
            e.Expression == "Good(-1) >= 0" && e.MemberName == "Main" && e.LineNumber > 0) { }
        var proof = ContractVerifier.Verify(typeof(Consumer).Assembly.Location, null, new SolverOptions(Profile:true));
        return proof.Methods.All(m => m.Verdict == Verdict.Invalid || m.Evidence.SolverProfile?.Checks == 2) && proof.Methods.Count == 5 && proof.ExitCode == 2 &&
            proof.Methods.Single(m => m.Method == "Consumer.Count").Verdict == Verdict.Proved &&
            proof.Methods.Single(m => m.Method == "Consumer.Set").Verdict == Verdict.Proved &&
            proof.Methods.Single(m => m.Method == "Consumer.Good").Verdict == Verdict.Proved &&
            proof.Methods.Single(m => m.Method == "Consumer.Bug").Verdict == Verdict.Failed &&
            proof.Methods.Single(m => m.Method == "Consumer.Invalid").Verdict == Verdict.Invalid ? 0 : 1;
    }
}
""", encoding="utf-8")
    run("dotnet", "restore", project, "--configfile", config)
    output = run("dotnet", "build", project, "--no-restore", "-c", "Release")
    assert "warning CSP002" in output and "AD0001" not in output, output
    assert "Unknown contract name 'contains'" not in output, output
    assembly = work / "bin/Release/net8.0/Consumer.dll"
    run("dotnet", assembly)
    # The fixture contains an intentionally invalid postcondition. The packaged tool must reject it.
    assert "typo" in run(instrument, assembly, work / "checked/Consumer.dll", expected=2)
    assert "PROVED" in run(cli, assembly, "--method", "Consumer.Good")
    failure = json.loads(run(cli, assembly, "--method", "Consumer.Bug", "--json", expected=1))[0]
    assert failure["Status"] == "FAILED" and failure["Inputs"]["n"] != 0, failure
    witness = json.loads(run(cli, assembly, "--method", "Consumer.Bug", "--find", "--minimize", "--json", expected=1))
    assert witness["Expected"] == witness["Inputs"]["n"] and witness["Result"] == 0
    assert "Assert.Equal(" in run(cli, assembly, "--method", "Consumer.Bug", "--find", "--xunit", expected=1)
    assert "CSP102" in run(cli, assembly, "--msbuild", "--method", "Consumer.Invalid", expected=2)
    assert "VERIFIED" in run(cli, assembly, "--method", "Consumer.Bug", "--sources", work,
                             "--repair", "--replacement", "n")
print("Passed isolated tool installation, runtime contracts, compiler diagnostics, public API, CLI verdicts and repair")
