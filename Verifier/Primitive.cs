using Mono.Cecil;

namespace MiniRattle.Verification;

// CIL promotes small integers to 32 bits. Specifications use signed mathematical terms.
internal static class Primitive
{
    internal static int Bits(this MetadataType t) => t switch
    {
        MetadataType.Boolean => 1,
        MetadataType.SByte or MetadataType.Byte => 8,
        MetadataType.Char or MetadataType.UInt16 or MetadataType.Int16 => 16,
        MetadataType.Int32 or MetadataType.UInt32 => 32,
        MetadataType.Int64 or MetadataType.UInt64 => 64,
        _ => throw new Unsupported($"Unsupported type {t}")
    };
    internal static int StackWidth(this MetadataType t) => Math.Max(32, t.Bits());
    internal static bool Unsigned(this MetadataType t) => t is MetadataType.Boolean or MetadataType.Char
        or MetadataType.Byte or MetadataType.UInt16 or MetadataType.UInt32 or MetadataType.UInt64;
    internal static string Resize(string x, int from, int to, bool unsigned) =>
        from == to ? x : from > to ? $"((_ extract {to-1} 0) {x})" :
        $"((_ {(unsigned ? "zero" : "sign")}_extend {to-from}) {x})";
    internal static string Normalize(this MetadataType t, string x) =>
        Resize(Resize(x, t.StackWidth(), t.Bits(), true), t.Bits(), t.StackWidth(), t.Unsigned());
    internal static Term Number(string x, int width, bool unsigned) =>
        unsigned ? new($"((_ zero_extend 1) {x})", width+1) : new(x, width);
    internal static Term Spec(this MetadataType t, string x) => t == MetadataType.Boolean
        ? new($"(= {x} #x00000001)", 0) : Number(x, t.StackWidth(), t.Unsigned());
    internal static Dictionary<string,Term> Environment(this MethodDefinition m, Dictionary<string,string> args)
        => m.Parameters.ToDictionary(p => p.Name, p => p.ParameterType.MetadataType.Spec(args[p.Name]));
    internal static object Decode(this MetadataType t, ulong bits) => t switch
    {
        MetadataType.Boolean => bits != 0,
        MetadataType.UInt64 => bits,
        MetadataType.Int64 => unchecked((long)bits),
        MetadataType.UInt32 => (uint)bits,
        _ => unchecked((int)bits)
    };
}
