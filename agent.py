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
TOOLS = {
    "verify_changes": "Scan the configured assembly. Reuse unchanged proofs and summarize outcomes.",
    "verify_method": "Check a method and its dependencies from scratch and return its report.",
    "get_contract": "Read the current build's contract and verification status.",
    "get_invariants": "Read loop headers, invariant predicates and termination measures.",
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
    return ":".join(map(digest, [BIN / "Verifier.dll", BIN / "Mono.Cecil.dll",
                                 Z3, *Z3.parent.glob("libz3.*")]))

class Index:
    def __init__(self, assembly, database):
        self.target = assembly.resolve(strict=True)
        self.db = sqlite3.connect(database, timeout=15)
        self.db.executescript("""
            CREATE TABLE IF NOT EXISTS verification(
              build TEXT, engine TEXT, signature TEXT, method TEXT, status TEXT,
              proof TEXT, report TEXT, PRIMARY KEY(build,engine,signature));
            CREATE INDEX IF NOT EXISTS proofs ON verification(engine,status,proof);
            CREATE VIEW IF NOT EXISTS contracts AS
              SELECT build,engine,signature,status,json_extract(report,'$.Requires') AS pre,
              json_extract(report,'$.Ensures') AS post FROM verification;
            CREATE VIEW IF NOT EXISTS dependencies AS
              SELECT build,engine,signature,d.value AS callee FROM verification,
              json_each(report,'$.Dependencies') d;
            CREATE VIEW IF NOT EXISTS counterexamples AS
              SELECT build,engine,signature,status,report FROM verification
              WHERE json_type(report,'$.Inputs')='object';
        """)

    def verify(self, method=None, fresh=False):
        build, version = build_id(self.target), engine()
        keys = [] if fresh else [x[0] for x in self.db.execute(
            "SELECT DISTINCT proof FROM verification WHERE engine=? AND status='PROVED' AND proof IS NOT NULL", (version,))]
        env = dict(os.environ, DOTNET_ROOT=str(DOTNET.parent), DOTNET_NOLOGO="1",
                   DOTNET_CLI_HOME=str(ROOT / "tools/home"), DOTNET_CLI_TELEMETRY_OPTOUT="1",
                   PATH=str(Z3.parent) + os.pathsep + os.environ.get("PATH",""))
        cmd = [DOTNET, BIN / "Verifier.dll", self.target, "--json", "--trusted-proof-keys"]
        if method:
            cmd.extend(["--method", method])
        proc = subprocess.run(cmd, input=json.dumps(keys), text=True, encoding="utf-8",
                              capture_output=True, env=env, cwd=ROOT, timeout=300)
        if proc.returncode not in (0,1,2) or not proc.stdout.strip():
            raise RuntimeError(proc.stderr or "Verifier failed")
        reports = json.loads(proc.stdout)
        if not reports:
            raise ValueError("No matching annotated method")
        if (build, version) != (build_id(self.target), engine()):
            raise RuntimeError("Build changed during verification. Retry.")
        with self.db:
            self.db.executemany("INSERT OR REPLACE INTO verification VALUES(?,?,?,?,?,?,?)",
                [(build, version, r["Signature"], r["Method"], r["Status"], r["ProofKey"], json.dumps(r))
                 for r in reports])
        if method:
            return reports
        return dict(build=build, methods=len(reports), reused=sum(r["Reused"] for r in reports),
                    proved=sum(r["Status"]=="PROVED" for r in reports),
                    issues={r["Signature"]:r["Status"] for r in reports if r["Status"]!="PROVED"})

    def call(self, tool, args):
        if tool not in TOOLS or not isinstance(args, dict):
            raise ValueError("Invalid tool or arguments")
        if tool == "verify_changes" and not args:
            return self.verify()
        method = args.get("method")
        if tool == "verify_changes" or set(args)!={"method"} or not isinstance(method,str) or not method.strip():
            raise ValueError("Expected one method name or signature")
        if tool == "verify_method":
            return self.verify(method, fresh=True)
        rows = self.db.execute("""SELECT report FROM verification WHERE build=? AND engine=?
             AND (method=? OR signature=?) ORDER BY signature""",
             (build_id(self.target), engine(), method, method)).fetchall()
        if not rows:
            raise ValueError("No current report. Run verify_method or verify_changes.")
        fields = {"get_contract":["Parameters","ParameterTypes","ReturnType","Requires","Ensures"],
                  "get_invariants":["Loops"], "get_obligations":["Obligations"],
                  "get_dependencies":["Dependencies"], "get_counterexample":["ParameterTypes","ReturnType","Inputs","Result","LoopHead"]}[tool]
        return [{k:r[k] for k in ["Signature","Status","Detail"]+fields}
                for r in map(lambda row: json.loads(row[0]), rows)]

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
                    capabilities={"tools":{}},serverInfo={"name":"minirattle","version":"0.4.0"})
            elif action == "ping":
                reply["result"] = {}
            elif action == "tools/list":
                reply["result"] = {"tools":[dict(name=n,description=d,inputSchema=dict(type="object",
                    properties={} if n=="verify_changes" else {"method":{"type":"string"}},
                    required=[] if n=="verify_changes" else ["method"],additionalProperties=False))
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
    parser.add_argument("--assembly",type=Path,default=DEFAULT)
    parser.add_argument("--database",type=Path,default=ROOT / "contracts.sqlite")
    opts = parser.parse_args()
    index = Index(opts.assembly,opts.database)
    if opts.operation=="serve":
        serve(index)
    else:
        data = index.verify(fresh=True) if opts.operation=="fresh" else index.call(
            opts.operation, {"method":opts.method} if opts.method else {})
        print(json.dumps(data,indent=2))
