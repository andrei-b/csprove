using System.ComponentModel;
using System.Numerics;

namespace CSProve.Runtime;

/// <summary>Marks an assembly that already contains generated checks.</summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class InstrumentedAttribute : Attribute { }

/// <summary>Support operations for generated contracts. An undefined read invalidates the clause.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ContractArray
{
    /// <summary>Preserve null when capturing an array for old expressions.</summary>
    public static int[]? Copy(int[]? array) => array is null ? null : RuntimeContract.Snapshot(array);

    /// <summary>Record an undefined length without masking the original predicate.</summary>
    public static BigInteger Length(int[]? array, ref bool defined)
    {
        if (array != null) return array.Length;
        defined = false;
        return 0;
    }

    /// <summary>Record an undefined subscript without throwing an unrelated index exception.</summary>
    public static BigInteger Read(int[]? array, BigInteger index, ref bool defined)
    {
        if (array != null && index >= 0 && index < array.Length) return array[(int)index];
        defined = false;
        return 0;
    }
}
