import json, subprocess, pathlib, sys
root = pathlib.Path(__file__).resolve().parents[1]
p = subprocess.Popen([sys.executable, "-I", str(root / "agent.py"), "serve", "--database", ":memory:"],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True)
def request(action, **params):
    p.stdin.write(json.dumps(dict(jsonrpc="2.0",id=1,method=action,params=params))+"\n")
    p.stdin.flush()
    reply = json.loads(p.stdout.readline())
    assert reply["id"]==1 and "result" in reply, reply
    return reply["result"]
def call(name,method=None,**args):
    r=request("tools/call",name=name,arguments={"method":method,**args} if method else {})
    assert not r["isError"],r
    return json.loads(r["content"][0]["text"])
try:
    assert request("initialize",protocolVersion="2025-06-18")["protocolVersion"]=="2025-06-18"
    p.stdin.write('{"jsonrpc":"2.0","method":"notifications/initialized"}\n')
    assert len(request("tools/list")["tools"])==23
    method = "Everyday.BrokenShipping"
    found = call("find_counterexample", method)
    assert found["Inputs"] == {"subtotal":5000}
    assert call("minimize_counterexample", method, inputs=found["Inputs"])["Expected"] == 0
    assert "Assert.Equal(0," in call("generate_regression_test", method)["RegressionTest"]
    assert call("get_execution_trace", method)["Trace"][-1]["Values"]["result"] == 500
    assert "requires 0" in call("explain_failure", method)["Explanation"]
    assert call("replay_counterexample", method, inputs={"subtotal":4999})["Status"] == "NOT_FOUND"
    assert request("tools/call",name="replay_counterexample",arguments={"method":method})["isError"]
    assert request("tools/call",name="find_counterexample",arguments={"method":method,"bound":99})["isError"]
    first=call("verify_changes")
    second=call("verify_changes")
    assert second["reused"]==second["proved"]==39 and len(second["issues"])==15,second
    assert call("get_contract","Calls.Max3")[0]["Status"]=="PROVED"
    assert "Examples::Max(" in call("get_dependencies","Calls.Max3")[0]["Dependencies"][0]
    assert call("get_counterexample","Calls.BrokenMagnitude")[0]["Inputs"]=={"x":-2147483648}
    assert call("get_invariants","Loops.Sum")[0]["Loops"][0]["Decreases"]=="n - i"
    assert len(call("get_obligations","Loops.Sum")[0]["Obligations"])==9
    blocks=call("get_control_flow","Algorithms.BinarySearch")[0]["Blocks"]
    assert any(to < b["Start"] for b in blocks for to in b["Successors"])
    assert len(call("list_counterexamples"))==15
    proof=call("get_obligation","Algorithms.Maximum",id=1)
    assert proof["solver"]=="unsat" and "(check-sat)" in proof["smt"]
    failure=call("get_counterexample","Calls.BrokenMagnitude")[0]
    assert call("get_obligation","Calls.BrokenMagnitude",id=failure["WitnessId"])["solver"]=="sat"
    assert request("tools/call",name="get_obligation",arguments={"method":"Loops.Sum","id":0})["isError"]
    robot=call("get_effects","Robot.ConsumeEnergy")[0]
    assert robot["Modifies"]==["this.Battery"] and len(robot["ClassInvariants"]["this"])==3
    assert "this.Owner" in call("get_contract","Station.Reserve")[0]["Modifies"]
    assert "robot" in call("get_invariants","Station.Reserve")[0]["ClassInvariants"]
    discovered=call("infer_contract","Discovery.Larger")
    assert discovered["DeclaredStatus"]=="UNANNOTATED"
    assert {c["Ensures"] for c in discovered["Candidates"] if c["Status"]=="PROVED"} >= {
        "result >= a","result >= b","result == a || result == b"}
    assert call("get_inferred","Discovery.Larger")==discovered
    refuted=call("check_candidate","Discovery.Larger",ensures="result < a")
    assert refuted["Candidates"][0]["Status"]=="FAILED" and refuted["Origin"]=="submitted"
    assert call("get_inferred","Discovery.Larger")==discovered
    assert request("tools/call",name="get_contract",arguments={"method":"Discovery.Larger"})["isError"]
    existing=call("get_contract","Examples.BrokenAbs")
    weaker=call("check_candidate","Examples.BrokenAbs",ensures="result == x || result == -x")
    assert weaker["DeclaredStatus"]=="FAILED" and weaker["Candidates"][0]["Status"]=="PROVED"
    assert call("get_contract","Examples.BrokenAbs")==existing
    assert request("tools/call",name="check_candidate",arguments={"method":"Discovery.Larger","ensures":""})["isError"]
    diagnostic=call("diagnose_method","Everyday.BrokenShipping")
    assert diagnostic["Original"]["Inputs"]=={"subtotal":5000}
    assert diagnostic["Status"]=="DIAGNOSED" and diagnostic["File"]=="Everyday.cs"
    repair=call("suggest_repair","Everyday.BrokenShipping")
    assert repair["Status"]=="VERIFIED" and repair["Replacement"]=="subtotal >= 5000 ? 0 : 500"
    checked=call("check_repair","Everyday.BrokenShipping",expression="subtotal < 5000 ? 500 : 0")
    assert checked["Status"]=="VERIFIED" and checked["Backup"] is None
    regression=call("check_repair","Examples.BrokenAbs",expression="0")
    assert regression["Trials"][0]["Status"]=="REGRESSION" and regression["Replacement"] is None
    assert call("get_contract","Everyday.BrokenShipping")[0]["Status"]=="FAILED"
    assert request("tools/call",name="suggest_repair",arguments={"method":"Everyday.BrokenShipping","apply":True})["isError"]
    typed = call("get_contract","Typed.CanMove")[0]
    assert typed["ParameterTypes"]==["System.Boolean","System.Boolean","System.Byte"]
    assert typed["ReturnType"]=="System.Boolean"
    assert call("get_counterexample","Typed.BrokenCounter")[0]["Inputs"]["n"]==2**64-1
    assert isinstance(call("get_counterexample","Typed.BrokenToggle")[0]["Result"],bool)
    assert not call("verify_method","Calls.Max3")[0]["Reused"]
    assert request("tools/call",name="get_contract",arguments={"method":"Absent"})["isError"]
    print("MCP passed: all 23 tools, 39 reused proofs, 15 expected failures")
