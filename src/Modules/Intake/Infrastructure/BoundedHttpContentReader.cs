namespace Legivum.Modules.Intake.Infrastructure;

internal static class BoundedHttpContentReader
{
    internal static async Task<byte[]> ReadAsync(
        HttpContent content,
        int maximumBytes,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumBytes, 1);
        if (content.Headers.ContentLength > maximumBytes)
        {
            throw new InvalidDataException("The provider response exceeded its bound.");
        }

        await using Stream source = await content.ReadAsStreamAsync(cancellationToken);
        using var destination = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            int read = await source.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                return destination.ToArray();
            }
            if (destination.Length + read > maximumBytes)
            {
                throw new InvalidDataException("The provider response exceeded its bound.");
            }
            destination.Write(buffer, 0, read);
        }
    }
}
