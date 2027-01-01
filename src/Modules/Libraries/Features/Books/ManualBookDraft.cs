using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Legivum.Modules.Catalog.Contracts;
using Legivum.Modules.Libraries.Contracts;
using Legivum.Modules.Libraries.Domain;

namespace Legivum.Modules.Libraries.Features.Books;

internal sealed record ManualBookDraft(
    ManualCatalogDraft CatalogDraft,
    CopyMedium Medium,
    bool HideFromPublic,
    Guid? LocationId,
    CopyDetails Details,
    byte[] Fingerprint,
    DateTimeOffset? AddedAt = null)
{
    internal static ManualBookDraft Create(Guid libraryId, AddBookRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CatalogEditionFormat format = ParseFormat(request.Format);
        CopyMedium medium = ParseMedium(request.CopyMedium);
        ManualCatalogDraft catalogDraft = ManualCatalogDraft.Create(
            libraryId,
            request.Title,
            request.TitleLanguage,
            request.OriginalTitle,
            request.OriginalTitleLanguage,
            request.Subtitle,
            request.EditionLanguage,
            request.Publisher,
            request.PublicationPlace,
            request.PublicationYear,
            request.EditionNumber,
            request.EditionStatement,
            request.Isbn,
            request.PageCount,
            request.DurationSeconds,
            request.Authors,
            request.Translators,
            format,
            CatalogSeriesAndSize.Create(
                request.SeriesTitle,
                request.SeriesNumber,
                request.HeightMillimetres));

        ValidateFormatMedium(format, medium);
        CopyDetails details = CopyDetails.Create(
            request.Binding,
            request.Condition,
            request.AcquiredOn,
            request.AcquisitionSource,
            request.Note);
        if (details.Binding is not null && format != CatalogEditionFormat.Print)
        {
            throw new ArgumentException("Only a printed copy has a binding.");
        }
        return new ManualBookDraft(
            catalogDraft,
            medium,
            request.HideFromPublic,
            request.LocationId,
            details,
            BookRequestFingerprint.Compute(
                catalogDraft,
                medium,
                request.HideFromPublic,
                request.LocationId,
                details,
                request.AddedAt),
            request.AddedAt);
    }

    private static CatalogEditionFormat ParseFormat(string? value) => value switch
    {
        nameof(CatalogEditionFormat.Print) => CatalogEditionFormat.Print,
        nameof(CatalogEditionFormat.EBook) => CatalogEditionFormat.EBook,
        nameof(CatalogEditionFormat.Audiobook) => CatalogEditionFormat.Audiobook,
        _ => throw new ArgumentException("Book format is invalid.", nameof(value)),
    };

    private static CopyMedium ParseMedium(string? value) => value switch
    {
        nameof(CopyMedium.Physical) => CopyMedium.Physical,
        nameof(CopyMedium.Digital) => CopyMedium.Digital,
        _ => throw new ArgumentException("Copy medium is invalid.", nameof(value)),
    };

    private static void ValidateFormatMedium(
        CatalogEditionFormat format,
        CopyMedium medium)
    {
        bool valid = format switch
        {
            CatalogEditionFormat.Print => medium == CopyMedium.Physical,
            CatalogEditionFormat.EBook => medium == CopyMedium.Digital,
            CatalogEditionFormat.Audiobook =>
                medium is CopyMedium.Physical or CopyMedium.Digital,
            _ => false,
        };
        if (!valid)
        {
            throw new ArgumentException("Book format and copy medium are incompatible.");
        }
    }
}

internal static class BookRequestFingerprint
{
    // Version 3 adds the optional location assignment to the idempotency key so
    // that replays with the same location succeed while a changed location is a
    // conflict.
    private const byte Version = 3;

