using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Legivum.Modules.Libraries.Domain;

internal sealed class Location
{
    internal const int MaximumDepth = 16;
    private const int MaximumNameLength = 120;
    private const int MaximumTypeLength = 40;
    private const int MaximumDescriptionLength = 2_000;

    private Location()
    {
    }

    internal Guid Id { get; private set; }
    internal Guid LibraryId { get; private set; }
    internal Guid? ParentLocationId { get; private set; }
    internal string Name { get; private set; } = string.Empty;
    internal string? Type { get; private set; }
    internal string? Description { get; private set; }
    internal int Depth { get; private set; }
    internal int SortOrder { get; private set; }
    internal Guid CreatedByAccountId { get; private set; }
    internal Guid CreationRequestId { get; private set; }
    internal byte[] RequestFingerprint { get; private set; } = [];
    internal DateTimeOffset CreatedAt { get; private set; }
    internal DateTimeOffset UpdatedAt { get; private set; }

    internal static Location Create(
        Guid libraryId,
        Guid? parentLocationId,
        string name,
        string? type,
        string? description,
        int depth,
        int sortOrder,
        Guid createdByAccountId,
        Guid creationRequestId,
        DateTimeOffset now)
    {
        if (libraryId == Guid.Empty || createdByAccountId == Guid.Empty ||
            creationRequestId == Guid.Empty)
        {
            throw new ArgumentException("Location identity is invalid.");
        }
        if (depth is < 0 or > MaximumDepth)
        {
            throw new ArgumentOutOfRangeException(nameof(depth));
        }
        if ((depth == 0) != (parentLocationId is null))
        {
            throw new ArgumentException("Location parent and depth are inconsistent.");
        }
        ArgumentOutOfRangeException.ThrowIfNegative(sortOrder);
        EnsureUtc(now);

        var location = new Location
        {
            Id = Guid.CreateVersion7(),
            LibraryId = libraryId,
            ParentLocationId = parentLocationId,
            Name = CanonicalizeSingleLine(name, MaximumNameLength, nameof(name))!,
            Type = CanonicalizeSingleLine(type, MaximumTypeLength, nameof(type)),
            Description = CanonicalizeDescription(description),
            Depth = depth,
            SortOrder = sortOrder,
            CreatedByAccountId = createdByAccountId,
            CreationRequestId = creationRequestId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        location.RequestFingerprint = ComputeFingerprint(location);
        return location;
    }

    private static string? CanonicalizeSingleLine(
        string? value,
        int maximumLength,
        string parameterName)
    {
        if (value is null)
        {
            return null;
        }

        string canonical = value.Trim();
        if (canonical.IndexOfAny('\r', '\n', '\0') >= 0 ||
            !UnicodeScalarLength.IsBetween(canonical, 1, maximumLength))
        {
            throw new ArgumentException("Location value is invalid.", parameterName);
        }

        return canonical;
    }

    private static string? CanonicalizeDescription(string? value)
    {
        if (value is null || value.Length == 0)
        {
            return null;
        }
        if (value.Contains('\0', StringComparison.Ordinal) ||
            !UnicodeScalarLength.IsBetween(value, 1, MaximumDescriptionLength))
        {
            throw new ArgumentException("Location description is invalid.", nameof(value));
        }
        return value;
    }

    private static void EnsureUtc(DateTimeOffset value)
    {
        if (value.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Timestamp must use UTC.", nameof(value));
        }
    }

    private static byte[] ComputeFingerprint(Location location)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("libraryId", location.LibraryId);
            if (location.ParentLocationId is Guid parentLocationId)
            {
                writer.WriteString("parentLocationId", parentLocationId);
            }
            else
            {
                writer.WriteNull("parentLocationId");
            }
            writer.WriteString("name", location.Name);
            writer.WriteString("type", location.Type);
            writer.WriteString("description", location.Description);
            writer.WriteNumber("depth", location.Depth);
            writer.WriteNumber("sortOrder", location.SortOrder);
            writer.WriteEndObject();
        }
        return SHA256.HashData(buffer.WrittenSpan);
    }
}
