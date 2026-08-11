using System.Buffers;
using System.Text;

namespace Legivum.Modules.Libraries.Domain;

internal static class UnicodeScalarLength
{
    internal static bool IsBetween(string value, int minimum, int maximum)
    {
        int count = 0;
        ReadOnlySpan<char> remaining = value.AsSpan();

        while (!remaining.IsEmpty)
        {
            OperationStatus status = Rune.DecodeFromUtf16(
                remaining,
                out _,
                out int charsConsumed);
            if (status != OperationStatus.Done)
            {
                return false;
            }

            count++;
            if (count > maximum)
            {
                return false;
            }

            remaining = remaining[charsConsumed..];
        }

        return count >= minimum;
    }
}