    internal static byte[] Compute(
        ManualCatalogDraft draft,
        CopyMedium medium,
        bool hideFromPublic,
        Guid? locationId,
        CopyDetails? details = null,
        DateTimeOffset? addedAt = null)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var writer = new ArrayBufferWriter<byte>();
        WriteByte(writer, Version);
        WriteGuid(writer, draft.LibraryId);
        WriteString(writer, draft.Title);
        WriteString(writer, draft.TitleLanguage);
        WriteString(writer, draft.OriginalTitle);
        WriteString(writer, draft.OriginalTitleLanguage);
        WriteString(writer, draft.Subtitle);
        WriteString(writer, draft.EditionLanguage);
        WriteString(writer, draft.Publisher);
        WriteNullableInt32(writer, draft.PublicationYear);
        WriteNullableInt32(writer, draft.EditionNumber);
        WriteString(writer, draft.EditionStatement);
        WriteString(writer, draft.Isbn);
        WriteNullableInt32(writer, draft.PageCount);
        WriteNullableInt32(writer, draft.DurationSeconds);
        WriteStrings(writer, draft.Authors);
        WriteStrings(writer, draft.Translators);
        WriteInt32(writer, (int)draft.Format);
        WriteInt32(writer, (int)medium);
        WriteByte(writer, hideFromPublic ? (byte)1 : (byte)0);
        WriteNullableGuid(writer, locationId);
        // Written only when given, so a request sent before the field existed
        // still replays after an upgrade.
        if (draft.PublicationPlace is not null)
        {
            WriteString(writer, draft.PublicationPlace);
        }
        if (draft.SeriesAndSize != CatalogSeriesAndSize.None)
        {
            // No text and no copy detail starts with this byte.
            WriteByte(writer, 2);
            WriteString(writer, draft.SeriesAndSize.SeriesTitle);
            WriteString(writer, draft.SeriesAndSize.SeriesNumber);
            WriteNullableInt32(writer, draft.SeriesAndSize.HeightMillimetres);
        }
        writer.Write(EncodeDetails(details));
        if (addedAt is DateTimeOffset added)
        {
            WriteByte(writer, 3);
            WriteString(writer, added.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        }
        return SHA256.HashData(writer.WrittenSpan);
    }

    /// <summary>
    /// The copy's own details. Nothing at all when none is given, so a request
    /// sent before they existed still replays after an upgrade. The first byte
    /// cannot start a text, whose length comes first.
    /// </summary>
    internal static ReadOnlySpan<byte> EncodeDetails(CopyDetails? details)
    {
        if (details is null || details == CopyDetails.Empty)
        {
            return [];
        }
        var writer = new ArrayBufferWriter<byte>();
        WriteByte(writer, 1);
        WriteString(writer, details.Binding?.ToString());
        WriteString(writer, details.Condition);
        WriteNullableInt32(writer, details.AcquiredOn?.DayNumber);
        WriteString(writer, details.AcquisitionSource);
        WriteString(writer, details.Note);
        return writer.WrittenSpan;
    }

    private static void WriteNullableGuid(ArrayBufferWriter<byte> writer, Guid? value)
    {
        WriteByte(writer, value.HasValue ? (byte)1 : (byte)0);
        if (value.HasValue)
        {
            WriteGuid(writer, value.Value);
        }
    }

    private static void WriteStrings(
        ArrayBufferWriter<byte> writer,
        ImmutableArray<string> values)
    {
        WriteInt32(writer, values.Length);
        foreach (string value in values)
        {
            WriteString(writer, value);
        }
    }

    private static void WriteString(ArrayBufferWriter<byte> writer, string? value)
    {
        if (value is null)
        {
            WriteInt32(writer, -1);
            return;
        }

        int byteCount = Encoding.UTF8.GetByteCount(value);
        WriteInt32(writer, byteCount);
        Span<byte> destination = writer.GetSpan(byteCount)[..byteCount];
        Encoding.UTF8.GetBytes(value, destination);
        writer.Advance(byteCount);
    }

    private static void WriteNullableInt32(ArrayBufferWriter<byte> writer, int? value)
    {
        WriteByte(writer, value.HasValue ? (byte)1 : (byte)0);
        if (value.HasValue)
        {
            WriteInt32(writer, value.Value);
        }
    }

    private static void WriteGuid(ArrayBufferWriter<byte> writer, Guid value)
    {
        Span<byte> destination = writer.GetSpan(16)[..16];
        if (!value.TryWriteBytes(destination, bigEndian: true, out int bytesWritten) ||
            bytesWritten != 16)
        {
            throw new InvalidOperationException("The request identity could not be encoded.");
        }
        writer.Advance(16);
    }

    private static void WriteInt32(ArrayBufferWriter<byte> writer, int value)
    {
        Span<byte> destination = writer.GetSpan(sizeof(int))[..sizeof(int)];
        BinaryPrimitives.WriteInt32BigEndian(destination, value);
        writer.Advance(sizeof(int));
    }

    private static void WriteByte(ArrayBufferWriter<byte> writer, byte value)
    {
        Span<byte> destination = writer.GetSpan(1);
        destination[0] = value;
        writer.Advance(1);
    }
}
