"""Local MiniRattle contract index and newline-framed MCP stdio service."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import sqlite3
import shutil
import subprocess
import sys

ROOT = Path(__file__).resolve().parent
SDK = ROOT / "tools/dotnet"
def executable(name):
    bundled = SDK / (name + ".exe")
    if bundled.is_file():
        return bundled
    path = shutil.which(name)
    if not path:
        raise RuntimeError(f"Install {name} on PATH")
    return Path(path).resolve()

DOTNET = executable("dotnet")
Z3 = executable("z3")
BIN = ROOT / "Verifier/bin/Release/net8.0"
DEFAULT = ROOT / "Samples/bin/Release/net8.0/Samples.dll"
WITNESS_TOOLS = {
    "find_counterexample": "Search bounded paths for a concrete contract violation or exception.",
    "minimize_counterexample": "Prefer short arrays and small values for a failure. Optionally supply original inputs.",
    "generate_regression_test": "Return xUnit source for a reproducible failure without writing files.",
    "get_execution_trace": "Trace loop headers and the failing return or exception from entry.",
    "explain_failure": "Explain a bounded witness and any uniquely determined expected return.",
    "replay_counterexample": "Recheck supplied inputs under the CIL model without executing the assembly.",
}
TOOLS = {
    **WITNESS_TOOLS,
    "verify_changes": "Scan the configured assembly. Reuse unchanged proofs and summarize outcomes.",
    "verify_method": "Check a method and its dependencies from scratch and return its report.",
    "infer_contract": "Generate and independently verify suggested postconditions for one method. No source changes.",
    "get_inferred": "Read stored template suggestions for the current build without running the verifier.",
    "check_candidate": "Check a submitted postcondition under the original requirements without changing contracts.",
    "diagnose_method": "Return a fresh failure witness, original requirements and source expression for one method.",
    "suggest_repair": "Try local expression repairs. Prove the original contract and preserve previously valid results. Preview only.",
    "check_repair": "Test a replacement C# expression against the contract and prior behavior. Never edits source.",
    "get_contract": "Read the current build's contract and verification status.",
    "get_invariants": "Read class invariants, loop predicates and recursive or loop termination measures.",
    "get_effects": "Read the write frame, class invariants and recorded field checks.",
    "get_control_flow": "Read basic blocks and loop contracts using CIL offsets.",
    "get_obligation": "Recheck one 1-based obligation ID and return its SMT-LIB query and solver result.",
    "list_counterexamples": "List recorded concrete and potential witnesses for the current build.",
    "get_obligations": "Read generated proof obligation descriptions and the method verdict.",
    "get_dependencies": "Read direct calls encountered during verification.",
    "get_counterexample": "Read the recorded failure or possible witness and its status.",
}

def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def build_id(target):
    symbols = target.with_suffix(".pdb")
    return digest(target) + ":" + (digest(symbols) if symbols.exists() else "no-pdb")

def engine():
    return ":".join(map(digest, [BIN / "Verifier.dll", BIN / "CSProve.Verification.dll", BIN / "Mono.Cecil.dll",
                                 Z3, *Z3.parent.glob("libz3.*")]))

class Index:
    def __init__(self, assembly, database, sources=None):
        self.target = assembly.resolve(strict=True)
        self.sources = sources.resolve(strict=True) if sources else (
            ROOT / "Samples" if self.target == DEFAULT.resolve() else None)
        self.db = sqlite3.connect(database, timeout=15)
        self.db.executescript("""
            CREATE TABLE IF NOT EXISTS inference(
              build TEXT, engine TEXT, signature TEXT, method TEXT, origin TEXT,
              expression TEXT, report TEXT, PRIMARY KEY(build,engine,signature,origin,expression));
            CREATE TABLE IF NOT EXISTS verification(
              build TEXT, engine TEXT, signature TEXT, method TEXT, status TEXT,
              proof TEXT, report TEXT, PRIMARY KEY(build,engine,signature));
            CREATE INDEX IF NOT EXISTS proofs ON verification(engine,status,proof);
            CREATE VIEW IF NOT EXISTS contracts AS
              SELECT build,engine,signature,status,json_extract(report,'$.Requires') AS pre,
              json_extract(report,'$.Ensures') AS post FROM verification;
            CREATE VIEW IF NOT EXISTS effects AS
              SELECT build,engine,signature,status,json_extract(report,'$.Modifies') AS modifies,
              json_extract(report,'$.ClassInvariants') AS invariants FROM verification
              WHERE json_type(report,'$.ClassInvariants')='object';
            CREATE VIEW IF NOT EXISTS dependencies AS
              SELECT build,engine,signature,d.value AS callee FROM verification,
              json_each(report,'$.Dependencies') d;
            CREATE VIEW IF NOT EXISTS counterexamples AS
              SELECT build,engine,signature,status,report FROM verification
              WHERE json_type(report,'$.Inputs')='object';
        """)

    def verifier_env(self):
        return dict(os.environ, DOTNET_ROOT=str(DOTNET.parent), DOTNET_NOLOGO="1",
                   DOTNET_CLI_HOME=str(ROOT / "tools/home"), DOTNET_CLI_TELEMETRY_OPTOUT="1",
                   PATH=str(Z3.parent) + os.pathsep + os.environ.get("PATH",""))

    def repair(self, tool, method, args):
        if self.sources is None:
            raise ValueError("Configure --sources for this assembly before requesting repair")
        expected = {"method","expression"} if tool=="check_repair" else {"method"}
        if set(args)!=expected or not isinstance(method,str) or not method.strip():
            raise ValueError("Select one method and only the documented arguments")
        identity = build_id(self.target), engine()
        cmd = [DOTNET, BIN / "Verifier.dll", self.target, "--json", "--method", method,
               "--sources", self.sources, "--diagnose" if tool=="diagnose_method" else "--repair"]
        if tool=="check_repair":
            expr=args["expression"]
            if not isinstance(expr,str) or not expr.strip() or len(expr)>512 or any(ord(c)<32 for c in expr):
                raise ValueError("Expected one C# expression of up to 512 characters")
            cmd.extend(["--replacement",expr])
        # Do not expose source selection, writes, command flags or shell evaluation to MCP clients.
        proc=subprocess.run(cmd,capture_output=True,text=True,encoding="utf-8",env=self.verifier_env(),
                            cwd=ROOT,timeout=180)
        if proc.returncode not in (0,1,2) or not proc.stdout.strip():
            raise RuntimeError(proc.stderr or "Repair preview failed")
        if identity != (build_id(self.target),engine()):
            raise RuntimeError("Build changed during repair. Retry.")
        return json.loads(proc.stdout)

    def verify(self, method=None, fresh=False, obligation=None, infer=False, candidate=None):
        build, version = build_id(self.target), engine()
        proposing = infer or candidate is not None
        keys = [] if fresh or proposing else [x[0] for x in self.db.execute(
            "SELECT DISTINCT proof FROM verification WHERE engine=? AND status='PROVED' AND proof IS NOT NULL", (version,))]
        env = self.verifier_env()
        cmd = [DOTNET, BIN / "Verifier.dll", self.target, "--json"]
        if infer:
            cmd.append("--infer")
        elif candidate is not None:
            cmd.extend(["--candidate",candidate])
        else:
            cmd.append("--trusted-proof-keys")
        if method:
            cmd.extend(["--method", method])
        if obligation is not None:
            cmd.extend(["--obligation",str(obligation)])
        proc = subprocess.run(cmd, input=json.dumps(keys), text=True, encoding="utf-8",
                              capture_output=True, env=env, cwd=ROOT, timeout=300)
        if proc.returncode not in (0,1,2) or not proc.stdout.strip():
            raise RuntimeError(proc.stderr or "Verifier failed")
        reports = json.loads(proc.stdout)
        if not reports:
            raise ValueError("No matching annotated method")
        if (build, version) != (build_id(self.target), engine()):
            raise RuntimeError("Build changed during verification. Retry.")
        if proposing:
            # Keep candidate reports out of the proof cache and all handwritten-contract views.
            with self.db:
                self.db.execute("INSERT OR REPLACE INTO inference VALUES(?,?,?,?,?,?,?)",
                    (build,version,reports["Signature"],reports["Method"],reports["Origin"],
                     candidate or "", json.dumps(reports)))
            return reports
        if obligation is not None:
            if len(reports)!=1 or not reports[0].get("SmtQuery"):
                raise ValueError("Select one signature and an available 1-based obligation ID")
            report = reports[0]
            query = report["SmtQuery"]
            # Only execute the freshly generated query, never client text or cached SQL data.
            out = subprocess.run([Z3,"-in","-smt2"],input=query,text=True,capture_output=True,timeout=20,env=env)
            result = out.stdout.strip()
            if out.returncode or result not in ("sat","unsat","unknown"):
                raise RuntimeError("Single obligation solver error")
            return dict(signature=report["Signature"],methodStatus=report["Status"],id=obligation,
                        description=report["Obligations"][obligation-1],solver=result,smt=query)
        with self.db:
            self.db.executemany("INSERT OR REPLACE INTO verification VALUES(?,?,?,?,?,?,?)",
                [(build, version, r["Signature"], r["Method"], r["Status"], r["ProofKey"], json.dumps(r))
                 for r in reports])
        if method:
            return reports
        return dict(build=build, methods=len(reports), reused=sum(r["Reused"] for r in reports),
                    proved=sum(r["Status"]=="PROVED" for r in reports),
                    issues={r["Signature"]:r["Status"] for r in reports if r["Status"]!="PROVED"})

    def counterexample(self, tool, args):
        method = args.get("method")
        bound = args.get("bound", 3)
        if (set(args) - {"method","bound","inputs"} or not isinstance(method,str) or not method.strip()
                or type(bound) is not int or not 0 <= bound <= 5):
            raise ValueError("Expected method and optional integer bound 0..5")
        cmd = [DOTNET, BIN / "Verifier.dll", self.target, "--find", "--json",
               "--method", method, "--bound", str(bound)]
        if "inputs" in args:
            inputs = args["inputs"]
            if not isinstance(inputs,dict) or len(json.dumps(inputs)) > 4096:
                raise ValueError("Expected a small object of named inputs")
            cmd.extend(["--replay", json.dumps(inputs)])
        elif tool == "replay_counterexample":
            raise ValueError("Supply the original named inputs")
        if tool == "minimize_counterexample" or ("inputs" not in args and tool != "find_counterexample"):
            cmd.append("--minimize")
        proc = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8",
                              env=self.verifier_env(), timeout=35)
        if not proc.stdout or proc.returncode not in (0,1,2):
            raise ValueError(proc.stderr or "Counterexample search failed")
        result = json.loads(proc.stdout)
        if tool == "explain_failure" and result["Status"] == "FOUND":
            detail = result["Detail"]
            if result["Result"] is None:
                result["Explanation"] = f"The modeled execution raises {detail}."
            else:
                message = f"Returning {result['Result']} violates {detail}."
                if result["Expected"] is not None:
                    message += f" The contract requires {result['Expected']} for these inputs."
                result["Explanation"] = message
        if tool == "generate_regression_test" and result["Status"] == "FOUND" and not result["RegressionTest"]:
            raise ValueError("No accessible regression test for this witness")
        return result

    def call(self, tool, args):
        if tool not in TOOLS or not isinstance(args, dict):
            raise ValueError("Invalid tool or arguments")
        if tool in WITNESS_TOOLS:
            return self.counterexample(tool, args)
        if tool == "verify_changes" and not args:
            return self.verify()
        if tool == "list_counterexamples" and not args:
            rows = self.db.execute("""SELECT report FROM counterexamples WHERE build=? AND engine=?
                ORDER BY signature""",(build_id(self.target),engine()))
            return [{k:r[k] for k in ("Signature","Status","Detail","WitnessId","Bounds")}
                    for r in (json.loads(row[0]) for row in rows)]
        method = args.get("method")
        if tool in ("diagnose_method","suggest_repair","check_repair"):
            return self.repair(tool,method,args)
        if tool == "check_candidate":
            expr = args.get("ensures")
            if (set(args)!={"method","ensures"} or not isinstance(method,str) or not method.strip()
                or not isinstance(expr,str) or not expr.strip() or len(expr)>2048 or "\0" in expr):
                raise ValueError("Expected method and a postcondition of 1 to 2048 characters")
            return self.verify(method,candidate=expr)
        if tool == "get_obligation":
            n = args.get("id")
            if set(args)!={"method","id"} or type(n) is not int or not 1<=n<=512 or not isinstance(method,str) or not method.strip():
                raise ValueError("Expected method and integer id from 1 to 512")
            return self.verify(method, fresh=True, obligation=n)
        if tool in ("verify_changes","list_counterexamples") or set(args)!={"method"} or not isinstance(method,str) or not method.strip():
            raise ValueError("Expected one method name or signature")
        if tool == "infer_contract":
            return self.verify(method,infer=True)
        if tool == "get_inferred":
            rows=self.db.execute("""SELECT report FROM inference WHERE build=? AND engine=?
                AND origin='templates' AND (method=? OR signature=?)""",
                (build_id(self.target),engine(),method,method)).fetchall()
            if len(rows)!=1:
                raise ValueError("Run infer_contract for one unique method or select its full signature")
            return json.loads(rows[0][0])
        if tool == "verify_method":
            return self.verify(method, fresh=True)
        rows = self.db.execute("""SELECT report FROM verification WHERE build=? AND engine=?
             AND (method=? OR signature=?) ORDER BY signature""",
             (build_id(self.target), engine(), method, method)).fetchall()
        if not rows:
            raise ValueError("No current report. Run verify_method or verify_changes.")
        fields = {"get_contract":["Parameters","ParameterTypes","ReturnType","Requires","Ensures","Modifies","ClassInvariants","Decreases","RecursiveGroup"],
                  "get_invariants":["Loops","ClassInvariants","Decreases","RecursiveGroup"],
                  "get_effects":["Modifies","ClassInvariants","Obligations"], "get_obligations":["Obligations","WitnessId"],
                  "get_control_flow":["Blocks","Loops"],
                  "get_dependencies":["Dependencies","RecursiveGroup"], "get_counterexample":["ParameterTypes","ReturnType","Inputs","Result","LoopHead","Bounds","WitnessId","State","CollectionsAtCheck"]}[tool]
        return [{k:r[k] for k in ["Signature","Status","Detail"]+fields}
                for r in map(lambda row: json.loads(row[0]), rows)]

def schema(name):
    fields = {} if name in ("verify_changes","list_counterexamples") else {"method":{"type":"string"}}
    if name in WITNESS_TOOLS:
        fields["bound"] = dict(type="integer",minimum=0,maximum=5)
        fields["inputs"] = dict(type="object", maxProperties=8)
        return dict(type="object",properties=fields,additionalProperties=False,
                    required=["method","inputs"] if name=="replay_counterexample" else ["method"])
    if name == "check_repair":
        fields["expression"] = dict(type="string",minLength=1,maxLength=512)
    if name == "check_candidate":
        fields["ensures"] = dict(type="string",minLength=1,maxLength=2048)
    if name == "get_obligation":
        fields["id"] = dict(type="integer",minimum=1,maximum=512)
    return dict(type="object",properties=fields,required=list(fields),additionalProperties=False)

def serve(index):
    versions = ["2025-11-25","2025-06-18","2025-03-26","2024-11-05"]
    for line in sys.stdin:
        reply = {"jsonrpc":"2.0","id":None}
        try:
            msg = json.loads(line)
            if not isinstance(msg,dict) or msg.get("jsonrpc")!="2.0" or not isinstance(msg.get("method"),str):
                raise ValueError("Invalid request")
            if "id" not in msg:
                continue
            reply["id"] = msg["id"]
            action, p = msg["method"], msg.get("params",{})
            if action == "initialize":
                v = p.get("protocolVersion")
                reply["result"] = dict(protocolVersion=v if v in versions else versions[0],
                    capabilities={"tools":{}},serverInfo={"name":"minirattle","version":"1.3.1"})
            elif action == "ping":
                reply["result"] = {}
            elif action == "tools/list":
                reply["result"] = {"tools":[dict(name=n,description=d,inputSchema=schema(n))
                    for n,d in TOOLS.items()]}
            elif action == "tools/call":
                try:
                    value = index.call(p["name"],p.get("arguments",{}))
                    content, error = json.dumps(value), False
                except Exception as exc:
                    content, error = str(exc), True
                reply["result"] = dict(content=[dict(type="text",text=content)],isError=error)
            else:
                reply["error"] = dict(code=-32601,message="Method not found")
        except Exception as exc:
            reply["error"] = dict(code=-32700 if isinstance(exc,json.JSONDecodeError) else -32600,message=str(exc))
        print(json.dumps(reply),flush=True)

if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("operation", choices=["serve","fresh",*TOOLS])
    parser.add_argument("method", nargs="?")
    parser.add_argument("--bound",type=int)
    parser.add_argument("--inputs",type=json.loads)
    parser.add_argument("--id",type=int)
    parser.add_argument("--ensures")
    parser.add_argument("--sources",type=Path)
    parser.add_argument("--expression")
    parser.add_argument("--assembly",type=Path,default=DEFAULT)
    parser.add_argument("--database",type=Path,default=ROOT / "contracts.sqlite")
    opts = parser.parse_args()
    index = Index(opts.assembly,opts.database,opts.sources)
    if opts.operation=="serve":
        serve(index)
    else:
        args = {"method":opts.method} if opts.method else {}
        if opts.bound is not None:
            args["bound"] = opts.bound
        if opts.inputs is not None:
            args["inputs"] = opts.inputs
        if opts.expression is not None:
            args["expression"] = opts.expression
        if opts.ensures is not None:
            args["ensures"] = opts.ensures
        if opts.id is not None:
            args["id"] = opts.id
        data = index.verify(fresh=True) if opts.operation=="fresh" else index.call(opts.operation,args)
        print(json.dumps(data,indent=2))
