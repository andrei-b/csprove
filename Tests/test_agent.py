import json, subprocess, pathlib, sys
root = pathlib.Path(__file__).resolve().parents[1]
cfg = json.loads((root / "qwen-mcp.json").read_text())["mcpServers"]["minirattle"]
p = subprocess.Popen([cfg["command"],*cfg["args"]],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True)
def request(action, **params):
    p.stdin.write(json.dumps(dict(jsonrpc="2.0",id=1,method=action,params=params))+"\n")
    p.stdin.flush()
    reply = json.loads(p.stdout.readline())
    assert reply["id"]==1 and "result" in reply, reply
    return reply["result"]
def call(name,method=None):
    r=request("tools/call",name=name,arguments={"method":method} if method else {})
    assert not r["isError"],r
    return json.loads(r["content"][0]["text"])
try:
    assert request("initialize",protocolVersion="2025-06-18")["protocolVersion"]=="2025-06-18"
    p.stdin.write('{"jsonrpc":"2.0","method":"notifications/initialized"}\n')
    assert len(request("tools/list")["tools"])==7
    first=call("verify_changes")
    second=call("verify_changes")
    assert second["reused"]==second["proved"]==25 and len(second["issues"])==15,second
    assert call("get_contract","Calls.Max3")[0]["Status"]=="PROVED"
    assert "Examples::Max(" in call("get_dependencies","Calls.Max3")[0]["Dependencies"][0]
    assert call("get_counterexample","Calls.BrokenMagnitude")[0]["Inputs"]=={"x":-2147483648}
    assert call("get_invariants","Loops.Sum")[0]["Loops"][0]["Decreases"]=="n - i"
    assert len(call("get_obligations","Loops.Sum")[0]["Obligations"])==9
    typed = call("get_contract","Typed.CanMove")[0]
    assert typed["ParameterTypes"]==["System.Boolean","System.Boolean","System.Byte"]
    assert typed["ReturnType"]=="System.Boolean"
    assert call("get_counterexample","Typed.BrokenCounter")[0]["Inputs"]["n"]==2**64-1
    assert isinstance(call("get_counterexample","Typed.BrokenToggle")[0]["Result"],bool)
    assert not call("verify_method","Calls.Max3")[0]["Reused"]
    assert request("tools/call",name="get_contract",arguments={"method":"Absent"})["isError"]
    print("MCP passed: all seven tools, 25 reused proofs, 15 expected failures")
finally:
    p.stdin.close()
    p.wait(timeout=5)
