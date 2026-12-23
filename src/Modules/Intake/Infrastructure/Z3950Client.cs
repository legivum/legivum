using System.Formats.Asn1;
using System.Net.Sockets;
using System.Numerics;
using System.Text;

namespace Legivum.Modules.Intake.Infrastructure;

// The part of Z39.50 (ISO 23950) a catalogue lookup needs: initialize, search
// for terms that must all occur, and present MARC 21 records. Every message
// and the number of records are bounded.
internal interface IZ3950Client
{
    Task<IReadOnlyList<byte[]>> SearchAsync(
        IReadOnlyList<Z3950Term> terms,
        int maximumRecords,
        CancellationToken cancellationToken);
}

internal sealed record Z3950Term(int UseAttribute, string Value)
{
    internal const int Isbn = 7;
    internal const int AnyField = 1016;
}

internal sealed class Z3950Client(LibraryCatalogOptions options) : IZ3950Client
{
    internal const int MaximumMessageBytes = 512 * 1024;
    private const string Bib1AttributeSet = "1.2.840.10003.3.1";
    private const string Marc21Syntax = "1.2.840.10003.5.10";
    private const string ResultSet = "1";

    public async Task<IReadOnlyList<byte[]>> SearchAsync(
        IReadOnlyList<Z3950Term> terms,
        int maximumRecords,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfZero(terms.Count);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumRecords, 1);
        using var connection = new TcpClient { NoDelay = true };
        await connection.ConnectAsync(options.Host!.Trim(), options.Port, cancellationToken);
        await using NetworkStream stream = connection.GetStream();
        return await ExchangeAsync(
            stream,
            options.Database!,
            terms,
            maximumRecords,
            cancellationToken);
    }

    internal static async Task<IReadOnlyList<byte[]>> ExchangeAsync(
        Stream stream,
        string database,
        IReadOnlyList<Z3950Term> terms,
        int maximumRecords,
        CancellationToken cancellationToken)
    {
        try
        {
            await stream.WriteAsync(EncodeInitialize(), cancellationToken);
            if (!ReadAccepted(await ReadMessageAsync(stream, cancellationToken)))
            {
                throw new InvalidDataException("The catalog refused the connection.");
            }

            await stream.WriteAsync(EncodeSearch(database, terms), cancellationToken);
            int count = ReadResultCount(await ReadMessageAsync(stream, cancellationToken));
            if (count == 0)
            {
                return [];
            }

            await stream.WriteAsync(
                EncodePresent(Math.Min(count, maximumRecords)),
                cancellationToken);
            return ReadRecords(await ReadMessageAsync(stream, cancellationToken), maximumRecords);
        }
        catch (AsnContentException exception)
        {
            throw new InvalidDataException("The catalog sent an invalid message.", exception);
        }
    }

    private static byte[] EncodeInitialize()
    {
        var writer = new AsnWriter(AsnEncodingRules.BER);
        using (writer.PushSequence(Context(20)))
        {
            // Versions 1 to 3; search and present.
            writer.WriteBitString([0b1110_0000], 5, Context(3));
            writer.WriteBitString([0b1100_0000], 6, Context(4));
            writer.WriteInteger(MaximumMessageBytes / 2, Context(5));
            writer.WriteInteger(MaximumMessageBytes / 2, Context(6));
            WriteText(writer, "Legivum", 111);
        }
        return writer.Encode();
    }

    private static byte[] EncodeSearch(string database, IReadOnlyList<Z3950Term> terms)
    {
        var writer = new AsnWriter(AsnEncodingRules.BER);
        using (writer.PushSequence(Context(22)))
        {
            // Ask only for the count; records follow in a present request.
            writer.WriteInteger(0, Context(13));
            writer.WriteInteger(1, Context(14));
            writer.WriteInteger(0, Context(15));
            writer.WriteBoolean(true, Context(16));
            WriteText(writer, ResultSet, 17);
            using (writer.PushSequence(Context(18)))
            {
                WriteText(writer, database, 105);
            }
            using (writer.PushSequence(Context(21)))
            using (writer.PushSequence(Context(1)))
            {
                writer.WriteObjectIdentifier(Bib1AttributeSet);
                WriteAllOf(writer, terms, terms.Count - 1);
            }
        }
        return writer.Encode();
    }

    private static void WriteAllOf(AsnWriter writer, IReadOnlyList<Z3950Term> terms, int last)
    {
        if (last == 0)
        {
            WriteOperand(writer, terms[0]);
            return;
        }
        using (writer.PushSequence(Context(1)))
        {
            WriteAllOf(writer, terms, last - 1);
            WriteOperand(writer, terms[last]);
            using (writer.PushSequence(Context(46)))
            {
                writer.WriteNull(Context(0));
            }
        }
    }

    private static void WriteOperand(AsnWriter writer, Z3950Term term)
    {
        using (writer.PushSequence(Context(0)))
        using (writer.PushSequence(Context(102)))
        {
            using (writer.PushSequence(Context(44)))
            using (writer.PushSequence())
            {
                writer.WriteInteger(1, Context(120));
                writer.WriteInteger(term.UseAttribute, Context(121));
            }
            WriteText(writer, term.Value, 45);
        }
    }

    private static byte[] EncodePresent(int count)
    {
        var writer = new AsnWriter(AsnEncodingRules.BER);
        using (writer.PushSequence(Context(24)))
        {
            WriteText(writer, ResultSet, 31);
            writer.WriteInteger(1, Context(30));
            writer.WriteInteger(count, Context(29));
            writer.WriteObjectIdentifier(Marc21Syntax, Context(104));
        }
        return writer.Encode();
    }

    private static bool ReadAccepted(byte[] message)
    {
        AsnReader fields = OpenMessage(message, 21);
        while (fields.HasData)
        {
            if (fields.PeekTag().HasSameClassAndValue(Context(12)))
            {
                return fields.ReadBoolean(Context(12));
            }
            fields.ReadEncodedValue();
        }
        return false;
    }

    private static int ReadResultCount(byte[] message)
    {
        AsnReader fields = OpenMessage(message, 23);
        int count = 0;
        bool succeeded = false;
        while (fields.HasData)
        {
            Asn1Tag tag = fields.PeekTag();
            if (tag.HasSameClassAndValue(Context(23)))
            {
                BigInteger value = fields.ReadInteger(Context(23));
                count = value > int.MaxValue ? int.MaxValue : (int)BigInteger.Max(value, 0);
            }
            else if (tag.HasSameClassAndValue(Context(22)))
            {
                succeeded = fields.ReadBoolean(Context(22));
            }
            else
            {
                fields.ReadEncodedValue();
            }
        }
        return succeeded
            ? count
            : throw new InvalidDataException("The catalog could not run the search.");
    }

    private static List<byte[]> ReadRecords(byte[] message, int maximumRecords)
    {
        AsnReader fields = OpenMessage(message, 25);
        var records = new List<byte[]>();
        while (fields.HasData)
        {
            if (!fields.PeekTag().HasSameClassAndValue(Context(28)))
            {
                fields.ReadEncodedValue();
                continue;
            }
            AsnReader items = fields.ReadSequence(Context(28));
            while (items.HasData && records.Count < maximumRecords)
            {
                if (ReadRecord(items.ReadSequence()) is byte[] record)
                {
                    records.Add(record);
                }
            }
            return records;
        }
        // The search promised records, so this is a diagnostic instead.
        throw new InvalidDataException("The catalog could not present its records.");
    }

    // NamePlusRecord: an optional database name, then the record or a diagnostic.
    private static byte[]? ReadRecord(AsnReader item)
    {
        while (item.HasData)
        {
            if (!item.PeekTag().HasSameClassAndValue(Context(1)))
            {
                item.ReadEncodedValue();
                continue;
            }
            AsnReader choice = item.ReadSequence(Context(1));
            if (!choice.PeekTag().HasSameClassAndValue(Context(1)))
            {
                return null;
            }
            AsnReader external = ReadExternal(choice.ReadSequence(Context(1)));
            while (external.HasData)
            {
                if (external.PeekTag().HasSameClassAndValue(Context(1)))
                {
                    return external.ReadOctetString(Context(1));
                }
                external.ReadEncodedValue();
            }
            return null;
        }
        return null;
    }

    // An ASN.1 EXTERNAL is laid out like a sequence but has its own tag, which
    // the reader does not accept for one.
    private static AsnReader ReadExternal(AsnReader wrapper)
    {
        ReadOnlyMemory<byte> value = wrapper.PeekContentBytes();
        return wrapper.PeekTag().HasSameClassAndValue(
            new Asn1Tag(UniversalTagNumber.External, isConstructed: true))
            ? new AsnReader(value, AsnEncodingRules.BER)
            : throw new InvalidDataException("The catalog sent an unexpected record.");
    }

    private static AsnReader OpenMessage(byte[] message, int tag) =>
        new AsnReader(message, AsnEncodingRules.BER).ReadSequence(Context(tag));

    private static async Task<byte[]> ReadMessageAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[16 * 1024];
        int length = 0;
        while (true)
        {
            if (length == buffer.Length)
            {
                if (length >= MaximumMessageBytes)
                {
                    throw new InvalidDataException("The catalog response exceeded its bound.");
                }
                Array.Resize(ref buffer, Math.Min(buffer.Length * 2, MaximumMessageBytes));
            }
            int read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken);
            if (read == 0)
            {
                throw new IOException("The catalog closed the connection.");
            }
            length += read;
            if (TryMeasure(buffer.AsSpan(0, length), out int consumed))
            {
                return buffer[..consumed];
            }
        }
    }

    // Messages of undeclared length are only recognizable once their end has
    // arrived; until then the decoder reports them as malformed.
    private static bool TryMeasure(ReadOnlySpan<byte> received, out int consumed)
    {
        try
        {
            return AsnDecoder.TryReadEncodedValue(
                received,
                AsnEncodingRules.BER,
                out _,
                out _,
                out _,
                out consumed);
        }
        catch (AsnContentException)
        {
            consumed = 0;
            return false;
        }
    }

    private static void WriteText(AsnWriter writer, string value, int tag) =>
        writer.WriteOctetString(Encoding.UTF8.GetBytes(value), Context(tag));

    private static Asn1Tag Context(int value) => new(TagClass.ContextSpecific, value);
}
