using System.Runtime.InteropServices;

namespace MiniRattle.Verification;

// Use the native SMT-LIB interpreter to keep the very same encoding as z3 -in.
// Never share a context or pointers to Z3-owned strings across verifications.
internal sealed class NativeZ3 : ISmtSession
{
    const string Library = "libz3";
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr Z3_mk_config();
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern void Z3_del_config(IntPtr config);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr Z3_mk_context(IntPtr config);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern void Z3_del_context(IntPtr context);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern void Z3_set_error_handler(IntPtr context, IntPtr callback);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern void Z3_interrupt(IntPtr context);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern uint Z3_get_error_code(IntPtr context);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr Z3_eval_smtlib2_string(
        IntPtr context, [MarshalAs(UnmanagedType.LPUTF8Str)] string command);

    readonly IntPtr context;
    Timer? watchdog;
    volatile bool expired;

    internal NativeZ3()
    {
        var config = Z3_mk_config();
        if (config == IntPtr.Zero) throw new InvalidOperationException("Z3 configuration failed");
        try { context = Z3_mk_context(config); }
        finally { Z3_del_config(config); }
        if (context == IntPtr.Zero) throw new InvalidOperationException("Z3 context creation failed");
        Z3_set_error_handler(context,IntPtr.Zero);
    }

    internal void Begin()
    {
        watchdog = new Timer(_ => { expired = true; Z3_interrupt(context); },null,20000,Timeout.Infinite);
    }

    internal void End()
    {
        watchdog?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        watchdog = null;
        if (expired) throw new Unsupported("Native Z3 session expired");
    }

    public void Write(string command)
    {
        string reply = Query(command);
        if (reply.Length != 0) throw new Unsupported($"Native Z3: {reply}");
    }

    public string Query(string command)
    {
        if (expired) throw new Unsupported("Native Z3 session expired");
        string result = Marshal.PtrToStringUTF8(Z3_eval_smtlib2_string(context,command))?.Trim() ?? "";
        if (expired || Z3_get_error_code(context) != 0 || result.StartsWith("(error"))
            throw new Unsupported($"Native Z3: {result}");
        return result;
    }

    public void Dispose()
    {
        watchdog?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        Z3_del_context(context);
    }
}

// Owned by a single Analyze invocation. No native state crosses assemblies or requests.
internal sealed class NativeContexts : IDisposable
{
    readonly Dictionary<string,NativeZ3> contexts = [];

    internal ISmtSession Rent(string logic,SolverProfile? profile)
    {
        bool reused = contexts.Remove(logic,out var context);
        context ??= new NativeZ3();
        try
        {
            context.Begin();
            // Reset the command interpreter between methods. An outer push forces Z3's
            // incremental tactics even on the first check and can slow down QF_BV.
            if (reused) context.Write("(reset)");
            context.Write($"(set-option :timeout {Solver.TimeoutMs})");
            context.Write("(set-option :produce-models true)");
            context.Write($"(set-logic {logic})");
            if (profile != null) profile.ReusedContext = reused;
            return new Scope(this,context,logic);
        }
        catch { context.Dispose(); throw; }
    }

    sealed class Scope(NativeContexts pool, NativeZ3 context, string logic) : ISmtSession
    {
        bool failed;
        public void Write(string command)
        {
            try { context.Write(command); }
            catch { failed = true; throw; }
        }
        public string Query(string command)
        {
            try { return context.Query(command); }
            catch { failed = true; throw; }
        }
        public void Dispose()
        {
            if (failed) { context.Dispose(); return; }
            try
            {
                context.End();
                pool.contexts.Add(logic,context);
            }
            catch { context.Dispose(); throw; }
        }
    }

    public void Dispose()
    {
        foreach (var context in contexts.Values) context.Dispose();
        contexts.Clear();
    }
}
