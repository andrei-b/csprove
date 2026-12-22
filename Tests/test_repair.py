"""End-to-end tests for repair previews and explicit writes in a disposable project."""
import json
import os
from pathlib import Path
import subprocess
import tempfile
from xml.sax.saxutils import escape

ROOT = Path(__file__).resolve().parents[1]
TOOLS = ROOT / "tools/dotnet"
ENV = dict(os.environ, PATH=str(TOOLS) + os.pathsep + os.environ.get("PATH",""),
           DOTNET_CLI_HOME=str(ROOT / "tools/home"), DOTNET_NOLOGO="1",
           DOTNET_CLI_TELEMETRY_OPTOUT="1")
if (TOOLS / "dotnet.exe").exists():
    ENV["DOTNET_ROOT"] = str(TOOLS)
    ENV["APPDATA"] = str(ROOT / "tools/home")
DOTNET = TOOLS / "dotnet.exe" if (TOOLS / "dotnet.exe").exists() else "dotnet"
VERIFIER = ROOT / "Verifier/bin/Release/net8.0/Verifier.dll"
SAMPLES = ROOT / "Samples/bin/Release/net8.0/Samples.dll"

def run(*args, expected=0):
    p = subprocess.run([DOTNET, *args], env=ENV, capture_output=True, text=True, timeout=120)
    assert p.returncode == expected, (args, p.returncode, p.stdout, p.stderr)
    return p

def preview(method, *args, expected=0):
    return json.loads(run(VERIFIER,SAMPLES,"--sources",ROOT/"Samples","--repair",
                         "--method",method,"--json",*args,expected=expected).stdout)

for method in ("Everyday.BrokenShipping","Everyday.BrokenStockLeft","Everyday.BrokenNextTrack",
               "Everyday.BrokenPages","Everyday.BrokenSeconds","Typed.BrokenToggle",
               "Typed.BrokenWideSum","Examples.BrokenAbs"):
    report = preview(method)
    assert report["Status"]=="VERIFIED" and report["Trials"][-1]["Status"]=="PROVED",report

assert preview("Examples.BrokenAdd",expected=1)["Replacement"] is None
assert preview("Examples.Max",expected=2)["Status"]=="NOT_APPLICABLE"
assert preview("Calls.BrokenMagnitude",expected=2)["Status"]=="UNSUPPORTED"

with tempfile.TemporaryDirectory() as work:
    folder = Path(work)
    code = folder/"Fare.cs"
    code.write_text("""using MiniRattle;
public static class Fare
{
    [Requires("age >= 0")]
    [Ensures("(age >= 18 && result == 5) || (age < 18 && result == 2)")]
    public static int Cost(int age) => age > 18 ? 5 : 2;
    [Ensures("result == n")]
    public static int Other(int n) => n;
}
""", encoding="utf-8-sig")
    original = code.read_bytes()
    contracts = escape(str(SAMPLES.parent / "MiniRattle.Contracts.dll"))
    project = folder/"Fare.csproj"
    project.write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
  <ItemGroup><Reference Include="MiniRattle.Contracts"><HintPath>{contracts}</HintPath></Reference></ItemGroup>
</Project>""",encoding="utf-8")
    config = folder/"NuGet.Config"
    config.write_text("<configuration><packageSources><clear /></packageSources></configuration>")
    run("restore",project,"--configfile",config)
    def build():
        run("build",project,"--no-restore","--disable-build-servers","-c","Release")
    build()
    output = folder/"bin/Release/net8.0/Fare.dll"
    args = [VERIFIER,output,"--method","Fare.Cost","--repair","--sources",folder,"--json"]
    report = json.loads(run(*args).stdout)
    assert report["Replacement"]=="age >= 18 ? 5 : 2" and report["Original"]["Inputs"]=={"age":18}
    assert code.read_bytes()==original
    for invalid,status in [("5","FAILED"),("age","FAILED"),("true","COMPILE_ERROR"),
                           ("5; }","INVALID"),("Cost(age)","INVALID"),("age++","INVALID")]:
        trial = json.loads(run(*args,"--apply","--replacement",invalid,expected=1).stdout)
        assert trial["Trials"][0]["Status"]==status,trial
        assert code.read_bytes()==original
    assert not list(folder.glob("*.bak"))
    applied = json.loads(run(*args,"--apply","--replacement",report["Replacement"]).stdout)
    assert applied["Status"]=="APPLIED" and (folder/applied["Backup"]).read_bytes()==original
    assert code.read_bytes()==original.replace(b"age > 18 ?",b"age >= 18 ?")
    assert "checksum" in run(*args,expected=2).stderr
    build()
    verified = json.loads(run(VERIFIER,output,"--json").stdout)
    assert len(verified)==2 and all(r["Status"]=="PROVED" for r in verified)
print("PASS: eight automatic fixes, refusal cases, reversible apply, stale source check and rebuilt project.")
