namespace Legivum.Modules.Media.Features.Covers;

internal sealed record StoredCoverFile(Guid Id, long Bytes, DateTimeOffset ModifiedAt);
internal sealed record StoredCoverPage(IReadOnlyList<StoredCoverFile> Files, int NextOffset);

internal interface ICoverObjectStore
{
    Task WriteAsync(Guid id, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken);
    Task<byte[]> ReadAsync(Guid id, int expectedBytes, string expectedSha256, CancellationToken cancellationToken);
    void Delete(Guid id);
    StoredCoverPage ReadOldFiles(DateTimeOffset before, int limit, int offset);
}