finally:
    p.stdin.close()
    p.wait(timeout=5)

# Exercise collection snapshots on an assembly containing deliberately broken methods.
p = subprocess.Popen([sys.executable, "-I", str(root / "agent.py"), "serve", "--database", ":memory:",
                      "--assembly", str(root / "Tests/bin/Release/net8.0/Tests.dll")],
                     stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)
try:
    method = "CollectionBugs.LostValue"
    assert call("verify_method", method)[0]["Status"] == "FAILED"
    assert call("get_effects", method)[0]["Modifies"] == ["a"]
    witness = call("get_counterexample", method)[0]
    before = witness["Inputs"]["a"]["Prefix"]
    assert before[0] != before[1]
    assert witness["CollectionsAtCheck"]["a"]["Prefix"] == [before[1],before[1]]
    method = "RecursionBugs.GoodLeft"
    assert call("verify_method", method)[0]["Status"] == "PROVED"
    assert call("get_contract", method)[0]["Decreases"] == "n"
    assert len(call("get_dependencies", method)[0]["RecursiveGroup"]) == 2
    assert call("get_invariants", method)[0]["Decreases"] == "n"
    obligations = call("get_obligations", method)[0]["Obligations"]
    rank = next(i for i, text in enumerate(obligations, 1) if "strict decrease" in text)
    assert call("get_obligation", method, id=rank)["solver"] == "unsat"
    assert call("verify_method", "RecursionBugs.PairLeft")[0]["Status"] == "UNKNOWN"
    print("MCP passed collection snapshots and recursive proof inspection")
finally:
    p.stdin.close()
    p.wait(timeout=5)
