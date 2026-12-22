using Mono.Cecil;
using Mono.Cecil.Cil;
using static MiniRattle.Verification.Term;

namespace MiniRattle.Verification;

internal sealed partial class Interpreter(MethodDefinition method, Formula formula,
    Dictionary<string,string> inputs, string[] ensures, Func<MethodReference, Report> resolve, List<Loop> loops)
{
    sealed class State(Instruction first, string[] args, string?[] locals)
    {
        internal Instruction? Pc = first;
        internal string[] Args = args;
        internal string?[] Locals = locals;
        internal List<string> Stack = [];
        internal Dictionary<string,string> Fields = [];
        internal Dictionary<string,string> Versions = [];
        internal int Iterations;
        internal List<TracePoint> Trace = [];
        internal bool Abstract;
        internal Loop? Active;
        internal Term Rank;
        internal Dictionary<string,HeadValue>? Head;
        internal string Path = "true";
        internal State Fork(Instruction target, string path) =>
            new(target, [.. Args], [.. Locals]) { Versions = new(Versions), Iterations = Iterations, Trace = [.. Trace], Fields = new(Fields), Stack = [.. Stack], Path = path, Abstract = Abstract, Active = Active, Rank = Rank, Head = Head };

        internal string Pop()
        {
            if (Stack.Count == 0) throw new Unsupported("Stack underflow");
            string value = Stack[^1];
            Stack.RemoveAt(Stack.Count - 1);
            return value;
        }
    }

    Term AsTerm(MetadataType type, string x) => !formula.Integer ? type.Spec(x) :
        type == MetadataType.Array ? new(x,-2) : type == MetadataType.Boolean ? new($"(= {x} 1)",0) : new(x,-1);
    Term Zero => formula.Integer ? new("0",-1) : new(Literal(0));
    readonly Stack<State> work = new();
    int steps;
    internal void Run()
    {
        var body = method.Body;
        if (body.HasExceptionHandlers)
            throw new Unsupported("Exception handlers or unsupported local type");
        var locals = new string?[body.Variables.Count];
        foreach (var v in body.Variables)
        {
            int width = formula.Heap != null && v.VariableType.MetadataType == MetadataType.Class
                ? 32 : v.VariableType.MetadataType.StackWidth();
            if (body.InitLocals) locals[v.Index] = width == 64 ? "#x0000000000000000" : Zero.Text;
        }
        var args = method.Parameters.Select(p => inputs[p.Name]).ToList();
        if (!method.IsStatic) args.Insert(0,"self");
        work.Push(new(body.Instructions.First(),args.ToArray(),locals) { Fields = formula.Heap?.Initial ?? [] });
        while (work.TryPop(out State? s))
        {
            if (formula.Heap != null) formula.Heap.Current = s.Fields;
            while (true)
            {
                if (++steps > 4096) throw new Unsupported("Path exploration limit exceeded");
                var i = s.Pc ?? throw new Unsupported("Missing return");
                formula.Head = s.Head;
                formula.CurrentCollections = s.Versions;
                var loop = loops.FirstOrDefault(l => l.Header == i);
                if (formula.Unroll != null)
                {
                    if (loop != null)
                    {
                        s.Active = loop;
                        var localsAtHeader = method.Parameters.Where(p => !p.ParameterType.IsArray)
                            .ToDictionary(p => p.Name, p => s.Args[p.Index]);
                        foreach (var (name, slot) in loop.Names)
                            if (s.Locals[slot] is {} local) localsAtHeader[name] = formula.Bind(local);
                        s.Trace.Add(new(i.Offset, localsAtHeader));
                    }
                    formula.Trace = s.Trace;
                }
                else if (loop != null && AtHeader(s, loop)) break;
                if (s.Active is {} current && i == current.Body)
                {
                    if (s.Stack.Count != 0) throw new Unsupported("Nonempty loop body stack");
                    if (formula.Unroll is int limit)
                    {
                        // Only the taken guard consumes an iteration. Never assume an invariant here.
                        if (s.Iterations++ >= limit) break;
                        s.Pc = current.First;
                        continue;
                    }
                    formula.Check(s.Path, Term.Binary("<", s.Rank, Zero).Predicate(),
                        $"IL_{current.Header.Offset:x4} termination: negative measure {current.Contract.Decreases}", null, true);
                    s.Pc = current.First;
                    continue;
                }
                s.Pc = i.Next;
                if (i.OpCode.Code == Code.Ret)
                {
                    if (formula.Heap is {} heap)
                    {
                        bool returns = method.ReturnType.MetadataType != MetadataType.Void;
                        if (s.Stack.Count != (returns ? 1 : 0)) throw new Unsupported("Invalid object return stack");
                        string? output = returns ? Store(s.Pop(),method.ReturnType.MetadataType) : null;
                        if (output != null && method.ReturnType.MetadataType == MetadataType.Class)
                            output = formula.Bind(output);
                        heap.Exit(s.Path,$"IL_{i.Offset:x4}",output,ensures);
                        break;
                    }
                    bool hasResult = method.ReturnType.MetadataType != MetadataType.Void;
                    if (s.Stack.Count != (hasResult ? 1 : 0)) throw new Unsupported("Invalid return stack");
                    string? value = hasResult ? Store(s.Pop(), method.ReturnType.MetadataType) : null;
                    // Contracts refer to entry scalar arguments and the latest collection contents.
                    var env = WithCollections(method.Parameters.ToDictionary(p => p.Name,
                        p => AsTerm(p.ParameterType.MetadataType, inputs[p.Name])),s);
                    if (value != null)
                    {
                        formula.Returns?.Add((s.Path,value));
                        env["result"] = AsTerm(method.ReturnType.MetadataType, value);
                    }
                    foreach (string spec in ensures)
                    {
                        string predicate = Specification.Parse(spec, env, formula.Integer);
                        formula.Check(s.Path, $"(not {predicate})", $"IL_{i.Offset:x4} {(s.Active == null ? "" : "loop exit ")}ensures {spec}", value, s.Abstract);
                    }
                    break;
                }
                Step(i, s);
            }
        }
    }

    Dictionary<string,Term> LoopEnv(State state, Loop loop)
    {
        var env = method.Parameters.ToDictionary(p => p.Name,
            p => AsTerm(p.ParameterType.MetadataType, state.Args[p.Index]));
        foreach (var (name,slot) in loop.Names)
            if (state.Locals[slot] is {} value)
                env[name] = AsTerm(method.Body.Variables[slot].VariableType.MetadataType,value);
        return WithCollections(env,state);
    }

    // Stop at the second visit. No iteration bound is assumed.
    bool AtHeader(State state, Loop loop)
    {
        if (state.Stack.Count != 0) throw new Unsupported("Nonempty loop header stack");
        bool back = state.Active == loop;
        var env = LoopEnv(state,loop);
        string label = $"IL_{loop.Header.Offset:x4}";
        foreach (string inv in loop.Contract.Invariants)
            formula.Check(state.Path, $"(not {Specification.Parse(inv,env,formula.Integer)})",
                $"{label} {(back ? "preservation" : "initialization")}: {inv}", null, state.Abstract);
        Term Measure() => Specification.Read(loop.Contract.Decreases,env,integer:formula.Integer,
            requireDefined: ok => formula.Check(state.Path,$"(not {ok})",
                $"{label} termination: undefined measure {loop.Contract.Decreases}",null,true));
        if (back)
        {
            var next = Measure();
            formula.Check(state.Path, Term.Binary(">=", next, state.Rank).Predicate(),
                $"{label} termination: no strict decrease in {loop.Contract.Decreases}", null, true);
            return true;
        }

        // Universally quantify over the modified locations by introducing fresh free inputs.
        string Fresh(string id, MetadataType type)
        {
            string symbol = $"h{steps}_{id}";
            formula.Input(symbol,type);
            return symbol;
        }
        foreach (int slot in loop.Locals)
            state.Locals[slot] = Fresh($"l{slot}", method.Body.Variables[slot].VariableType.MetadataType);
        foreach (int slot in loop.Args)
            state.Args[slot] = Fresh($"a{slot}", method.Parameters[slot].ParameterType.MetadataType);
        if (formula.Writable is {} root)
            state.Versions[root] = formula.FreshContents(root);
        env = LoopEnv(state,loop);
        foreach (string inv in loop.Contract.Invariants)
            state.Path = formula.Bind($"(and {state.Path} {Specification.Parse(inv,env,formula.Integer)})",true);
        // Keep the arbitrary induction state separate from the concrete entry arguments.
        if (!formula.Integer || formula.Extended)
        {
            var snapshot = new Dictionary<string,HeadValue>();
            foreach (var (name,slot) in loop.Names)
                if (state.Locals[slot] is {} local)
                {
                    var t = method.Body.Variables[slot].VariableType.MetadataType;
                    snapshot[name] = new(formula.Bind(local,width:t.StackWidth()), t);
                }
            foreach (var p in method.Parameters)
                if (!formula.Arrays.Contains(inputs[p.Name])) snapshot[p.Name] = new(state.Args[p.Index],p.ParameterType.MetadataType);
            formula.Head = state.Head = snapshot;
        }
        state.Active = loop;
        state.Abstract = true;
        state.Rank = Measure();
        return false;
    }

    string Store(string x, MetadataType type)
    {
        // Preserve the root symbol for reference locals and reassigned parameters.
        if (formula.Heap != null && type == MetadataType.Class) return x;
        if (type is MetadataType.Array or MetadataType.GenericInstance) throw new Unsupported("Collection reassignment");
        if (formula.Integer)
            return formula.Bind(type == MetadataType.Boolean ? $"(mod {x} 2)" : x);
        if (formula.Width(x) != type.StackWidth()) throw new Unsupported("Stack width mismatch");
        return formula.Bind(type.Normalize(x), width: type.StackWidth());
    }

    // Recognize only signed framework overloads. User-defined types named Math
    // and calls with different signatures must go through normal resolution.
    bool TryMath(MethodReference call, State state, Action<string,string> trap)
    {
        if (call.HasThis || call.DeclaringType.FullName != "System.Math" ||
            call.DeclaringType.Scope is not AssemblyNameReference assembly ||
            (assembly.Name, System.Convert.ToHexString(assembly.PublicKeyToken ?? [])) is not
                (("System.Runtime", "B03F5F7F11D50A3A") or ("mscorlib", "B77A5C561934E089") or
                 ("System.Private.CoreLib", "7CEC85D7BEA7798E") or ("netstandard", "CC7B13FFCD2DDD51")))
            return false;

        int arity = call.Name switch { "Abs" => 1, "Min" or "Max" => 2, "Clamp" => 3, _ => 0 };
        var type = call.ReturnType.MetadataType;
        if (arity == 0 || call.Parameters.Count != arity ||
            type is not (MetadataType.Int32 or MetadataType.Int64) ||
            call.Parameters.Any(p => p.ParameterType.MetadataType != type)) return false;
        int width = type.StackWidth();
        bool integer = formula.Integer;
        if (integer && width != 32) throw new Unsupported("Int64 in integer model");
        string Pop()
        {
            var value = state.Pop();
            if (!integer && formula.Width(value) != width) throw new Unsupported("Invalid Math operand");
            return value;
        }
        string less = integer ? "<" : "bvslt";
        string Select(string x, string y, string yes, string no) => $"(ite ({less} {x} {y}) {yes} {no})";
        string result;
        if (arity == 1)
        {
            string x = Pop();
            string min = integer ? "(- 2147483648)" : $"(_ bv{1UL << (width-1)} {width})";
            trap($"(= {x} {min})", "OverflowException");
            result = Select(x, integer ? "0" : $"(_ bv0 {width})",
                integer ? $"(- {x})" : $"(bvneg {x})", x);
        }
        else if (arity == 2)
        {
            string b = Pop(), a = Pop();
            result = call.Name == "Min" ? Select(a,b,a,b) : Select(a,b,b,a);
        }
        else
        {
            string hi = Pop(), lo = Pop(), x = Pop();
            trap($"({less} {hi} {lo})", "ArgumentException");
            result = Select(x,lo,lo,Select(hi,x,hi,x));
        }
        state.Stack.Add(formula.Bind(result, width:width));
        return true;
    }

    void Step(Instruction i, State s)
    {
        Code op = i.OpCode.Code;
        string where = $"IL_{i.Offset:x4}";
        void Push(string v) => s.Stack.Add(v);
        void Const(int n) => Push(!formula.Integer ? Literal(n) : n < 0 ? $"(- {-(long)n})" : n.ToString(System.Globalization.CultureInfo.InvariantCulture));
        void Local(int slot) => Push(s.Locals[slot] ?? throw new Unsupported("Uninitialized local"));

        void Save(int slot) => s.Locals[slot] = Store(s.Pop(), method.Body.Variables[slot].VariableType.MetadataType);
        void Branch(string? condition = null)
        {
            var target = (Instruction)i.Operand;
            if (target.Offset <= i.Offset && (s.Active?.Latch != i || target != s.Active.Body))
                throw new Unsupported($"{where} unexpected backward branch");
            if (condition is null) { s.Pc = target; return; }
            work.Push(s.Fork(target, formula.Bind($"(and {s.Path} {condition})", true)));
            s.Path = formula.Bind($"(and {s.Path} (not {condition}))", true);
        }

        string Compare(string cmp)
        {
            string b = s.Pop(), a = s.Pop();
            if (formula.Integer)
                cmp = cmp switch { "bvslt" => "<", "bvsgt" => ">", "bvsle" => "<=", "bvsge" => ">=",
                    "=" or "distinct" => cmp, _ => throw new Unsupported("Unsigned comparison") };
            return $"({cmp} {a} {b})";
        }
        void Test(string cmp) => Push(formula.Bind($"(ite {Compare(cmp)} {(formula.Integer ? "1 0" : "#x00000001 #x00000000")})"));
        void Trap(string condition, string exception)
        {
            formula.Check(s.Path, condition, $"{where} {exception}", null, s.Abstract);
            s.Path = formula.Bind($"(and {s.Path} (not {condition}))", true);
        }
        void Binary(string operation, bool check = false, bool unsigned = false)
        {
            string b = s.Pop(), a = s.Pop();
            if (formula.Integer)
            {
                if (unsigned) throw new Unsupported("Unsigned arithmetic");
                if (operation == "bvsdiv" && b == "2")
                {
                    Push(formula.Bind($"(ite (>= {a} 0) (div {a} 2) (- (div (- {a}) 2)))"));
                    return;
                }
                string v = formula.Bind(Arithmetic(operation, new(a,-1), new(b,-1)).Text);
                Trap($"(or (< {v} (- 2147483648)) (> {v} 2147483647))", "Int32 range");
                Push(v);
                return;
            }
            int w = formula.Width(a);
            if (w != formula.Width(b)) throw new Unsupported("Mixed stack widths");
            string value = formula.Bind($"({operation} {a} {b})", width:w);
            if (check)
            {
                Term exact = Arithmetic(operation, Primitive.Number(a,w,unsigned), Primitive.Number(b,w,unsigned));
                Trap($"(distinct {exact.Text} {Primitive.Number(value,w,unsigned).Extend(exact.Width)})", "OverflowException");
            }
            if (operation is "bvsdiv" or "bvudiv")
            {
                Trap($"(= {b} (_ bv0 {w}))", "DivideByZeroException");
                if (operation == "bvsdiv")
                    Trap($"(and (= {a} (_ bv{1UL << (w-1)} {w})) (= {b} (bvnot (_ bv0 {w}))))", "OverflowException");
            }
            Push(value);
        }
        void ConvertInteger(MetadataType target, bool check, bool fromUnsigned)
        {
            var x = s.Pop();
            if (formula.Integer) throw new Unsupported("Conversion");
            int source = formula.Width(x), bits = target.Bits();
            var narrowed = Primitive.Resize(x, source, bits, fromUnsigned);
            var y = formula.Bind(Primitive.Resize(narrowed, bits, target.StackWidth(), target.Unsigned()), width:target.StackWidth());
            if (check)
                Trap(Term.Binary("!=", Primitive.Number(x,source,fromUnsigned), target.Spec(y)).Predicate(), "OverflowException");
            Push(y);
        }
        string IsZero(string cmp)
        {
            string x = s.Pop();
            if (formula.Arrays.Contains(x)) return $"({cmp} {x}len (- 1))";
            if (formula.Integer) return $"({cmp} {x} 0)";
            return $"({cmp} {x} (_ bv0 {formula.Width(x)}))";
        }

        switch (op)
        {
            case Code.Ldnull when formula.Heap != null:
                Push(Literal(0)); break;
            case Code.Ldfld: case Code.Stfld:
            {
                if (formula.Heap == null || i.Operand is not FieldDefinition field)
                    throw new Unsupported("Expected same-module instance field");
                var write = op == Code.Stfld ? s.Pop() : null;
                string read = formula.Heap.Access(s.Pop(),field,write,where,ref s.Path);
                if (write == null) Push(read);
                break;
            }
            case Code.Call when i.Operand is MethodDefinition callee && formula.Induction?.Includes(callee) == true:
                RecursiveCall(s, callee, where, formula.Induction);
                break;
            case Code.Call when TryMath((MethodReference)i.Operand, s, Trap):
                break;
            case Code.Callvirt when formula.Extended:
            case Code.Call when formula.Extended:
                CollectionCall(s,(MethodReference)i.Operand,where,Trap);
                break;
            case Code.Call:
            {
                if (formula.Heap != null)
                {
                    if (method.IsConstructor && i.Operand is MethodReference ctor &&
                        ctor.FullName == "System.Void System.Object::.ctor()" && s.Pop() == "self") break;
                    throw new Unsupported("Object calls require a heap effect summary");
                }
                if (formula.Integer) throw new Unsupported("Call");
                var contract = resolve((MethodReference)i.Operand);
                var target = (MethodDefinition)i.Operand;
                if (!target.IsStatic || target.Parameters.Any(p => p.ParameterType.MetadataType == MetadataType.Class))
                    throw new Unsupported("Object calls require a heap effect summary");
                var env = new Dictionary<string,Term>();
                foreach (var parameter in target.Parameters.Reverse())
                {
                    var t = parameter.ParameterType.MetadataType;
                    env[parameter.Name] = t.Spec(Store(s.Pop(), t));
                }
                foreach (var pre in contract.Requires)
                {
                    var condition = Specification.Parse(pre, env);
                    formula.Check(s.Path, $"(not {condition})", $"{where} {contract.Method} requires {pre}", null, s.Abstract);
                    s.Path = formula.Bind($"(and {s.Path} {condition})", true);
                }
                // Strengthen only this continuation. No later assumption can hide an earlier violation.
                var result = $"r{steps}";
                formula.Input(result, target.ReturnType.MetadataType);
                env["result"] = target.ReturnType.MetadataType.Spec(result);
                foreach (var post in contract.Ensures)
                    s.Path = formula.Bind($"(and {s.Path} {Specification.Parse(post, env)})", true);
                s.Abstract = true;
                Push(result);
                break;
            }
            case Code.Ldlen:
            case Code.Ldelem_I4:
            case Code.Stelem_I4:
            {
                string? write = op == Code.Stelem_I4 ? s.Pop() : null;
                if (write != null && formula.Unroll != null) throw new Unsupported("Bounded replay currently requires read-only arrays");
                string? index = op == Code.Ldlen ? null : s.Pop();
                string array = s.Pop();
                if (!formula.Arrays.Contains(array)) throw new Unsupported("Expected int[] argument");
                Trap($"(< {array}len 0)", "NullReferenceException");
                if (index == null)
                {
                    // Roslyn can test the native length directly against zero.
                    if (s.Pc?.OpCode.Code == Code.Conv_I4) s.Pc = s.Pc.Next;
                    else if (s.Pc?.OpCode.Code is not (Code.Brfalse or Code.Brfalse_S or Code.Brtrue or Code.Brtrue_S))
                        throw new Unsupported("Expected int array length");
                    Push($"{array}len");
                }
                else
                {
                    formula.Reads.Add(formula.Checks.Count+1,(array,formula.Bind(index),array+"len"));
                    Trap($"(or (< {index} 0) (>= {index} {array}len))", "IndexOutOfRangeException");
                    string id = s.Versions.GetValueOrDefault(array,array);
                    if (write == null) Push(formula.Bind($"({id}at {index})"));
                    else
                    {
                        if (array != formula.Writable) Trap("true","Write outside Modifies");
                        s.Versions[array] = formula.Update(array+"len",$"(ite (= j {index}) {write} ({id}at j))");
                    }
                }
                break;
            }
            case Code.Nop: break;
            case Code.Ldarg_0: case Code.Ldarg_1: case Code.Ldarg_2: case Code.Ldarg_3:
                Push(s.Args[op - Code.Ldarg_0]); break;
            case Code.Ldarg: case Code.Ldarg_S: Push(s.Args[((ParameterDefinition)i.Operand).Index + (method.IsStatic ? 0 : 1)]); break;
            case Code.Starg: case Code.Starg_S: var p = (ParameterDefinition)i.Operand; s.Args[p.Index + (method.IsStatic ? 0 : 1)] = Store(s.Pop(), p.ParameterType.MetadataType); break;
            case Code.Ldloc_0: case Code.Ldloc_1: case Code.Ldloc_2: case Code.Ldloc_3:
                Local(op - Code.Ldloc_0); break;
            case Code.Ldloc: case Code.Ldloc_S: Local(((VariableDefinition)i.Operand).Index); break;
            case Code.Stloc_0: case Code.Stloc_1: case Code.Stloc_2: case Code.Stloc_3:
                Save(op - Code.Stloc_0); break;
            case Code.Stloc: case Code.Stloc_S: Save(((VariableDefinition)i.Operand).Index); break;
            case Code.Ldc_I4_M1: Const(-1); break;
            case Code.Ldc_I4_0: case Code.Ldc_I4_1: case Code.Ldc_I4_2: case Code.Ldc_I4_3:
            case Code.Ldc_I4_4: case Code.Ldc_I4_5: case Code.Ldc_I4_6: case Code.Ldc_I4_7:
            case Code.Ldc_I4_8: Const(op - Code.Ldc_I4_0); break;
            case Code.Ldc_I4_S: case Code.Ldc_I4: Const(Convert.ToInt32(i.Operand)); break;
            case Code.Dup: Push(s.Stack[^1]); break;
            case Code.Pop: s.Pop(); break;
            case Code.Add: case Code.Add_Ovf: Binary("bvadd", op == Code.Add_Ovf); break;
            case Code.Sub: case Code.Sub_Ovf: Binary("bvsub", op == Code.Sub_Ovf); break;
            case Code.Mul: case Code.Mul_Ovf: Binary("bvmul", op == Code.Mul_Ovf); break;
            case Code.Div: Binary("bvsdiv"); break;
            case Code.Add_Ovf_Un: Binary("bvadd", true, true); break;
            case Code.Sub_Ovf_Un: Binary("bvsub", true, true); break;
            case Code.Mul_Ovf_Un: Binary("bvmul", true, true); break;
            case Code.Div_Un: Binary("bvudiv"); break;
            case Code.Ldc_I8: if (formula.Integer) throw new Unsupported("Int64"); Push($"#x{unchecked((ulong)(long)i.Operand):x16}"); break;
            case Code.Neg: case Code.Not:
                if (formula.Integer) throw new Unsupported("Unary instruction");
                var operand = s.Pop();
                Push(formula.Bind($"({(op == Code.Neg ? "bvneg" : "bvnot")} {operand})", width:formula.Width(operand)));
                break;
            case Code.Conv_I1: ConvertInteger(MetadataType.SByte, false, false); break;
            case Code.Conv_Ovf_I1: ConvertInteger(MetadataType.SByte, true, false); break;
            case Code.Conv_Ovf_I1_Un: ConvertInteger(MetadataType.SByte, true, true); break;
            case Code.Conv_U1: ConvertInteger(MetadataType.Byte, false, false); break;
            case Code.Conv_Ovf_U1: ConvertInteger(MetadataType.Byte, true, false); break;
            case Code.Conv_Ovf_U1_Un: ConvertInteger(MetadataType.Byte, true, true); break;
            case Code.Conv_I2: ConvertInteger(MetadataType.Int16, false, false); break;
            case Code.Conv_Ovf_I2: ConvertInteger(MetadataType.Int16, true, false); break;
            case Code.Conv_Ovf_I2_Un: ConvertInteger(MetadataType.Int16, true, true); break;
            case Code.Conv_U2: ConvertInteger(MetadataType.UInt16, false, false); break;
            case Code.Conv_Ovf_U2: ConvertInteger(MetadataType.UInt16, true, false); break;
            case Code.Conv_Ovf_U2_Un: ConvertInteger(MetadataType.UInt16, true, true); break;
            case Code.Conv_I4: ConvertInteger(MetadataType.Int32, false, false); break;
            case Code.Conv_Ovf_I4: ConvertInteger(MetadataType.Int32, true, false); break;
            case Code.Conv_Ovf_I4_Un: ConvertInteger(MetadataType.Int32, true, true); break;
            case Code.Conv_U4: ConvertInteger(MetadataType.UInt32, false, false); break;
            case Code.Conv_Ovf_U4: ConvertInteger(MetadataType.UInt32, true, false); break;
            case Code.Conv_Ovf_U4_Un: ConvertInteger(MetadataType.UInt32, true, true); break;
            case Code.Conv_I8: ConvertInteger(MetadataType.Int64, false, false); break;
            case Code.Conv_Ovf_I8: ConvertInteger(MetadataType.Int64, true, false); break;
            case Code.Conv_Ovf_I8_Un: ConvertInteger(MetadataType.Int64, true, true); break;
            case Code.Conv_U8: ConvertInteger(MetadataType.UInt64, false, true); break;
            case Code.Conv_Ovf_U8: ConvertInteger(MetadataType.UInt64, true, false); break;
            case Code.Conv_Ovf_U8_Un: ConvertInteger(MetadataType.UInt64, true, true); break;
            case Code.And: Binary("bvand"); break;
            case Code.Or: Binary("bvor"); break;
            case Code.Xor: Binary("bvxor"); break;
            case Code.Ceq: Test("="); break;
            case Code.Cgt: Test("bvsgt"); break;
            case Code.Clt: Test("bvslt"); break;
            case Code.Cgt_Un: Test("bvugt"); break;
            case Code.Clt_Un: Test("bvult"); break;
            case Code.Br: case Code.Br_S: Branch(); break;
            case Code.Brtrue: case Code.Brtrue_S: Branch(IsZero("distinct")); break;
            case Code.Brfalse: case Code.Brfalse_S: Branch(IsZero("=")); break;
            case Code.Beq: case Code.Beq_S: Branch(Compare("=")); break;
            case Code.Bne_Un: case Code.Bne_Un_S: Branch(Compare("distinct")); break;
            case Code.Bge: case Code.Bge_S: Branch(Compare("bvsge")); break;
            case Code.Bgt: case Code.Bgt_S: Branch(Compare("bvsgt")); break;
            case Code.Ble: case Code.Ble_S: Branch(Compare("bvsle")); break;
            case Code.Blt: case Code.Blt_S: Branch(Compare("bvslt")); break;
            case Code.Bge_Un: case Code.Bge_Un_S: Branch(Compare("bvuge")); break;
            case Code.Bgt_Un: case Code.Bgt_Un_S: Branch(Compare("bvugt")); break;
            case Code.Ble_Un: case Code.Ble_Un_S: Branch(Compare("bvule")); break;
            case Code.Blt_Un: case Code.Blt_Un_S: Branch(Compare("bvult")); break;
            default: throw new Unsupported($"{where} unsupported opcode {i.OpCode}");
        }
    }
}
