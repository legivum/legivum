namespace Legivum.Modules.Sync.Domain;

/// <summary>
/// Validates that a client-supplied sync operation identifier is a RFC 9562
/// UUIDv7. A time-ordered identifier keeps the account-scoped receipt key
/// insert-friendly and prevents an arbitrary client value from acting as an
/// idempotency key.
/// </summary>
internal static class SyncOperationId
{
    private const int VersionByte = 6;
    private const int VariantByte = 8;

    internal static bool IsVersion7(Guid value)
    {
        Span<byte> bytes = stackalloc byte[16];
        if (!value.TryWriteBytes(bytes, bigEndian: true, out int written) || written != bytes.Length)
        {
            return false;
        }

        return (bytes[VersionByte] & 0xF0) == 0x70 && (bytes[VariantByte] & 0xC0) == 0x80;
    }
}
