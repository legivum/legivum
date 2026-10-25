namespace Legivum.Modules.Media.Domain;

internal enum CoverObjectState { Ready, PendingDelete }

internal sealed class CoverObject
{
    private CoverObject() { }

    internal Guid Id { get; private set; }
    internal string Sha256 { get; private set; } = string.Empty;
    internal int Bytes { get; private set; }
    internal int InputBytes { get; private set; }
    internal int Width { get; private set; }
    internal int Height { get; private set; }
    internal CoverObjectState State { get; private set; }
    internal DateTimeOffset CreatedAt { get; private set; }

    internal static CoverObject Create(Guid id, string sha256, int bytes, int inputBytes,
        int width, int height, DateTimeOffset createdAt)
    {
        if (id == Guid.Empty || sha256.Length != 64 ||
            sha256.Any(character => !char.IsAsciiHexDigitLower(character)) ||
            bytes is < 1 or > 1_048_576 || inputBytes is < 1 or > 8_388_608 ||
            width is < 1 or > 1600 || height is < 1 or > 1600 || createdAt.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("The cover object is invalid.");
        }
        return new CoverObject
        {
            Id = id,
            Sha256 = sha256,
            Bytes = bytes,
            InputBytes = inputBytes,
            Width = width,
            Height = height,
            CreatedAt = createdAt,
        };
    }

    internal void Retire() => State = CoverObjectState.PendingDelete;
}
