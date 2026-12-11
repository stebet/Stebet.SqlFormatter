#if NETSTANDARD2_0
namespace System.Runtime.CompilerServices
{
    internal sealed class IsExternalInit;
}

namespace Stebet.SqlFormat
{
    internal static class AsciiChar
    {
        public static bool IsAscii(char c) => c <= 127;
        public static bool IsAsciiLetter(char c) => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z';
        public static bool IsAsciiDigit(char c) => c is >= '0' and <= '9';
        public static bool IsAsciiLetterOrDigit(char c) => IsAsciiLetter(c) || IsAsciiDigit(c);
        public static bool IsAsciiHexDigit(char c) => IsAsciiDigit(c) || c is >= 'a' and <= 'f' or >= 'A' and <= 'F';
    }

    internal static class PortableMemory
    {
        public static int CommonPrefixLength(this ReadOnlySpan<char> first, ReadOnlySpan<char> second)
        {
            int length = Math.Min(first.Length, second.Length), i = 0;
            while (i < length && first[i] == second[i]) i++;
            return i;
        }
    }
}
#endif
