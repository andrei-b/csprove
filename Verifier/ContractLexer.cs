using System.Text.RegularExpressions;

namespace MiniRattle.Verification;

internal static class ContractLexer
{
    internal static readonly Regex Token = new(
        @"\G\s*((?:sbyte|byte|short|ushort|char|int|uint|long|ulong)\.(?:MaxValue|MinValue)|[A-Za-z_][A-Za-z_0-9]*|[0-9]+|==|!=|<=|>=|&&|\|\||\.[A-Za-z_][A-Za-z_0-9]*|[,\[\]()!+*<>-])",
        RegexOptions.CultureInvariant);
}
